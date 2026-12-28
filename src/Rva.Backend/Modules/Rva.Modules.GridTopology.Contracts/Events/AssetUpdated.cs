using Rva.SharedKernel.Identifiers;
using Rva.SharedKernel.IntegrationEvents;
using Rva.SharedKernel.ReferenceCodes;
using Rva.SharedKernel.Units;

namespace Rva.Modules.GridTopology.Contracts.Events;

/// <summary>
/// An asset's lifecycle (installed, commissioned) or participation changed. One per committed change; a repeated command already in effect writes none (D9). Written to <c>topology.outbox_messages</c> as <c>AssetUpdated.v1</c> in the same transaction as the change (D19). The payload is this record as JSON: camelCase members, units and ids as plain numbers, codes as strings.
/// </summary>
/// <param name="EventId">The outbox row's <c>event_id</c> (UUIDv7), so consumers can drop duplicates (R2).</param>
/// <param name="AssetId">The asset.</param>
/// <param name="AssetCode">The asset's code, the device key the simulator publishes on MQTT (D19).</param>
/// <param name="Technologies">The distinct technology codes of the asset's components.</param>
/// <param name="InterconnectionType">The asset's meter position.</param>
/// <param name="RatedPMinKw">Minimum real power at the connection point; negative = charging or import.</param>
/// <param name="RatedPMaxKw">Maximum real power at the connection point; positive = discharging or export.</param>
/// <param name="RatedKva">Apparent power rating at the connection point.</param>
/// <param name="ExportLimitKw">Per-system export limit; null = no limit beyond <paramref name="RatedPMaxKw"/>.</param>
/// <param name="LifecycleState">planned, installed, commissioned, or decommissioned, after the change.</param>
/// <param name="ParticipationState">not_enrolled, active, suspended, or opted_out, after the change.</param>
public sealed record AssetUpdated(
    Guid EventId,
    AssetId AssetId,
    string AssetCode,
    IReadOnlyList<TechnologyTypeCode> Technologies,
    InterconnectionTypeCode InterconnectionType,
    Kilowatts RatedPMinKw,
    Kilowatts RatedPMaxKw,
    KilovoltAmperes RatedKva,
    Kilowatts? ExportLimitKw,
    string LifecycleState,
    string ParticipationState) : IIntegrationEvent;
