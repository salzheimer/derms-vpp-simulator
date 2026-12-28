using System.Globalization;
using Rva.Modules.GridTopology.Contracts;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Domain.Assets;

/// <summary>
/// An asset's physical lifecycle (<c>topology.asset_lifecycle_states</c>) and the changes D7 allows: forward only,
/// planned to installed to commissioned to decommissioned, skipping forward allowed; decommissioning needs an installed
/// or commissioned asset that is not in a program (D8, GT-16); decommissioned is terminal.
/// </summary>
internal static class AssetLifecycle
{
    public const string Planned = "planned";
    public const string Installed = "installed";
    public const string Commissioned = "commissioned";
    public const string Decommissioned = "decommissioned";

    /// <summary>Every lifecycle state, in lifecycle order.</summary>
    public static readonly IReadOnlyList<string> All = [Planned, Installed, Commissioned, Decommissioned];

    public static bool IsKnown(string? state) => state is not null && All.Contains(state, StringComparer.Ordinal);

    /// <summary>An asset's lifecycle as stored: its state and field dates.</summary>
    public sealed record State(string Lifecycle, string Participation, DateOnly? InServiceDate, DateOnly? DecommissionedDate);

    /// <summary>
    /// What a lifecycle command does to an asset in <paramref name="current"/>: the asset's new state, or null when the
    /// command is already in effect (D9: a 200 that writes nothing), or the error. <paramref name="date"/> is the
    /// target's date, already checked: the in-service date to commission, the decommissioned date to decommission.
    /// </summary>
    /// <remarks>
    /// Checked in this order:
    /// <list type="number">
    /// <item>A decommissioned asset: the same decommissioned date again is in effect; anything else is Conflict
    /// <see cref="GridTopologyErrors.AssetIsDecommissioned"/>.</item>
    /// <item>The state already in effect: a no-op, except commissioning again with another in-service date, which would
    /// correct the date rather than move the lifecycle: Conflict <see cref="GridTopologyErrors.LifecycleTransitionNotAllowed"/>.</item>
    /// <item>Backward, to planned, or planned straight to decommissioned (D7): Conflict
    /// <see cref="GridTopologyErrors.LifecycleTransitionNotAllowed"/>.</item>
    /// <item>Decommissioning an active or suspended asset (GT-16): Conflict
    /// <see cref="GridTopologyErrors.ParticipationLifecycleConflict"/>.</item>
    /// <item>A decommissioned date before the in-service date: Validation
    /// <see cref="GridTopologyErrors.DecommissionedDateInvalid"/>.</item>
    /// </list>
    /// </remarks>
    public static Result<State?> Decide(State current, string target, DateOnly? date)
    {
        if (current.Lifecycle == Decommissioned)
            return target == Decommissioned && date == current.DecommissionedDate
                ? Result.Success<State?>(null)
                : Error.Conflict(GridTopologyErrors.AssetIsDecommissioned,
                    "The asset is decommissioned, which is terminal; it accepts no further change.");

        if (target == current.Lifecycle)
        {
            if (target == Commissioned && date != current.InServiceDate)
                return Error.Conflict(GridTopologyErrors.LifecycleTransitionNotAllowed,
                    $"The asset is already commissioned, in service since {Text(current.InServiceDate)}; its in-service date is not changed by a lifecycle change.");
            return Result.Success<State?>(null);
        }

        if (target == Planned || Rank(target) < Rank(current.Lifecycle) || (target == Decommissioned && current.Lifecycle == Planned))
            return Error.Conflict(GridTopologyErrors.LifecycleTransitionNotAllowed,
                $"An asset that is {current.Lifecycle} cannot become {target}: lifecycle changes go forward only " +
                "(planned, installed, commissioned, decommissioned), and only an installed or commissioned asset can be decommissioned.");

        switch (target)
        {
            case Installed:
                return Result.Success<State?>(current with { Lifecycle = Installed });
            case Commissioned:
                return Result.Success<State?>(current with { Lifecycle = Commissioned, InServiceDate = date });
            default:
                if (Participation.NeedsCommissionedAsset(current.Participation))
                    return Error.Conflict(GridTopologyErrors.ParticipationLifecycleConflict,
                        $"The asset is {current.Participation} in a program; only a not_enrolled or opted_out asset can be decommissioned.");
                if (current.InServiceDate is { } inService && date < inService)
                    return Error.Validation(GridTopologyErrors.DecommissionedDateInvalid,
                        $"decommissionedDate {Text(date)} is before the asset's in-service date {Text(inService)}.");
                return Result.Success<State?>(current with { Lifecycle = Decommissioned, DecommissionedDate = date });
        }
    }

    private static int Rank(string state) => All.ToList().IndexOf(state);

    private static string Text(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "(none)";
}
