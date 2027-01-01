using Rva.SharedKernel.ReferenceCodes;
using Rva.SharedKernel.Units;

namespace Rva.Modules.GridTopology.Contracts.Snapshots;

/// <summary>
/// One subtree of the grid at one topology version, for <c>Rva.Simulator</c> and other bulk readers (p1-s01g): the nodes
/// under a scope root and, from <see cref="SnapshotDetail.Assets"/> up, every commissioned asset in the scope with its
/// effective grid state at <see cref="AsOf"/> (D15). Planned, installed, and decommissioned assets are not part of the
/// operating grid and are left out, as in <c>pg_temp.scope_assets</c>. The same root, detail, and <see cref="AsOf"/>
/// always give the same snapshot, in the same order (SIM-11).
/// </summary>
/// <param name="Root">The scope root: a substation, feeder, neighborhood transformer, premise, or microgrid.</param>
/// <param name="Detail">One of <see cref="SnapshotDetail"/>.</param>
/// <param name="AsOf">
/// The topology version read: the requested time, or, when none was given, the database time the current read saw. Pass
/// it back to get the same snapshot again.
/// </param>
/// <param name="Nodes">The root first; every node after its parent.</param>
/// <param name="Assets">Empty at <see cref="SnapshotDetail.Nodes"/>.</param>
public sealed record TopologySnapshot(
    GridNodeRef Root,
    string Detail,
    DateTimeOffset AsOf,
    IReadOnlyList<TopologyNodeSnapshot> Nodes,
    IReadOnlyList<TopologyAssetSnapshot> Assets);

/// <summary>One grid node in a topology snapshot, with its rating, its level's attributes, and its location.</summary>
/// <param name="Parent">
/// The node above it in the hierarchy: a feeder's substation, a transformer's feeder, a premise's transformer (or feeder,
/// for primary service), a microgrid's feeder or substation (its PCC). Null for a substation. The root's parent is given
/// although it is outside the scope.
/// </param>
/// <param name="RatedCapacityKva">
/// The node's rating: a substation's, feeder's, or transformer's capacity, a premise's service capacity; null when none is
/// recorded, and for a microgrid (its limits are in <paramref name="Microgrid"/>). An unrated node is never unconstrained:
/// treat it as unknown (Q1).
/// </param>
/// <param name="NominalVoltageKv">A feeder's nominal voltage; null for other levels.</param>
/// <param name="SecondaryVoltageV">A transformer's secondary voltage; null for other levels.</param>
/// <param name="Site">A premise's customer segment and site limits; null for other levels.</param>
/// <param name="Microgrid">A microgrid's PCC limits; null for other levels.</param>
/// <param name="Location">A substation's, transformer's, or premise's location; null when not recorded.</param>
/// <param name="Line">A feeder's route; null when not recorded, and for other levels.</param>
public sealed record TopologyNodeSnapshot(
    GridNodeRef Node,
    GridNodeRef? Parent,
    KilovoltAmperes? RatedCapacityKva,
    double? NominalVoltageKv,
    double? SecondaryVoltageV,
    SiteSnapshot? Site,
    MicrogridSnapshot? Microgrid,
    GeoPoint? Location,
    GeoLine? Line)
{
    /// <summary>Whether the node has a rating recorded.</summary>
    public bool IsRated => throw new NotImplementedException("p1-s01g");
}

/// <summary>One commissioned asset in a topology snapshot, with its effective grid state at the snapshot's time.</summary>
/// <param name="GridState">The asset's effective grid state and registry eligibility, as <c>GetGridStateAsync</c> gives them.</param>
/// <param name="Components">
/// The asset's components at <see cref="SnapshotDetail.Components"/>, empty when none is recorded; null at
/// <see cref="SnapshotDetail.Assets"/>.
/// </param>
public sealed record TopologyAssetSnapshot(
    AssetSnapshot Asset,
    GridStateSnapshot GridState,
    IReadOnlyList<AssetComponentSnapshot>? Components);

/// <summary>One component of an asset: what it is made of, for simulation; never dispatched directly.</summary>
/// <param name="HardwareProfileCode">The equipment model; null = generic equipment.</param>
/// <param name="UnitCount">How many identical units; above 0.</param>
/// <param name="RatedKw">The component's power rating; null when not recorded.</param>
/// <param name="RatedKwh">The component's usable energy; null when it stores none or none is recorded.</param>
public sealed record AssetComponentSnapshot(
    TechnologyTypeCode Technology,
    string? HardwareProfileCode,
    int UnitCount,
    Kilowatts? RatedKw,
    KilowattHours? RatedKwh);
