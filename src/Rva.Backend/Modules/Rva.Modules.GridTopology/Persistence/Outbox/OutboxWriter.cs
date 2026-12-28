using Rva.SharedKernel.IntegrationEvents;

namespace Rva.Modules.GridTopology.Persistence.Outbox;

/// <summary>
/// Adds an integration event to <c>topology.outbox_messages</c> through the module's context, so
/// <see cref="UnitOfWork"/> saves it in the same transaction as the change it describes. Scoped. An interface so a
/// test can put a failing decorator around it (FI-4).
/// </summary>
internal interface IOutboxWriter
{
    /// <summary>
    /// Adds <paramref name="integrationEvent"/> as an outbox row typed <c>&lt;Name&gt;.v1</c> (D19), with its
    /// <c>EventId</c> as the row's <c>event_id</c> and the event as JSON as the payload. Saved by the unit of work.
    /// </summary>
    void Add(IIntegrationEvent integrationEvent);
}

/// <inheritdoc cref="IOutboxWriter"/>
internal sealed class OutboxWriter(GridTopologyDbContext db) : IOutboxWriter
{
    public void Add(IIntegrationEvent integrationEvent)
    {
        var (eventId, eventType, payload) = EventSerializer.Describe(integrationEvent);
        db.OutboxMessages.Add(new OutboxMessage(eventId, eventType, payload));
    }
}
