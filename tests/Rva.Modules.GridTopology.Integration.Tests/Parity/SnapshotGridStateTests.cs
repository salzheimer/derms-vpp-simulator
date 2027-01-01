using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Contracts.Snapshots;
using Rva.Modules.GridTopology.Integration.Tests.Features;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

namespace Rva.Modules.GridTopology.Integration.Tests.Parity;

/// <summary>
/// G-06 and G-22: the effective grid state of each asset in a topology snapshot (D15) equals the pgTAP reference
/// <c>pg_temp.asset_grid_states</c> at the snapshot's time, and names the node nearest the asset as its cause (Y1).
/// Events are written with SQL, so only the read side is under test.
/// </summary>
public class SnapshotGridStateTests(PostgresContainerFixture postgres)
{
    private static readonly string[] Substations = ["FXA-SUB", "FXB-SUB", "FXC-SUB", "FXD-SUB"];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task G06_each_assets_grid_state_in_the_snapshot_equals_the_reference_at_every_step()
    {
        await using var context = await ReadContext.CreateAsync(postgres);
        var start = await context.NowAsync();

        // As in D-02 (GridStateParityTests): outages, islands, restorations below a dead node, an asset disconnect and
        // reconnect, and a late report of something that happened at the start.
        string[][] script =
        [
            [GridStateEventSql.Node(GridNodeLevels.Feeder, "FXD-FDR", GridStates.ConnectedDeenergized)],
            [GridStateEventSql.Node(GridNodeLevels.Premise, "FXD-SCHOOL", GridStates.Islanded)],
            [GridStateEventSql.Node(GridNodeLevels.Microgrid, "FXD-MG", GridStates.Islanded)],
            [GridStateEventSql.Node(GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-2", GridStates.ConnectedDeenergized)],
            [
                GridStateEventSql.Asset("FXD-HOME-01-BESS", GridStates.Disconnected),
                "UPDATE topology.assets SET participation_state_id = topology.participation_state_id('suspended') WHERE asset_code = 'FXD-HOME-02-BESS'",
            ],
            [
                GridStateEventSql.Node(GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-3", GridStates.ConnectedEnergized),
                GridStateEventSql.Asset("FXD-HOME-04-BESS", GridStates.ConnectedEnergized),
                GridStateEventSql.Asset("FXD-OTHER-HOME-BESS", GridStates.Disconnected, start),
            ],
            [
                GridStateEventSql.Node(GridNodeLevels.Microgrid, "FXD-MG", GridStates.ConnectedEnergized),
                GridStateEventSql.Node(GridNodeLevels.Feeder, "FXD-FDR-2", GridStates.Disconnected),
                GridStateEventSql.Node(GridNodeLevels.Substation, "FXA-SUB", GridStates.ConnectedDeenergized),
                GridStateEventSql.Node(GridNodeLevels.Premise, "FXB-PREM", GridStates.Islanded),
            ],
            [
                GridStateEventSql.Node(GridNodeLevels.Feeder, "FXD-FDR", GridStates.ConnectedEnergized),
                GridStateEventSql.Asset("FXD-HOME-01-BESS", GridStates.ConnectedEnergized),
                GridStateEventSql.Node(GridNodeLevels.Premise, "FXA-PREM", GridStates.Disconnected),
            ],
        ];

        var checkpoints = new List<DateTimeOffset> { start };
        foreach (var step in script)
        {
            foreach (var sql in step)
                await context.ExecuteAsync(sql);
            checkpoints.Add(await context.NowAsync());
        }

        // Every earlier checkpoint is read as of a time in the past, then the current snapshot as of the time it reports.
        foreach (var at in checkpoints.Cast<DateTimeOffset?>().Append(null))
        {
            var states = new Dictionary<string, GridStateSnapshot>(StringComparer.Ordinal);
            DateTimeOffset? read = at;
            foreach (var substation in Substations)
            {
                var snapshot = TopologySnapshotTests.Success(await context.QueryAsync(q =>
                    q.GetTopologySnapshotAsync(GridNodeLevels.Substation, substation, SnapshotDetail.Assets, at, Token)));
                read = snapshot.AsOf;
                foreach (var asset in snapshot.Assets)
                {
                    Assert.Equal((asset.Asset.Id, asset.Asset.Code), (asset.GridState.AssetId, asset.GridState.AssetCode));
                    states.Add(asset.Asset.Code, asset.GridState);
                }
            }

            var reference = await ReferenceQueries.AssetGridStatesAsync(context.Database, read!.Value, Token);
            Assert.Equal(30, reference.Count);   // A 1, B 2, C 3, D 24
            Assert.Equal(reference.Keys.Order(StringComparer.Ordinal), states.Keys.Order(StringComparer.Ordinal));
            foreach (var (code, expected) in reference)
                Assert.Equal((code, expected.GridState, expected.Eligible), (code, states[code].State, states[code].IsRegistryEligible));
        }

        // The script really moves states: not every checkpoint has the same answer.
        var first = await ReferenceQueries.AssetGridStatesAsync(context.Database, checkpoints[0], Token);
        var middle = await ReferenceQueries.AssetGridStatesAsync(context.Database, checkpoints[5], Token);
        Assert.NotEqual(first.Values.Count(v => v.Eligible), middle.Values.Count(v => v.Eligible));
    }

    [Fact]
    public async Task G22_when_several_nodes_bear_on_an_assets_state_the_cause_is_the_node_nearest_the_asset()
    {
        await using var context = await ReadContext.CreateAsync(postgres);

        // Walk order from the substation down: substation, feeder, microgrid, transformer, premise (pg_temp.asset_grid_states).
        await context.ExecuteAsync(string.Join(";\n",
            GridStateEventSql.Node(GridNodeLevels.Substation, "FXD-SUB", GridStates.ConnectedDeenergized),
            GridStateEventSql.Node(GridNodeLevels.Feeder, "FXD-FDR", GridStates.ConnectedDeenergized),
            GridStateEventSql.Node(GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-2", GridStates.ConnectedDeenergized),
            GridStateEventSql.Node(GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-3", GridStates.ConnectedEnergized),
            GridStateEventSql.Asset("FXD-HOME-16-BESS", GridStates.Disconnected)));
        var dead = await context.NowAsync();
        await context.ExecuteAsync(GridStateEventSql.Node(GridNodeLevels.Microgrid, "FXD-MG", GridStates.Islanded));
        var island = await context.NowAsync();
        await context.ExecuteAsync(GridStateEventSql.Node(GridNodeLevels.Premise, "FXD-SCHOOL", GridStates.Islanded));
        var schoolIsland = await context.NowAsync();

        async Task<IReadOnlyDictionary<string, GridStateSnapshot>> StatesAsync(DateTimeOffset at) =>
            TopologySnapshotTests.Success(await context.QueryAsync(q =>
                    q.GetTopologySnapshotAsync(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Assets, at, Token)))
                .Assets.ToDictionary(a => a.Asset.Code, a => a.GridState, StringComparer.Ordinal);

        var sub = await context.GridNodeIdAsync("substations", "FXD-SUB");
        var fdr = await context.GridNodeIdAsync("feeders", "FXD-FDR");
        var mg = await context.GridNodeIdAsync("microgrids", "FXD-MG");
        var xfmr2 = await context.GridNodeIdAsync("neighborhood_transformers", "FXD-XFMR-2");
        var school = await context.GridNodeIdAsync("premises", "FXD-SCHOOL");

        // Dead substation and feeder: the feeder, nearer the asset, is the cause; a dead transformer below them is nearer
        // still; a connected_energized transformer sets nothing, so the feeder stays the cause below it.
        var atDead = await StatesAsync(dead);
        AssertCause(atDead["FXD-HOME-01-BESS"], GridStates.ConnectedDeenergized, new GridNodeRef(fdr, GridNodeLevels.Feeder, "FXD-FDR"));
        AssertCause(atDead["FXD-HOME-06-BESS"], GridStates.ConnectedDeenergized, new GridNodeRef(xfmr2, GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-2"));
        AssertCause(atDead["FXD-HOME-11-BESS"], GridStates.ConnectedDeenergized, new GridNodeRef(fdr, GridNodeLevels.Feeder, "FXD-FDR"));
        AssertCause(atDead["FXD-COMM-BESS"], GridStates.ConnectedDeenergized, new GridNodeRef(fdr, GridNodeLevels.Feeder, "FXD-FDR"));
        AssertCause(atDead["FXD-OTHER-HOME-BESS"], GridStates.ConnectedDeenergized, new GridNodeRef(sub, GridNodeLevels.Substation, "FXD-SUB"));
        var disconnected = atDead["FXD-HOME-16-BESS"];
        Assert.Equal((GridStates.Disconnected, (GridNodeRef?)null, (Rva.SharedKernel.Identifiers.AssetId?)await context.AssetIdAsync("FXD-HOME-16-BESS")),
            (disconnected.State, disconnected.CauseNode, disconnected.CauseAsset));

        // The microgrid islands below the dead feeder: it is the cause for its members, except below the dead transformer.
        var atIsland = await StatesAsync(island);
        AssertCause(atIsland["FXD-HOME-01-BESS"], GridStates.Islanded, new GridNodeRef(mg, GridNodeLevels.Microgrid, "FXD-MG"));
        AssertCause(atIsland["FXD-HOME-11-BESS"], GridStates.Islanded, new GridNodeRef(mg, GridNodeLevels.Microgrid, "FXD-MG"));
        AssertCause(atIsland["FXD-SCHOOL-BESS"], GridStates.Islanded, new GridNodeRef(mg, GridNodeLevels.Microgrid, "FXD-MG"));
        AssertCause(atIsland["FXD-HOME-06-BESS"], GridStates.ConnectedDeenergized, new GridNodeRef(xfmr2, GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-2"));
        AssertCause(atIsland["FXD-OTHER-HOME-BESS"], GridStates.ConnectedDeenergized, new GridNodeRef(sub, GridNodeLevels.Substation, "FXD-SUB"));

        // The school islands on its own inside the islanded microgrid: the premise, nearest, is the cause.
        var atSchool = await StatesAsync(schoolIsland);
        AssertCause(atSchool["FXD-SCHOOL-BESS"], GridStates.Islanded, new GridNodeRef(school, GridNodeLevels.Premise, "FXD-SCHOOL"));
        AssertCause(atSchool["FXD-SCHOOL-PV"], GridStates.Islanded, new GridNodeRef(school, GridNodeLevels.Premise, "FXD-SCHOOL"));
        AssertCause(atSchool["FXD-HOME-01-BESS"], GridStates.Islanded, new GridNodeRef(mg, GridNodeLevels.Microgrid, "FXD-MG"));

        // The states themselves are the reference's at each time.
        foreach (var (at, states) in new[] { (dead, atDead), (island, atIsland), (schoolIsland, atSchool) })
        {
            var reference = await ReferenceQueries.AssetGridStatesAsync(context.Database, at, Token);
            foreach (var (code, state) in states)
                Assert.Equal((code, reference[code].GridState), (code, state.State));
        }
    }

    private static void AssertCause(GridStateSnapshot state, string expectedState, GridNodeRef expectedCause) =>
        Assert.Equal((expectedState, (GridNodeRef?)expectedCause, (Rva.SharedKernel.Identifiers.AssetId?)null),
            (state.State, state.CauseNode, state.CauseAsset));
}
