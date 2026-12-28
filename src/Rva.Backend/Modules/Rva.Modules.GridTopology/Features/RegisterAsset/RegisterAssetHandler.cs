using Microsoft.EntityFrameworkCore;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Contracts.Snapshots;
using Rva.Modules.GridTopology.Domain.Assets;
using Rva.Modules.GridTopology.Persistence;
using Rva.Modules.GridTopology.Persistence.Outbox;
using Rva.SharedKernel.Identifiers;
using Rva.SharedKernel.Results;
using Rva.SharedKernel.Units;

namespace Rva.Modules.GridTopology.Features.RegisterAsset;

/// <summary>
/// <c>POST /api/topology/assets</c>: registers an asset, planned and not enrolled, writing its <c>AssetRegistered.v1</c>
/// outbox row in the same transaction (D19). An identical re-registration writes nothing (D9). Returns whether the
/// asset was created.
/// </summary>
/// <remarks>
/// Checked in this order, and nothing reaches the database until the request itself is valid:
/// <list type="number">
/// <item>The checks of <see cref="RegisterAssetValidation"/> (Validation).</item>
/// <item>Each component's technology type is a known code: Validation <see cref="GridTopologyErrors.AssetComponentsInvalid"/>.</item>
/// <item>An asset connected above a premise is <c>ftm</c> (GT-06): Rule <see cref="GridTopologyErrors.InterconnectionTypeNotAllowed"/>.</item>
/// <item>The connection node exists at its level: Rule <see cref="GridTopologyErrors.ConnectionNodeNotFound"/>.</item>
/// <item>The microgrid, if any, exists (Rule <see cref="GridTopologyErrors.MicrogridNotFound"/>), and the connection
/// is under its feeder, or its substation for a substation microgrid (GT-07): Rule
/// <see cref="GridTopologyErrors.MicrogridMembershipInvalid"/>.</item>
/// <item>The control profile and each component's profile exist (Rule <see cref="GridTopologyErrors.HardwareProfileNotFound"/>),
/// and a component's profile is an energy product of the component's technology (Rule
/// <see cref="GridTopologyErrors.ComponentProfileMismatch"/>). A control profile may be any profile (D21).</item>
/// <item>The code is new; an asset with it and the same registration is a no-op, unless it is decommissioned; any other
/// is Conflict <see cref="GridTopologyErrors.DuplicateCode"/>. A registration racing another with the same code gets
/// the same Conflict from the database's unique constraint.</item>
/// </list>
/// </remarks>
internal sealed class RegisterAssetHandler(
    GridTopologyDbContext db, UnitOfWork unitOfWork, LookupCatalog lookups, IOutboxWriter outbox, TimeProvider time)
{
    public async Task<Result<bool>> HandleAsync(RegisterAssetRequest request, CancellationToken cancellationToken)
    {
        var validated = RegisterAssetValidation.Validate(request);
        if (validated.IsFailure)
            return validated.Error;
        var registration = validated.Value;

        var ids = await lookups.LoadAsync(cancellationToken);
        var technologyIds = new List<int>();
        var unknown = new List<string>();
        for (var i = 0; i < registration.Components.Count; i++)
        {
            var technology = registration.Components[i].TechnologyType;
            if (ids[LookupTable.TechnologyTypes].TryGetValue(technology, out var technologyId))
                technologyIds.Add(technologyId);
            else
                unknown.Add($"components[{i}].technologyType '{technology}' is not a known technology type.");
        }
        if (unknown.Count > 0)
            return Error.Validation(GridTopologyErrors.AssetComponentsInvalid, string.Join(" ", unknown));

        if (registration.ConnectionPoint.Level != GridNodeLevels.Premise && registration.InterconnectionType != RegisterAssetValidation.FrontOfMeter)
            return Error.Rule(GridTopologyErrors.InterconnectionTypeNotAllowed,
                $"An asset connected at a {registration.ConnectionPoint.Level} is in front of every meter, so it must be " +
                $"{RegisterAssetValidation.FrontOfMeter}; only a premise-connected asset may be btm or atm.");

        var codes = await lookups.CodesAsync(cancellationToken);
        var interconnectionId = await lookups.IdOfAsync(LookupTable.InterconnectionTypes, registration.InterconnectionType, cancellationToken);
        var plannedId = await lookups.IdOfAsync(LookupTable.AssetLifecycleStates, AssetLifecycle.Planned, cancellationToken);
        var notEnrolledId = await lookups.IdOfAsync(LookupTable.ParticipationStates, Participation.NotEnrolled, cancellationToken);

        var created = false;
        var result = await unitOfWork.ExecuteAsync(registration.Reason, async ct =>
        {
            var point = await ResolveConnectionAsync(registration.ConnectionPoint, ct);
            if (point is null)
                return Error.Rule(GridTopologyErrors.ConnectionNodeNotFound,
                    $"No {registration.ConnectionPoint.Level} has code {registration.ConnectionPoint.Code}.");

            MicrogridId? microgridId = null;
            if (registration.MicrogridCode is { } microgridCode)
            {
                var microgrid = await db.Microgrids.AsNoTracking().Where(m => m.Code == microgridCode)
                    .Select(m => new { m.Id, m.FeederId, m.SubstationId }).SingleOrDefaultAsync(ct);
                if (microgrid is null)
                    return Error.Rule(GridTopologyErrors.MicrogridNotFound, $"No microgrid has code {microgridCode}.");

                var member = microgrid.FeederId is { } feederId ? point.FeederId == feederId : point.SubstationId == microgrid.SubstationId;
                if (!member)
                    return Error.Rule(GridTopologyErrors.MicrogridMembershipInvalid, microgrid.FeederId is not null
                        ? $"Microgrid {microgridCode} is on a feeder; its members must be under that feeder, and the {registration.ConnectionPoint.Level} {registration.ConnectionPoint.Code} is not."
                        : $"Microgrid {microgridCode} is at a substation; its members must be under that substation, and the {registration.ConnectionPoint.Level} {registration.ConnectionPoint.Code} is not.");
                microgridId = microgrid.Id;
            }

            var profileCodes = registration.Components.Select(c => c.HardwareProfileCode)
                .Append(registration.ControlProfileCode)
                .OfType<string>()
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var profiles = await db.HardwareProfiles.AsNoTracking().Where(p => profileCodes.Contains(p.Code))
                .Select(p => new { p.Code, p.Id, p.TechnologyTypeId })
                .ToDictionaryAsync(p => p.Code, StringComparer.Ordinal, ct);

            int? controlProfileId = null;
            if (registration.ControlProfileCode is { } controlCode)
            {
                if (!profiles.TryGetValue(controlCode, out var control))
                    return Error.Rule(GridTopologyErrors.HardwareProfileNotFound, $"controlProfileCode: no hardware profile has code {controlCode}.");
                controlProfileId = control.Id;
            }

            var components = new List<AssetComponent>();
            for (var i = 0; i < registration.Components.Count; i++)
            {
                var component = registration.Components[i];
                int? profileId = null;
                if (component.HardwareProfileCode is { } profileCode)
                {
                    if (!profiles.TryGetValue(profileCode, out var profile))
                        return Error.Rule(GridTopologyErrors.HardwareProfileNotFound,
                            $"components[{i}].hardwareProfileCode: no hardware profile has code {profileCode}.");
                    if (profile.TechnologyTypeId != technologyIds[i])
                        return Error.Rule(GridTopologyErrors.ComponentProfileMismatch, profile.TechnologyTypeId is null
                            ? $"components[{i}].hardwareProfileCode: {profileCode} is control equipment, which a component cannot use."
                            : $"components[{i}].hardwareProfileCode: {profileCode} is a {codes.Of(LookupTable.TechnologyTypes, profile.TechnologyTypeId.Value)} product, not {component.TechnologyType}.");
                    profileId = profile.Id;
                }
                components.Add(new AssetComponent(technologyIds[i], component.UnitCount,
                    component.RatedKw is { } kw ? new Kilowatts(kw) : null,
                    component.RatedKwh is { } kwh ? new KilowattHours(kwh) : null,
                    profileId));
            }

            var asset = new Asset(registration.Code, point.Connection, interconnectionId, plannedId, notEnrolledId,
                new Kilowatts(registration.RatedPMinKw), new Kilowatts(registration.RatedPMaxKw), new KilovoltAmperes(registration.RatedKva),
                components,
                registration.ExportLimitKw is { } exportLimit ? new Kilowatts(exportLimit) : null,
                controlProfileId,
                microgridId);

            var existing = await db.Assets.AsNoTracking().Include(a => a.Components).SingleOrDefaultAsync(a => a.Code == registration.Code, ct);
            if (existing is not null)
            {
                var retired = codes.Of(LookupTable.AssetLifecycleStates, existing.LifecycleStateId) == AssetLifecycle.Decommissioned;
                return !retired && existing.HasSameRegistrationAs(asset)
                    ? Result.Success()   // the same registration again (D9)
                    : Error.Conflict(GridTopologyErrors.DuplicateCode,
                        "An asset with this code already exists. Codes stay reserved after decommissioning.");
            }

            // Saved first so the event can carry the asset's id; committed together with the event below.
            db.Assets.Add(asset);
            await unitOfWork.SaveAsync(ct);
            outbox.Add(AssetEvents.Registered(asset, codes, Guid.CreateVersion7(time.GetUtcNow())));
            created = true;
            return Result.Success();
        }, cancellationToken);

        if (result.IsFailure)
            return result.Error;
        return created;
    }

    /// <summary>The asset's connection, with the feeder (none for a substation) and substation above it.</summary>
    private sealed record ConnectionPoint(AssetConnection Connection, FeederId? FeederId, SubstationId SubstationId);

    /// <summary>The node at the connection's level with its code, now; null when there is none.</summary>
    private async Task<ConnectionPoint?> ResolveConnectionAsync(RegisterAssetValidation.Connection connection, CancellationToken ct)
    {
        var code = connection.Code;
        switch (connection.Level)
        {
            case GridNodeLevels.Premise:
            {
                var premise = await db.Premises.AsNoTracking().Where(p => p.Code == code)
                    .Select(p => new { p.Id, p.TransformerId, p.FeederId }).SingleOrDefaultAsync(ct);
                if (premise is null)
                    return null;
                var feederId = premise.FeederId ?? await TransformerFeederAsync(premise.TransformerId!.Value, ct);
                return new ConnectionPoint(new AssetConnection(PremiseId: premise.Id), feederId, await FeederSubstationAsync(feederId, ct));
            }
            case GridNodeLevels.NeighborhoodTransformer:
            {
                var transformer = await db.NeighborhoodTransformers.AsNoTracking().Where(x => x.Code == code)
                    .Select(x => new { x.Id, x.FeederId }).SingleOrDefaultAsync(ct);
                if (transformer is null)
                    return null;
                return new ConnectionPoint(new AssetConnection(TransformerId: transformer.Id), transformer.FeederId,
                    await FeederSubstationAsync(transformer.FeederId, ct));
            }
            case GridNodeLevels.Feeder:
            {
                var feeder = await db.Feeders.AsNoTracking().Where(f => f.Code == code)
                    .Select(f => new { f.Id, f.SubstationId }).SingleOrDefaultAsync(ct);
                return feeder is null ? null : new ConnectionPoint(new AssetConnection(FeederId: feeder.Id), feeder.Id, feeder.SubstationId);
            }
            case GridNodeLevels.Substation:
            {
                var substation = await db.Substations.AsNoTracking().Where(s => s.Code == code)
                    .Select(s => (SubstationId?)s.Id).SingleOrDefaultAsync(ct);
                return substation is { } id ? new ConnectionPoint(new AssetConnection(SubstationId: id), null, id) : null;
            }
            default:
                throw new InvalidOperationException($"Connection level {connection.Level} is not handled.");
        }
    }

    private Task<FeederId> TransformerFeederAsync(TransformerId transformerId, CancellationToken ct) =>
        db.NeighborhoodTransformers.AsNoTracking().Where(x => x.Id == transformerId).Select(x => x.FeederId).SingleAsync(ct);

    private Task<SubstationId> FeederSubstationAsync(FeederId feederId, CancellationToken ct) =>
        db.Feeders.AsNoTracking().Where(f => f.Id == feederId).Select(f => f.SubstationId).SingleAsync(ct);
}
