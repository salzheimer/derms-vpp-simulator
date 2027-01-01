namespace Rva.Modules.GridTopology.Contracts;

/// <summary>
/// Error codes the GridTopology module returns in <c>Error.Code</c> and in the <c>code</c> member of its problem+json
/// responses. Stable: callers match on them.
/// </summary>
public static class GridTopologyErrors
{
    /// <summary>Conflict: the row changed since it was read (optimistic concurrency); re-read and retry.</summary>
    public const string ConcurrentChange = "GridTopology.ConcurrentChange";

    /// <summary>Conflict: the natural code is already used, including by a decommissioned asset.</summary>
    public const string DuplicateCode = "GridTopology.DuplicateCode";

    /// <summary>Validation: a field-reported time is later than the time it was recorded.</summary>
    public const string OccurredInFuture = "GridTopology.OccurredInFuture";

    /// <summary>Validation: a change needs a reason of 1 to 255 characters for the history tables.</summary>
    public const string ChangeReasonInvalid = "GridTopology.ChangeReasonInvalid";

    /// <summary>NotFound: no protocol mapping has this standard, resource category, and asset type code.</summary>
    public const string ProtocolMappingNotFound = "GridTopology.ProtocolMappingNotFound";

    /// <summary>Validation: a protocol mapping query needs a standard and non-blank resource category and asset type code.</summary>
    public const string ProtocolMappingQueryInvalid = "GridTopology.ProtocolMappingQueryInvalid";

    /// <summary>NotFound: no asset has this id or code, or it did not exist yet at the requested time.</summary>
    public const string AssetNotFound = "GridTopology.AssetNotFound";

    /// <summary>NotFound: no substation has this code, or it did not exist yet at the requested time.</summary>
    public const string SubstationNotFound = "GridTopology.SubstationNotFound";

    /// <summary>NotFound: no node at this level has this code, or it did not exist yet at the requested time.</summary>
    public const string NodeNotFound = "GridTopology.NodeNotFound";

    /// <summary>Validation: the level is not one of <see cref="GridNodeLevels"/>, or the code is blank.</summary>
    public const string NodeQueryInvalid = "GridTopology.NodeQueryInvalid";

    /// <summary>Validation: the requested <c>asOf</c> time is later than now; the topology's future is unknown.</summary>
    public const string AsOfInFuture = "GridTopology.AsOfInFuture";

    /// <summary>Validation: <c>asOf</c> is not an ISO 8601 date and time with a UTC offset (ex. <c>2026-11-07T08:00:00Z</c>).</summary>
    public const string AsOfInvalid = "GridTopology.AsOfInvalid";

    /// <summary>Validation: the page cursor is malformed, or belongs to another listing.</summary>
    public const string PageCursorInvalid = "GridTopology.PageCursorInvalid";

    /// <summary>Validation: the page size is outside the allowed range.</summary>
    public const string PageSizeInvalid = "GridTopology.PageSizeInvalid";

    /// <summary>Validation: the substation tree has more nodes and assets than one response may hold.</summary>
    public const string TreeTooLarge = "GridTopology.TreeTooLarge";

    /// <summary>
    /// Validation: the topology snapshot's detail level is missing or is not one of
    /// <see cref="Snapshots.SnapshotDetail"/> (nodes, assets, components), compared ordinally (p1-s01g, D15).
    /// </summary>
    public const string SnapshotDetailInvalid = "GridTopology.SnapshotDetailInvalid";

    /// <summary>
    /// Rule, but never the caller's fault: the stored topology has no complete path from an asset to its substation at
    /// the requested time (a parent row is missing from the main or history table). Safety-relevant reads fail with
    /// this rather than return a path missing a level (U5). It is logged at Error, and an endpoint answers 500.
    /// </summary>
    public const string ConstraintPathIncomplete = "GridTopology.ConstraintPathIncomplete";

    /// <summary>Validation: a grid state event names both a node and an asset as its target, or neither.</summary>
    public const string GridStateTargetInvalid = "GridTopology.GridStateTargetInvalid";

    /// <summary>Rule: no node at the given level has the given code, or no asset has the given code.</summary>
    public const string GridStateTargetNotFound = "GridTopology.GridStateTargetNotFound";

    /// <summary>Validation: the grid state code is not one of <see cref="GridStates"/>.</summary>
    public const string GridStateUnknown = "GridTopology.GridStateUnknown";

    /// <summary>Rule: <c>islanded</c> on a node that cannot island (a transformer, a feeder, a premise without <c>can_island</c>).</summary>
    public const string NodeCannotIsland = "GridTopology.NodeCannotIsland";

    /// <summary>Rule: an asset's own event may only be <c>disconnected</c> or <c>connected_energized</c> (D10).</summary>
    public const string AssetGridStateNotAllowed = "GridTopology.AssetGridStateNotAllowed";

    /// <summary>
    /// Validation: a grid state event's <c>occurredAt</c> is missing, or is not an ISO 8601 date and time with a UTC
    /// offset (ex. <c>2026-11-07T08:00:00Z</c>).
    /// </summary>
    public const string OccurredAtInvalid = "GridTopology.OccurredAtInvalid";

    // ---- Asset writes (p1-s01e): POST /assets, /assets/{code}/lifecycle, /assets/{code}/participation

    /// <summary>
    /// Validation: a request body cannot be read: malformed JSON, a member of the wrong type, a number that is not
    /// finite, or no body at all. Any GridTopology endpoint with a body (Y8).
    /// </summary>
    public const string RequestBodyInvalid = "GridTopology.RequestBodyInvalid";

    /// <summary>Validation: an asset code is missing, blank, or longer than 50 characters.</summary>
    public const string AssetCodeInvalid = "GridTopology.AssetCodeInvalid";

    /// <summary>
    /// Validation: an asset names no connection point or more than one (premise, neighborhood transformer, feeder,
    /// substation), or a connection code is blank or longer than 50 characters.
    /// </summary>
    public const string AssetConnectionInvalid = "GridTopology.AssetConnectionInvalid";

    /// <summary>Rule: no node at the asset's connection level has the given code.</summary>
    public const string ConnectionNodeNotFound = "GridTopology.ConnectionNodeNotFound";

    /// <summary>Rule: no microgrid has the given code.</summary>
    public const string MicrogridNotFound = "GridTopology.MicrogridNotFound";

    /// <summary>Validation: the interconnection type is missing or is not a known code (btm, ftm, atm).</summary>
    public const string InterconnectionTypeUnknown = "GridTopology.InterconnectionTypeUnknown";

    /// <summary>
    /// Rule: an asset connected at a neighborhood transformer, feeder, or substation must be <c>ftm</c>; only a
    /// premise-connected asset may be <c>btm</c> or <c>atm</c> (GT-06).
    /// </summary>
    public const string InterconnectionTypeNotAllowed = "GridTopology.InterconnectionTypeNotAllowed";

    /// <summary>
    /// Rule: a microgrid member must sit under the microgrid's own feeder, or its own substation for a substation
    /// microgrid (GT-07).
    /// </summary>
    public const string MicrogridMembershipInvalid = "GridTopology.MicrogridMembershipInvalid";

    /// <summary>
    /// Validation: an asset's ratings are missing or inconsistent: <c>ratedPMinKw</c> above <c>ratedPMaxKw</c>, power
    /// above <c>ratedKva</c>, <c>ratedKva</c> not above 0, or a negative <c>exportLimitKw</c>. The message names each
    /// field at fault.
    /// </summary>
    public const string AssetRatingsInvalid = "GridTopology.AssetRatingsInvalid";

    /// <summary>
    /// Validation: an asset has no components or more than 100, or a component has no known technology type or a
    /// <c>unitCount</c> not above 0. The message names each field at fault.
    /// </summary>
    public const string AssetComponentsInvalid = "GridTopology.AssetComponentsInvalid";

    /// <summary>Rule: no hardware profile has the given code (an asset's control profile or a component's profile).</summary>
    public const string HardwareProfileNotFound = "GridTopology.HardwareProfileNotFound";

    /// <summary>
    /// Rule: a component's hardware profile is of another technology than the component, or is control-only
    /// equipment, which components cannot use.
    /// </summary>
    public const string ComponentProfileMismatch = "GridTopology.ComponentProfileMismatch";

    /// <summary>
    /// Validation: the lifecycle target is missing or is not a lifecycle state code (planned, installed, commissioned,
    /// decommissioned). A known state that is not forward of the current one is <see cref="LifecycleTransitionNotAllowed"/>.
    /// </summary>
    public const string LifecycleStateUnknown = "GridTopology.LifecycleStateUnknown";

    /// <summary>
    /// Validation: commissioning needs an <c>inServiceDate</c> (yyyy-MM-dd) that is not after today in the utility
    /// time zone (D18).
    /// </summary>
    public const string InServiceDateInvalid = "GridTopology.InServiceDateInvalid";

    /// <summary>
    /// Validation: decommissioning needs a <c>decommissionedDate</c> (yyyy-MM-dd) that is not after today in the
    /// utility time zone (D18) and not before the asset's in-service date.
    /// </summary>
    public const string DecommissionedDateInvalid = "GridTopology.DecommissionedDateInvalid";

    /// <summary>
    /// Conflict: lifecycle changes go forward only: planned, installed, commissioned, decommissioned; skipping forward is
    /// allowed, and decommissioning needs an installed or commissioned asset (D7).
    /// </summary>
    public const string LifecycleTransitionNotAllowed = "GridTopology.LifecycleTransitionNotAllowed";

    /// <summary>Conflict: the asset is decommissioned, which is terminal; it accepts no further change.</summary>
    public const string AssetIsDecommissioned = "GridTopology.AssetIsDecommissioned";

    /// <summary>
    /// Conflict: active or suspended participation needs a commissioned asset, so an asset that is not commissioned
    /// cannot become active or suspended, and an active or suspended asset cannot be decommissioned (D8, GT-16).
    /// </summary>
    public const string ParticipationLifecycleConflict = "GridTopology.ParticipationLifecycleConflict";

    /// <summary>Validation: the participation target is missing or is not one of not_enrolled, active, suspended, opted_out.</summary>
    public const string ParticipationStateUnknown = "GridTopology.ParticipationStateUnknown";

    /// <summary>
    /// Conflict: D8 does not allow this participation change. Allowed: not_enrolled to active, active to and from
    /// suspended, active or suspended to opted_out, opted_out to active.
    /// </summary>
    public const string ParticipationTransitionNotAllowed = "GridTopology.ParticipationTransitionNotAllowed";
}
