using Rva.Modules.GridTopology.Contracts;
using Rva.SharedKernel.Results;

namespace Rva.Modules.GridTopology.Domain.Assets;

/// <summary>
/// An asset's program participation (<c>topology.participation_states</c>) and the changes D8 allows: not_enrolled to
/// active; active to and from suspended; active or suspended to opted_out; opted_out to active. Active and suspended
/// need a commissioned asset (GT-16).
/// </summary>
internal static class Participation
{
    public const string NotEnrolled = "not_enrolled";
    public const string Active = "active";
    public const string Suspended = "suspended";
    public const string OptedOut = "opted_out";

    public static readonly IReadOnlyList<string> All = [NotEnrolled, Active, Suspended, OptedOut];

    private static readonly HashSet<(string From, string To)> Allowed =
    [
        (NotEnrolled, Active),
        (Active, Suspended),
        (Suspended, Active),
        (Active, OptedOut),
        (Suspended, OptedOut),
        (OptedOut, Active),
    ];

    public static bool IsKnown(string? state) => state is not null && All.Contains(state, StringComparer.Ordinal);

    /// <summary>Active and suspended are the states that need a commissioned asset.</summary>
    public static bool NeedsCommissionedAsset(string state) => state is Active or Suspended;

    /// <summary>
    /// What a participation command does to an asset with <paramref name="lifecycle"/> and <paramref name="current"/>
    /// participation: true when it changes, false when it is already in effect (D9), or the error.
    /// </summary>
    /// <remarks>
    /// Checked in this order: the state already in effect (a no-op); a decommissioned asset (Conflict
    /// <see cref="GridTopologyErrors.AssetIsDecommissioned"/>); active or suspended on an asset that is not
    /// commissioned (Conflict <see cref="GridTopologyErrors.ParticipationLifecycleConflict"/>); a change D8 does not
    /// allow (Conflict <see cref="GridTopologyErrors.ParticipationTransitionNotAllowed"/>).
    /// </remarks>
    public static Result<bool> Decide(string lifecycle, string current, string target)
    {
        if (target == current)
            return false;
        if (lifecycle == AssetLifecycle.Decommissioned)
            return Error.Conflict(GridTopologyErrors.AssetIsDecommissioned,
                "The asset is decommissioned, which is terminal; it accepts no further change.");
        if (NeedsCommissionedAsset(target) && lifecycle != AssetLifecycle.Commissioned)
            return Error.Conflict(GridTopologyErrors.ParticipationLifecycleConflict,
                $"The asset is {lifecycle}; only a commissioned asset can be {target} in a program.");
        if (!Allowed.Contains((current, target)))
            return Error.Conflict(GridTopologyErrors.ParticipationTransitionNotAllowed,
                $"Participation cannot change from {current} to {target}. Allowed: not_enrolled to active, active to and from " +
                "suspended, active or suspended to opted_out, opted_out to active.");
        return true;
    }
}
