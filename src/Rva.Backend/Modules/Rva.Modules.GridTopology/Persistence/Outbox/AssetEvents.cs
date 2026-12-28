using Rva.Modules.GridTopology.Contracts.Events;
using Rva.Modules.GridTopology.Domain.Assets;
using Rva.SharedKernel.IntegrationEvents;
using Rva.SharedKernel.ReferenceCodes;

namespace Rva.Modules.GridTopology.Persistence.Outbox;

/// <summary>
/// The integration event for an asset's new version (D19), with the D19 fields read from the asset as it will be
/// committed: id, code, the distinct technologies of its components, interconnection type, ratings, lifecycle, and
/// participation. The asset must have its id, so a new asset is saved before its event is built.
/// </summary>
internal static class AssetEvents
{
    public static AssetRegistered Registered(Asset asset, LookupCodes codes, Guid eventId)
    {
        var f = Fields.Of(asset, codes);
        return new AssetRegistered(eventId, asset.Id, asset.Code, f.Technologies, f.Interconnection,
            asset.RatedPMin, asset.RatedPMax, asset.RatedKva, asset.ExportLimit, f.Lifecycle, f.Participation);
    }

    /// <summary><see cref="AssetDecommissioned"/> when the change decommissioned the asset, <see cref="AssetUpdated"/> otherwise.</summary>
    public static IIntegrationEvent Changed(Asset asset, LookupCodes codes, Guid eventId)
    {
        var f = Fields.Of(asset, codes);
        return f.Lifecycle == AssetLifecycle.Decommissioned
            ? new AssetDecommissioned(eventId, asset.Id, asset.Code, f.Technologies, f.Interconnection,
                asset.RatedPMin, asset.RatedPMax, asset.RatedKva, asset.ExportLimit, f.Lifecycle, f.Participation)
            : new AssetUpdated(eventId, asset.Id, asset.Code, f.Technologies, f.Interconnection,
                asset.RatedPMin, asset.RatedPMax, asset.RatedKva, asset.ExportLimit, f.Lifecycle, f.Participation);
    }

    private sealed record Fields(
        IReadOnlyList<TechnologyTypeCode> Technologies, InterconnectionTypeCode Interconnection, string Lifecycle, string Participation)
    {
        public static Fields Of(Asset asset, LookupCodes codes) => new(
            asset.Components
                .Select(c => codes.Of(LookupTable.TechnologyTypes, c.TechnologyTypeId))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .Select(code => new TechnologyTypeCode(code))
                .ToList(),
            new InterconnectionTypeCode(codes.Of(LookupTable.InterconnectionTypes, asset.InterconnectionTypeId)),
            codes.Of(LookupTable.AssetLifecycleStates, asset.LifecycleStateId),
            codes.Of(LookupTable.ParticipationStates, asset.ParticipationStateId));
    }
}
