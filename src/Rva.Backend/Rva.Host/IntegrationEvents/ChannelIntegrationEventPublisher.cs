using System.Threading.Channels;
using Rva.SharedKernel.IntegrationEvents;

namespace Rva.Host.IntegrationEvents;

/// <summary>
/// Queues published events on an in-memory channel; <see cref="IntegrationEventDispatcher"/> delivers them.
/// Delivery is best-effort: events still queued when the process stops are lost. Each module's outbox relay
/// (GridTopology's <c>OutboxRelay</c>) hands an event over again until this accepts it; after that it counts as
/// delivered and is not sent again (GridTopology plan, D13 and R2).
/// </summary>
internal sealed class ChannelIntegrationEventPublisher(Channel<IIntegrationEvent> channel) : IIntegrationEventPublisher
{
    public ValueTask PublishAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        return channel.Writer.WriteAsync(integrationEvent, cancellationToken);
    }
}
