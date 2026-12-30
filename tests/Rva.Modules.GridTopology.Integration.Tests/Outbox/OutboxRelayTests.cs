using Microsoft.Extensions.Logging;
using Npgsql;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure.FaultInjection;
using Rva.Modules.GridTopology.Persistence.Outbox;
using Rva.SharedKernel.IntegrationEvents;
using static Rva.Modules.GridTopology.Integration.Tests.Infrastructure.OutboxEvents;

namespace Rva.Modules.GridTopology.Integration.Tests.Outbox;

/// <summary>
/// The outbox relay against a real database, without the host (plan p1-s01f, F-01 to F-23 at the I layer; D13). Rows
/// are arranged directly in SQL. A test drives the relay one pass at a time, or runs its loop on a
/// <see cref="FastForwardTime"/> clock so polls and backoffs pass at once while the clock still shows how long the
/// relay meant to wait. Parking has no column: a parked row is one left unpublished with <c>attempt_count</c> = 10.
/// </summary>
public class OutboxRelayTests(PostgresContainerFixture postgres)
{
    private const int ParkedAfter = 10;   // D13

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------ F-01: pending rows, in occurred_at order

    [Fact]
    public async Task F01_pending_rows_are_handed_over_in_occurred_at_order_and_marked_published()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        var first = Registered(1, "F01-A");
        var second = Updated(1, "F01-A", "installed", "not_enrolled");
        var third = Registered(2, "F01-B");
        var fourth = Decommissioned(3, "F01-C");
        // Inserted out of occurred_at order, so the row id order is not the delivery order.
        await OutboxRows.InsertAsync(database, third, now.AddMinutes(-2));
        await OutboxRows.InsertAsync(database, first, now.AddMinutes(-4));
        await OutboxRows.InsertAsync(database, fourth, now.AddMinutes(-1));
        await OutboxRows.InsertAsync(database, second, now.AddMinutes(-3));
        IIntegrationEvent[] expected = [first, second, third, fourth];
        await using var relay = await RelayHarness.CreateAsync(database);

        for (var pass = 0; pass < 5 && relay.Publisher.HandedOver.Count < expected.Length; pass++)
            await relay.Relay.PublishPendingAsync(Token);

        var handedOver = relay.Publisher.HandedOver;
        Assert.Equal(expected.Select(EventIdOf), handedOver.Select(EventIdOf));
        foreach (var (want, got) in expected.Zip(handedOver))
            AssertSameEvent(want, got);   // the typed record, which the host's dispatcher routes by
        foreach (var e in expected)
            Assert.Equal(true, (await OutboxRows.StateAsync(database, EventIdOf(e)))?.Published);
    }

    // ------------------------------------------------------------------ F-04: restart

    [Fact]
    public async Task F04_rows_left_pending_when_a_relay_stops_are_delivered_by_the_next_one()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        IIntegrationEvent[] events = [Registered(1, "F04-A"), Registered(2, "F04-B"), Registered(3, "F04-C")];
        for (var i = 0; i < events.Length; i++)
            await OutboxRows.InsertAsync(database, events[i], now.AddMinutes(i - events.Length));
        var ids = events.Select(EventIdOf).ToList();

        // The first relay stops while its first hand-over is still in progress.
        await using (var before = await RelayHarness.CreateAsync(database))
        {
            var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            before.Publisher.BeforeHandOver = (_, _, cancellationToken) =>
            {
                holding.TrySetResult();
                return RecordingPublisher.BlockUntilCancelledAsync(cancellationToken);
            };
            await before.StartAsync();
            await before.WhileRunningAsync(holding.Task.WaitAsync(RelayHarness.Timeout, Token));
            await before.StopAsync(TimeSpan.FromSeconds(10));

            Assert.Empty(before.Publisher.HandedOver);
        }
        foreach (var id in ids)
            Assert.Equal(false, (await OutboxRows.StateAsync(database, id))?.Published);

        // A new relay (a restarted process) delivers every one of them.
        await using var after = await RelayHarness.CreateAsync(database);
        await after.StartAsync();
        await after.WhileRunningAsync(after.Publisher.WaitForHandedOverAsync(h => ids.All(id => h.Any(e => EventIdOf(e) == id)), RelayHarness.Timeout));
        await after.EventuallyAsync(() => OutboxRows.AllPublishedAsync(database, ids), "Rows handed over after the restart were never marked published.");
    }

    // ------------------------------------------------------------------ F-06: retention

    [Fact]
    public async Task F06_published_rows_older_than_seven_days_are_deleted_and_unpublished_and_parked_rows_are_kept()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        // A day's margin either side of 7 days, so the result does not depend on which clock the relay reads.
        var expired = await OutboxRows.InsertAsync(database, Registered(1, "F06-EXPIRED"), now.AddDays(-8), attemptCount: 1, publishedAt: now.AddDays(-8));
        var recent = await OutboxRows.InsertAsync(database, Registered(2, "F06-RECENT"), now.AddDays(-6), attemptCount: 1, publishedAt: now.AddDays(-6));
        var oldPending = await OutboxRows.InsertAsync(database, Registered(3, "F06-PENDING"), now.AddDays(-30), attemptCount: 3);
        var parked = await OutboxRows.InsertAsync(database, Registered(4, "F06-PARKED"), now.AddDays(-30), attemptCount: ParkedAfter);
        await using var relay = await RelayHarness.CreateAsync(database);

        await relay.Relay.DeleteExpiredAsync(Token);

        Assert.Null(await OutboxRows.StateAsync(database, expired));
        Assert.Equal(new OutboxRows.RowState(true, 1), await OutboxRows.StateAsync(database, recent));
        Assert.Equal(new OutboxRows.RowState(false, 3), await OutboxRows.StateAsync(database, oldPending));
        Assert.Equal(new OutboxRows.RowState(false, ParkedAfter), await OutboxRows.StateAsync(database, parked));
        Assert.Empty(relay.Publisher.Attempts);
    }

    [Fact]
    public async Task F06_the_running_relay_deletes_expired_rows_and_keeps_the_rest()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        var expired = await OutboxRows.InsertAsync(database, Registered(1, "F06-LOOP-EXPIRED"), now.AddDays(-8), attemptCount: 1, publishedAt: now.AddDays(-8));
        var recent = await OutboxRows.InsertAsync(database, Registered(2, "F06-LOOP-RECENT"), now.AddDays(-6), attemptCount: 1, publishedAt: now.AddDays(-6));
        var parked = await OutboxRows.InsertAsync(database, Registered(3, "F06-LOOP-PARKED"), now.AddDays(-30), attemptCount: ParkedAfter);
        await using var relay = await RelayHarness.CreateAsync(database);

        await relay.StartAsync();
        await relay.EventuallyAsync(async () => await OutboxRows.StateAsync(database, expired) is null,
            "The running relay never deleted a row published 8 days ago (retention, D13).");

        Assert.Equal(new OutboxRows.RowState(true, 1), await OutboxRows.StateAsync(database, recent));
        Assert.Equal(new OutboxRows.RowState(false, ParkedAfter), await OutboxRows.StateAsync(database, parked));
        Assert.Empty(relay.Publisher.Attempts);
    }

    // ------------------------------------------------------------------ F-10, F-11: rows the relay cannot read

    [Fact]
    public Task F10_a_row_from_a_newer_version_is_counted_logged_and_parked_after_ten_attempts_while_later_rows_go_on() =>
        AssertUnreadableRowIsCountedThenParkedAsync("AssetRegistered.v2", id => System.Text.Json.JsonSerializer.Serialize(new { eventId = id, assetId = 9, assetCode = "NEWER" }));

    [Fact]
    public Task F11_a_payload_that_does_not_deserialize_is_counted_logged_and_parked_after_ten_attempts_while_later_rows_go_on() =>
        AssertUnreadableRowIsCountedThenParkedAsync("AssetRegistered.v1", _ => """{"eventId": "not-a-guid", "assetId": "not-a-number"}""");

    /// <summary>
    /// F-10 and F-11: the unreadable rows sit between good rows for other assets. One unreadable row starts at 0
    /// attempts (counted and logged at Warning), the other at 9 (its next failure parks it: logged at Error once, and
    /// never tried again). The good rows are delivered in the same passes.
    /// </summary>
    private async Task AssertUnreadableRowIsCountedThenParkedAsync(string eventType, Func<Guid, string> payload)
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        var good = new IIntegrationEvent[] { Registered(101, "F1X-GOOD-1"), Registered(102, "F1X-GOOD-2"), Updated(103, "F1X-GOOD-3", "installed", "not_enrolled") };
        var unreadable = Guid.CreateVersion7();
        var nearlyParked = Guid.CreateVersion7();
        await OutboxRows.InsertAsync(database, good[0], now.AddMinutes(-5));
        await OutboxRows.InsertRawAsync(database, unreadable, eventType, payload(unreadable), now.AddMinutes(-4));
        await OutboxRows.InsertAsync(database, good[1], now.AddMinutes(-3));
        await OutboxRows.InsertRawAsync(database, nearlyParked, eventType, payload(nearlyParked), now.AddMinutes(-2), attemptCount: ParkedAfter - 1);
        await OutboxRows.InsertAsync(database, good[2], now.AddMinutes(-1));
        await using var relay = await RelayHarness.CreateAsync(database);

        for (var pass = 0; pass < 5 && relay.Publisher.HandedOver.Count < good.Length; pass++)
            await relay.Relay.PublishPendingAsync(Token);

        // Later rows are still delivered, in order.
        Assert.Equal(good.Select(EventIdOf), relay.Publisher.HandedOver.Select(EventIdOf));
        // The unreadable row is counted and logged at Warning, and stays unpublished.
        var counted = await OutboxRows.StateAsync(database, unreadable);
        Assert.NotNull(counted);
        Assert.False(counted.Published);
        Assert.InRange(counted.AttemptCount, 1, ParkedAfter - 1);
        Assert.Contains(relay.Logs.Entries, e => e.Level == LogLevel.Warning && FromRelay(e) && Names(e, unreadable));
        Assert.DoesNotContain(relay.Logs.Entries, e => e.Level >= LogLevel.Error && Names(e, unreadable));
        // Its tenth attempt parks the other: logged at Error once.
        Assert.Equal(new OutboxRows.RowState(false, ParkedAfter), await OutboxRows.StateAsync(database, nearlyParked));
        Assert.Single(relay.Logs.Entries, e => e.Level >= LogLevel.Error && FromRelay(e) && Names(e, nearlyParked));

        // A parked row is not tried again, and not logged again.
        await relay.Relay.PublishPendingAsync(Token);
        await relay.Relay.PublishPendingAsync(Token);

        Assert.Equal(new OutboxRows.RowState(false, ParkedAfter), await OutboxRows.StateAsync(database, nearlyParked));
        Assert.Single(relay.Logs.Entries, e => e.Level >= LogLevel.Error);
        Assert.DoesNotContain(relay.Publisher.Attempts, a => a.EventId == unreadable || a.EventId == nearlyParked);
    }

    // ------------------------------------------------------------------ F-20: the publisher throws (FI-4)

    [Fact]
    public async Task F20_a_publisher_failure_leaves_the_row_unpublished_and_counts_the_attempt()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        var row = await OutboxRows.InsertAsync(database, Registered(1, "F20-ONE"), now.AddMinutes(-1));
        await using var relay = await RelayHarness.CreateAsync(database);
        var hits = 0;
        relay.Publisher.BeforeHandOver = (_, _, _) =>
        {
            Interlocked.Increment(ref hits);
            throw new InjectedFaultException($"Publisher failed ({InjectedFaultException.Marker})");
        };

        await relay.Relay.PublishPendingAsync(Token);

        Assert.Equal(1, hits);
        Assert.Equal(new OutboxRows.RowState(false, 1), await OutboxRows.StateAsync(database, row));
        Assert.Empty(relay.Publisher.HandedOver);
    }

    [Fact]
    public async Task F20_a_failing_publisher_is_retried_with_growing_waits_and_the_row_is_published_once_it_succeeds()
    {
        const int failures = 4;
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        var original = Registered(1, "F20-RETRY");
        var row = await OutboxRows.InsertAsync(database, original, now.AddMinutes(-1));
        await using var relay = await RelayHarness.CreateAsync(database);
        relay.Publisher.BeforeHandOver = (_, call, _) => call <= failures
            ? throw new InjectedFaultException($"Publisher failed ({InjectedFaultException.Marker})")
            : Task.CompletedTask;

        await relay.StartAsync();
        await relay.WhileRunningAsync(relay.Publisher.WaitForHandedOverAsync(h => h.Count >= 1, RelayHarness.Timeout));
        await relay.EventuallyAsync(async () => (await OutboxRows.StateAsync(database, row))?.Published == true,
            "The row was handed over but never marked published.");

        var attempts = relay.Publisher.Attempts;
        Assert.True(attempts.Count >= failures + 1, $"Expected {failures} failed attempts and a successful one, saw {attempts.Count}.");
        Assert.All(attempts, a => Assert.Equal(EventIdOf(original), a.EventId));
        AssertBacksOff(attempts.Take(failures + 1).Select(a => a.At).ToList(), "publish attempts");
        AssertSameEvent(original, Assert.Single(relay.Publisher.HandedOver));
        Assert.True((await OutboxRows.StateAsync(database, row))!.AttemptCount >= failures, "Each failed attempt is counted.");
    }

    // ------------------------------------------------------------------ F-21: the database is unavailable (FI-1)

    [Fact]
    public async Task F21_while_the_database_is_unavailable_the_relay_logs_backs_off_keeps_running_and_resumes_when_it_returns()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        var original = Registered(1, "F21-WAITING");
        var row = await OutboxRows.InsertAsync(database, original, now.AddMinutes(-1));
        RecordingOutage? outage = null;
        await using var relay = await RelayHarness.CreateAsync(database, (services, clock) =>
        {
            outage = new RecordingOutage(clock);
            outage.AddTo(services);
        });
        Assert.NotNull(outage);

        await relay.StartAsync();
        await relay.WhileRunningAsync(outage.WaitForRefusedAsync(10, RelayHarness.Timeout));

        Assert.False(relay.Relay.ExecuteTask?.IsCompleted ?? true, "The relay's loop ended during the outage.");
        AssertBacksOff(outage.Refused.Distinct().ToList(), "connection attempts");
        // The relay's own entry (EF Core also logs the refused connection, as a Warning).
        Assert.Contains(relay.Logs.Entries, e => e.Level == LogLevel.Warning && FromRelay(e)
            && Chain(e.Exception).Any(x => x.Message.Contains(RecordingOutage.Marker, StringComparison.Ordinal)));
        // An outage is transient, not a bug: below Error, so a host's one Error entry per failed request (U3) stays one.
        Assert.DoesNotContain(relay.Logs.Entries, e => e.Level >= LogLevel.Error);
        Assert.Empty(relay.Publisher.Attempts);

        outage.Unreachable = false;
        await relay.WhileRunningAsync(relay.Publisher.WaitForHandedOverAsync(h => h.Count >= 1, RelayHarness.Timeout));
        await relay.EventuallyAsync(async () => (await OutboxRows.StateAsync(database, row))?.Published == true,
            "The row was handed over after the outage but never marked published.");
        AssertSameEvent(original, Assert.Single(relay.Publisher.HandedOver));
    }

    // ------------------------------------------------------------------ F-22: crash after publish, before marking (FI-2)

    [Fact]
    public async Task F22_a_connection_lost_after_hand_over_before_marking_published_redelivers_the_same_event_id()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        var original = Registered(1, "F22-AGAIN");
        var row = await OutboxRows.InsertAsync(database, original, now.AddMinutes(-1));
        await using var relay = await RelayHarness.CreateAsync(database);
        var terminated = 0;
        relay.Publisher.BeforeHandOver = async (_, call, _) =>
        {
            if (call != 1)
                return;
            // FI-2: the event is accepted, then the relay's open transaction is killed from a second connection, so
            // marking it published fails as if the process had crashed between the two.
            terminated = await TerminateOpenTransactionsAsync(database);
        };

        await relay.StartAsync();
        await relay.WhileRunningAsync(relay.Publisher.WaitForHandedOverAsync(h => h.Count >= 2, RelayHarness.Timeout));
        await relay.EventuallyAsync(async () => (await OutboxRows.StateAsync(database, row))?.Published == true,
            "The redelivered row was never marked published.");

        Assert.True(terminated >= 1, "FI-2 found no open relay transaction to kill: the event was not handed over inside the transaction that marks it.");
        var deliveries = relay.Publisher.HandedOver;
        Assert.True(deliveries.Count >= 2, "At-least-once: the event is handed over again after the lost mark.");
        Assert.All(deliveries, e => AssertSameEvent(original, e));   // same event_id each time, so consumers can deduplicate
    }

    // ------------------------------------------------------------------ F-23: two relays at once (SKIP LOCKED)

    [Fact]
    public async Task F23_two_relays_at_once_publish_every_row_exactly_once()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        var events = Enumerable.Range(1, 6).Select(i => (IIntegrationEvent)Registered(i, $"F23-{i}")).ToList();
        for (var i = 0; i < events.Count; i++)
            await OutboxRows.InsertAsync(database, events[i], now.AddMinutes(i - events.Count));
        var ids = events.Select(EventIdOf).ToList();
        await using var first = await RelayHarness.CreateAsync(database);
        await using var second = await RelayHarness.CreateAsync(database);
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.Publisher.BeforeHandOver = async (_, call, cancellationToken) =>
        {
            if (call != 1)
                return;
            holding.TrySetResult();
            await release.Task.WaitAsync(RelayHarness.Timeout, cancellationToken);
        };

        var firstPass = first.Relay.PublishPendingAsync(Token);
        try
        {
            await holding.Task.WaitAsync(RelayHarness.Timeout, Token);
            // While the first relay holds its rows mid-batch, the second neither waits for them nor takes them.
            await second.Relay.PublishPendingAsync(Token).WaitAsync(TimeSpan.FromSeconds(10), Token);
        }
        finally
        {
            release.TrySetResult();
        }
        await firstPass;
        for (var pass = 0; pass < 10 && !await OutboxRows.AllPublishedAsync(database, ids); pass++)
        {
            await first.Relay.PublishPendingAsync(Token);
            await second.Relay.PublishPendingAsync(Token);
        }

        var delivered = first.Publisher.HandedOver.Concat(second.Publisher.HandedOver).Select(EventIdOf).ToList();
        Assert.Equal(ids.Order(), delivered.Order());   // each row once, by one relay or the other
        Assert.True(await OutboxRows.AllPublishedAsync(database, ids));
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>An entry the relay wrote (its <c>ILogger&lt;OutboxRelay&gt;</c>), not EF Core or Npgsql.</summary>
    private static bool FromRelay(LogCapture.Entry entry) => entry.Category == typeof(OutboxRelay).FullName;

    /// <summary>The relay logged this row: its event id is in the message.</summary>
    private static bool Names(LogCapture.Entry entry, Guid eventId) =>
        entry.Message.Contains(eventId.ToString(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Backoff: the relay waited between consecutive attempts (never a hot loop), and its last wait was longer than its
    /// first. <paramref name="times"/> are the relay clock's times of the attempts.
    /// </summary>
    private static void AssertBacksOff(IReadOnlyList<DateTimeOffset> times, string what)
    {
        Assert.True(times.Count >= 4, $"Too few {what} to see a backoff: {times.Count}.");
        var gaps = times.Zip(times.Skip(1), (a, b) => b - a).ToList();
        Assert.All(gaps, gap => Assert.True(gap > TimeSpan.Zero, $"No wait between {what}: [{string.Join(", ", gaps)}]."));
        Assert.True(gaps[^1] > gaps[0], $"The waits between {what} did not grow: [{string.Join(", ", gaps)}].");
    }

    /// <summary>
    /// FI-2: <c>pg_terminate_backend</c> from a second connection on every session of the test database that is idle
    /// inside a transaction (the relay, waiting on the publisher). Returns how many it killed.
    /// </summary>
    private static async Task<int> TerminateOpenTransactionsAsync(TestDatabase database)
    {
        await using var killer = new NpgsqlConnection(database.ConnectionString + ";Pooling=false");
        await killer.OpenAsync(CancellationToken.None);
        await using var kill = new NpgsqlCommand("""
            SELECT count(*) FILTER (WHERE pg_terminate_backend(pid, 5000))::int
            FROM pg_stat_activity
            WHERE datname = current_database() AND pid <> pg_backend_pid() AND state LIKE 'idle in transaction%'
            """, killer);
        var killed = (int)(await kill.ExecuteScalarAsync(CancellationToken.None))!;
        // The killed session's pooled connection is broken; a fresh pool keeps the test's own reads clean.
        TestDatabase.ReleaseConnections(database.ConnectionString);
        return killed;
    }
}
