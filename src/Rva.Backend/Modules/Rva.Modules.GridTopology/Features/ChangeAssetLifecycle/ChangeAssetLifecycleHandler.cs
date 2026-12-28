using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Domain.Assets;
using Rva.Modules.GridTopology.Persistence;
using Rva.Modules.GridTopology.Persistence.Outbox;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Features.ChangeAssetLifecycle;

/// <summary>
/// <c>POST /api/topology/assets/{code}/lifecycle</c>: installs, commissions, or decommissions an asset (D7), writing
/// its <c>AssetUpdated.v1</c> or <c>AssetDecommissioned.v1</c> outbox row in the same transaction. A command already in
/// effect writes nothing (D9).
/// </summary>
/// <remarks>
/// Checked in this order, and nothing reaches the database until the request itself is valid:
/// <list type="number">
/// <item>A known target state: Validation <see cref="GridTopologyErrors.LifecycleStateUnknown"/>.</item>
/// <item>A reason, 1 to <see cref="UnitOfWork.MaxChangeReasonLength"/> characters:
/// <see cref="GridTopologyErrors.ChangeReasonInvalid"/>.</item>
/// <item>To commission, an <c>inServiceDate</c>; to decommission, a <c>decommissionedDate</c>: <c>yyyy-MM-dd</c>, not
/// after today in the utility time zone (D18), by the app clock: <see cref="GridTopologyErrors.InServiceDateInvalid"/>,
/// <see cref="GridTopologyErrors.DecommissionedDateInvalid"/>. A date the target does not use is ignored.</item>
/// <item>The asset exists: NotFound <see cref="GridTopologyErrors.AssetNotFound"/>.</item>
/// <item>The rules of <see cref="AssetLifecycle.Decide"/>.</item>
/// </list>
/// </remarks>
internal sealed class ChangeAssetLifecycleHandler(
    GridTopologyDbContext db,
    UnitOfWork unitOfWork,
    LookupCatalog lookups,
    IOutboxWriter outbox,
    TimeProvider time,
    IOptions<GridTopologyOptions> options)
{
    public async Task<Result> HandleAsync(string code, ChangeAssetLifecycleRequest request, CancellationToken cancellationToken)
    {
        var target = request.State;
        if (!AssetLifecycle.IsKnown(target))
            return Error.Validation(GridTopologyErrors.LifecycleStateUnknown,
                $"state must be one of {string.Join(", ", AssetLifecycle.All)}.");

        var reason = request.Reason;
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > UnitOfWork.MaxChangeReasonLength)
            return Error.Validation(GridTopologyErrors.ChangeReasonInvalid,
                $"A lifecycle change needs a reason of 1 to {UnitOfWork.MaxChangeReasonLength} characters.");

        var date = CheckDate(target!, request);
        if (date.IsFailure)
            return date.Error;

        var codes = await lookups.CodesAsync(cancellationToken);
        var targetId = await lookups.IdOfAsync(LookupTable.AssetLifecycleStates, target!, cancellationToken);

        return await unitOfWork.ExecuteAsync(reason, async ct =>
        {
            var asset = await db.Assets.Include(a => a.Components).SingleOrDefaultAsync(a => a.Code == code, ct);
            if (asset is null)
                return Error.NotFound(GridTopologyErrors.AssetNotFound, $"No asset has code {code}.");

            var current = new AssetLifecycle.State(
                codes.Of(LookupTable.AssetLifecycleStates, asset.LifecycleStateId),
                codes.Of(LookupTable.ParticipationStates, asset.ParticipationStateId),
                asset.InServiceDate,
                asset.DecommissionedDate);
            var decision = AssetLifecycle.Decide(current, target!, date.Value);
            if (decision.IsFailure)
                return decision.Error;
            if (decision.Value is not { } next)
                return Result.Success();   // already in effect (D9)

            asset.ChangeLifecycle(targetId, next.InServiceDate, next.DecommissionedDate);
            outbox.Add(AssetEvents.Changed(asset, codes, Guid.CreateVersion7(time.GetUtcNow())));
            return Result.Success();
        }, cancellationToken);
    }

    /// <summary>The date the target needs, checked (null for a target that takes none), or the Validation error.</summary>
    private Result<DateOnly?> CheckDate(string target, ChangeAssetLifecycleRequest request)
    {
        var (value, member, errorCode) = target switch
        {
            AssetLifecycle.Commissioned => (request.InServiceDate, "inServiceDate", GridTopologyErrors.InServiceDateInvalid),
            AssetLifecycle.Decommissioned => (request.DecommissionedDate, "decommissionedDate", GridTopologyErrors.DecommissionedDateInvalid),
            _ => ((string?)null, "", ""),
        };
        if (member.Length == 0)
            return Result.Success<DateOnly?>(null);

        if (!FieldDate.TryParse(value, out var date))
            return Error.Validation(errorCode, $"To become {target}, an asset needs {member} as a date, {FieldDate.Format}.");

        var zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.UtilityTimeZone);
        var today = FieldDate.Today(time, zone);
        if (date > today)
            return Error.Validation(errorCode,
                $"{member} {FieldDate.Text(date)} is after today ({FieldDate.Text(today)}) in the utility time zone {zone.Id}.");

        return Result.Success<DateOnly?>(date);
    }
}
