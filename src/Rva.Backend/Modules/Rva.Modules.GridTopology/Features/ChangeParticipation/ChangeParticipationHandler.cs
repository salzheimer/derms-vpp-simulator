using Microsoft.EntityFrameworkCore;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Domain.Assets;
using Rva.Modules.GridTopology.Persistence;
using Rva.Modules.GridTopology.Persistence.Outbox;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Features.ChangeParticipation;

/// <summary>
/// <c>POST /api/topology/assets/{code}/participation</c>: changes an asset's program participation (D8), writing its
/// <c>AssetUpdated.v1</c> outbox row in the same transaction. A command already in effect writes nothing (D9).
/// </summary>
/// <remarks>
/// Checked in this order, and nothing reaches the database until the request itself is valid:
/// <list type="number">
/// <item>A known target state: Validation <see cref="GridTopologyErrors.ParticipationStateUnknown"/>.</item>
/// <item>A reason, 1 to <see cref="UnitOfWork.MaxChangeReasonLength"/> characters, for every change, suspending
/// included (D8): <see cref="GridTopologyErrors.ChangeReasonInvalid"/>.</item>
/// <item>The asset exists: NotFound <see cref="GridTopologyErrors.AssetNotFound"/>.</item>
/// <item>The rules of <see cref="Participation.Decide"/>.</item>
/// </list>
/// </remarks>
internal sealed class ChangeParticipationHandler(
    GridTopologyDbContext db, UnitOfWork unitOfWork, LookupCatalog lookups, IOutboxWriter outbox, TimeProvider time)
{
    public async Task<Result> HandleAsync(string code, ChangeParticipationRequest request, CancellationToken cancellationToken)
    {
        var target = request.State;
        if (!Participation.IsKnown(target))
            return Error.Validation(GridTopologyErrors.ParticipationStateUnknown,
                $"state must be one of {string.Join(", ", Participation.All)}.");

        var reason = request.Reason;
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > UnitOfWork.MaxChangeReasonLength)
            return Error.Validation(GridTopologyErrors.ChangeReasonInvalid,
                $"A participation change needs a reason of 1 to {UnitOfWork.MaxChangeReasonLength} characters.");

        var codes = await lookups.CodesAsync(cancellationToken);
        var targetId = await lookups.IdOfAsync(LookupTable.ParticipationStates, target!, cancellationToken);

        return await unitOfWork.ExecuteAsync(reason, async ct =>
        {
            var asset = await db.Assets.Include(a => a.Components).SingleOrDefaultAsync(a => a.Code == code, ct);
            if (asset is null)
                return Error.NotFound(GridTopologyErrors.AssetNotFound, $"No asset has code {code}.");

            var decision = Participation.Decide(
                codes.Of(LookupTable.AssetLifecycleStates, asset.LifecycleStateId),
                codes.Of(LookupTable.ParticipationStates, asset.ParticipationStateId),
                target!);
            if (decision.IsFailure)
                return decision.Error;
            if (!decision.Value)
                return Result.Success();   // already in effect (D9)

            asset.ChangeParticipation(targetId);
            outbox.Add(AssetEvents.Changed(asset, codes, Guid.CreateVersion7(time.GetUtcNow())));
            return Result.Success();
        }, cancellationToken);
    }
}
