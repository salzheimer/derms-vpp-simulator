using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rva.SharedKernel.IntegrationEvents;

namespace Rva.Modules.GridTopology.Persistence.Outbox;

/// <summary>
/// Delivers <c>topology.outbox_messages</c> to the host's <see cref="Rva.SharedKernel.IntegrationEvents.IIntegrationEventPublisher"/>
/// (D13): pending rows oldest <c>occurred_at</c> first, claimed with <c>FOR UPDATE SKIP LOCKED</c> so two relays never
/// hand over the same row, each deserialized by its versioned type (<see cref="EventSerializer.Deserialize"/>), and
/// <c>published_at</c> set only once the publisher has accepted the event. A row that fails (unknown type, unreadable
/// payload, publisher failure) has its <c>attempt_count</c> incremented, is retried with backoff, and after 10 attempts
/// is parked (left unpublished, no longer tried, logged at Error once). Published rows are deleted after 7 days.
/// An exception never stops the loop or the host (U4); the relay backs off while the database is unavailable (D16).
/// </summary>
/// <remarks>
/// Each row is handed over in its own transaction, which holds the row's lock from the claim until the row is marked,
/// so a crash in between leaves the row pending and it is delivered again with the same <c>event_id</c> (F-22). A row
/// that fails does not hold back later rows, those of its own asset included: consumers order by <c>event_id</c>
/// (UUIDv7, time-ordered), and each event carries the asset's full state after its change (D13, as built).
/// Singleton: each pass takes its context from a new scope. Rows are read and marked in SQL, not through
/// <see cref="UnitOfWork"/>: the outbox is not versioned and its changes need no change context.
/// </remarks>
internal sealed partial class OutboxRelay(
    IServiceScopeFactory scopeFactory,
    IIntegrationEventPublisher publisher,
    TimeProvider timeProvider,
    ILogger<OutboxRelay> logger) : BackgroundService
{
    /// <summary>Failed attempts after which a row is parked (D13).</summary>
    internal const int MaxAttempts = 10;

    /// <summary>Rows one pass hands over at most; a full pass is followed by the next one without a wait.</summary>
    internal const int BatchSize = 100;

    /// <summary>The wait between passes that found nothing more to do.</summary>
    internal static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>The wait after the first failed pass; it doubles after each further failed pass, up to <see cref="MaxBackoff"/>.</summary>
    internal static readonly TimeSpan FirstBackoff = TimeSpan.FromSeconds(1);

    internal static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);

    /// <summary>How often retention runs, on <see cref="TimeProvider"/>; it also runs when the loop starts.</summary>
    internal static readonly TimeSpan RetentionInterval = TimeSpan.FromHours(1);

    /// <summary>The loop: one pass after another, with backoff after a failure, until the host stops.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failedPasses = 0;
        DateTimeOffset? retentionDue = null;   // run retention on the first iteration
        while (!stoppingToken.IsCancellationRequested)
        {
            TimeSpan wait;
            try
            {
                if (retentionDue is null || timeProvider.GetUtcNow() >= retentionDue)
                {
                    await DeleteExpiredAsync(stoppingToken);
                    retentionDue = timeProvider.GetUtcNow() + RetentionInterval;
                }

                var pass = await RunPassAsync(stoppingToken);
                if (pass.Failed > 0)
                {
                    wait = Backoff(++failedPasses);
                }
                else
                {
                    failedPasses = 0;
                    wait = pass.HandledFullBatch ? TimeSpan.Zero : PollInterval;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // U4: nothing a pass throws stops the loop. An unreachable database is expected now and then (D16) and
                // logged below Error, so a request that fails on the same outage keeps its one Error entry (U3).
                wait = Backoff(++failedPasses);
                if (IsTransientDatabaseFault(ex))
                    LogDatabaseUnavailable(ex, wait);
                else
                    LogPassFailed(ex, wait);
            }

            if (wait <= TimeSpan.Zero)
                continue;
            try
            {
                await Task.Delay(wait, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    /// <summary>
    /// One pass: hands over a batch of pending rows, oldest <c>occurred_at</c> first, skipping rows another relay holds
    /// and parked rows. A row that fails is counted and logged, and the pass goes on to the next row; a database failure
    /// propagates to the caller.
    /// </summary>
    internal async Task PublishPendingAsync(CancellationToken cancellationToken) =>
        await RunPassAsync(cancellationToken);

    /// <summary>Retention (D13): deletes rows published more than 7 days ago; never an unpublished or parked row.</summary>
    internal async Task DeleteExpiredAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GridTopologyDbContext>();
        // The database clock stamped published_at, so it also decides its age.
        var deleted = await db.Database.ExecuteSqlAsync($"""
            DELETE FROM topology.outbox_messages
            WHERE published_at IS NOT NULL AND published_at < clock_timestamp() - INTERVAL '7 days'
            """, cancellationToken);
        if (deleted > 0)
            LogDeleted(deleted);
    }

    private sealed record PassResult(int HandedOver, int Failed)
    {
        public bool HandledFullBatch => HandedOver + Failed >= BatchSize;
    }

    private async Task<PassResult> RunPassAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GridTopologyDbContext>();
        var failed = new List<long>();
        var handedOver = 0;
        while (handedOver + failed.Count < BatchSize)
        {
            var outcome = await HandOverNextAsync(db, failed, cancellationToken);
            if (outcome is null)
                break;
            if (outcome.Value.Succeeded)
                handedOver++;
            else
                failed.Add(outcome.Value.RowId);
        }
        return new PassResult(handedOver, failed.Count);
    }

    /// <summary>
    /// Claims the oldest pending row that is not parked, not held by another relay, and not already failed in this pass,
    /// and hands it over in the transaction that holds its lock. Null when there is no such row.
    /// </summary>
    private async Task<(long RowId, bool Succeeded)?> HandOverNextAsync(
        GridTopologyDbContext db, List<long> failedThisPass, CancellationToken cancellationToken)
    {
        var skip = failedThisPass.ToArray();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var rows = await db.OutboxMessages
            .FromSql($"""
                SELECT outbox_message_id, event_id, event_type, payload, occurred_at, published_at, attempt_count
                FROM topology.outbox_messages
                WHERE published_at IS NULL
                  AND attempt_count < {MaxAttempts}
                  AND NOT (outbox_message_id = ANY ({skip}))
                ORDER BY occurred_at, outbox_message_id
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (rows is not [var row])
            return null;

        var failure = await TryHandOverAsync(row, cancellationToken);
        if (failure is null)
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE topology.outbox_messages
                SET published_at = clock_timestamp(), attempt_count = attempt_count + 1
                WHERE outbox_message_id = {row.Id}
                """, cancellationToken);
        }
        else
        {
            await db.Database.ExecuteSqlAsync($"""
                UPDATE topology.outbox_messages SET attempt_count = attempt_count + 1 WHERE outbox_message_id = {row.Id}
                """, cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);

        if (failure is not null)
            LogRowFailure(row, failure.Value);
        return (row.Id, failure is null);
    }

    private enum FailureKind
    {
        Unreadable,
        PublisherFailed,
    }

    /// <summary>Deserializes the row and hands its event to the publisher; the failure, or null once the publisher accepted it.</summary>
    private async Task<(FailureKind Kind, Exception Exception)?> TryHandOverAsync(OutboxMessage row, CancellationToken cancellationToken)
    {
        IIntegrationEvent integrationEvent;
        try
        {
            integrationEvent = EventSerializer.Deserialize(row.EventType, row.Payload);
        }
        catch (Exception ex)
        {
            return (FailureKind.Unreadable, ex);
        }

        try
        {
            await publisher.PublishAsync(integrationEvent, cancellationToken);
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;   // stopping: not an attempt; the transaction rolls back and the row stays pending
        }
        catch (Exception ex)
        {
            return (FailureKind.PublisherFailed, ex);
        }
    }

    /// <summary>One entry per failed attempt; the attempt that parks the row is logged once, at Error, in its place.</summary>
    private void LogRowFailure(OutboxMessage row, (FailureKind Kind, Exception Exception) failure)
    {
        var attempts = row.AttemptCount + 1;
        if (attempts >= MaxAttempts)
            LogParked(failure.Exception, row.EventId, row.EventType, attempts);
        else if (failure.Kind == FailureKind.Unreadable)
            LogUnreadable(failure.Exception, row.EventId, row.EventType, attempts, MaxAttempts);
        else
            LogPublisherFailed(failure.Exception, row.EventId, row.EventType, attempts, MaxAttempts);
    }

    private static TimeSpan Backoff(int failedPasses)
    {
        var doublings = Math.Min(failedPasses - 1, 16);
        var wait = FirstBackoff * Math.Pow(2, doublings);
        return wait < MaxBackoff ? wait : MaxBackoff;
    }

    /// <summary>The database is unreachable, dropped the connection, or timed out: worth trying again later.</summary>
    private static bool IsTransientDatabaseFault(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException { IsTransient: true } or TimeoutException)
                return true;
        }
        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Outbox row {EventId} ({EventType}) could not be read; attempt {Attempt} of {MaxAttempts}, retried later")]
    private partial void LogUnreadable(Exception exception, Guid eventId, string eventType, int attempt, int maxAttempts);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Outbox row {EventId} ({EventType}) was not accepted by the integration event publisher; attempt {Attempt} of {MaxAttempts}, retried later")]
    private partial void LogPublisherFailed(Exception exception, Guid eventId, string eventType, int attempt, int maxAttempts);

    [LoggerMessage(Level = LogLevel.Error,
        Message = "Outbox row {EventId} ({EventType}) is parked after {Attempts} failed attempts and will not be tried again")]
    private partial void LogParked(Exception exception, Guid eventId, string eventType, int attempts);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox relay cannot reach the database; trying again in {Wait}")]
    private partial void LogDatabaseUnavailable(Exception exception, TimeSpan wait);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox relay pass failed; trying again in {Wait}")]
    private partial void LogPassFailed(Exception exception, TimeSpan wait);

    [LoggerMessage(Level = LogLevel.Information, Message = "Outbox retention deleted {Count} rows published more than 7 days ago")]
    private partial void LogDeleted(int count);
}
