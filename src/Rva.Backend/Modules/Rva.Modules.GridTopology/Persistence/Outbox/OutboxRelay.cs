using Microsoft.Extensions.Hosting;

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
internal sealed class OutboxRelay : BackgroundService
{
    /// <summary>The loop: one pass after another, with backoff after a failure, until the host stops.</summary>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        throw new NotImplementedException();

    /// <summary>
    /// One pass: hands over a batch of pending rows, oldest <c>occurred_at</c> first, skipping rows another relay holds
    /// and parked rows. A row that fails is counted and logged, and the pass goes on to the next row; a database failure
    /// propagates to the caller.
    /// </summary>
    internal Task PublishPendingAsync(CancellationToken cancellationToken) =>
        throw new NotImplementedException();

    /// <summary>Retention (D13): deletes rows published more than 7 days ago; never an unpublished or parked row.</summary>
    internal Task DeleteExpiredAsync(CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
