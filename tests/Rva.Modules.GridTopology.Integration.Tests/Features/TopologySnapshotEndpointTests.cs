using System.Net;
using System.Text.Json;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Contracts.Snapshots;
using Rva.Modules.GridTopology.Integration.Tests.Hosting;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using Rva.Modules.GridTopology.Integration.Tests.Parity;

namespace Rva.Modules.GridTopology.Integration.Tests.Features;

/// <summary>
/// G-01, G-04 (bytes), G-07, G-10, G-11, G-12: <c>GET /api/topology/snapshot?level=&amp;code=&amp;detail=&amp;asOf=</c>, the
/// streamed topology snapshot for <c>Rva.Simulator</c> (plan p1-s01g, D15).
/// </summary>
public class TopologySnapshotEndpointTests(PostgresContainerFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A planned asset and a decommissioned one in fixture D's substation, so "commissioned only" (D15) is checked: every
    /// fixture asset is commissioned.
    /// </summary>
    internal const string NotCommissionedAssets = """
        INSERT INTO topology.assets (asset_lifecycle_state_id, participation_state_id, asset_code, premise_id, microgrid_id,
                                     interconnection_type_id, rated_p_min_kw, rated_p_max_kw, rated_kva)
        SELECT topology.asset_lifecycle_state_id('planned'), topology.participation_state_id('not_enrolled'), 'G-PLANNED-BESS',
               premise_id, (SELECT microgrid_id FROM topology.microgrids WHERE microgrid_code = 'FXD-MG'),
               (SELECT interconnection_type_id FROM topology.interconnection_types WHERE internal_code = 'btm'), -5, 5, 5
        FROM topology.premises WHERE premise_code = 'FXD-HOME-01';
        UPDATE topology.assets
        SET asset_lifecycle_state_id = topology.asset_lifecycle_state_id('decommissioned'),
            participation_state_id = topology.participation_state_id('opted_out'),
            decommissioned_date = DATE '2025-01-15'
        WHERE asset_code = 'FXD-HOME-07-BESS';
        """;

    [Fact]
    public async Task G01_a_substation_snapshot_holds_every_node_and_commissioned_asset_of_the_subtree_with_ids_and_ratings()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await database.ExecuteAsync(NotCommissionedAssets, Token);
        await using var host = new TopologyHostFactory(database.ConnectionString);
        using var client = host.CreateClient();

        var snapshot = await SnapshotStream.GetAsync(client, SnapshotStream.Url(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Assets), Token);
        var at = snapshot.Header.GetProperty("asOf").GetDateTimeOffset();

        var root = snapshot.Header.GetProperty("root");
        Assert.Equal((GridNodeLevels.Substation, "FXD-SUB"), (root.GetProperty("level").GetString(), root.GetProperty("code").GetString()));
        Assert.Equal(SnapshotDetail.Assets, snapshot.Header.GetProperty("detail").GetString());

        // Nodes: exactly the subtree, each with its grid node id, its parent's, and its rating.
        var expectedNodes = await ReferenceQueries.ScopeNodesAsync(database, GridNodeLevels.Substation, "FXD-SUB", at, Token);
        Assert.Equal(32, expectedNodes.Count);   // 1 substation, 2 feeders, 6 transformers, 22 premises, 1 microgrid
        Assert.Equal(
            expectedNodes.Select(n => (n.Level, n.Code, n.GridNodeId, n.ParentGridNodeId)).Order(),
            snapshot.Nodes.Select(n => (n.GetProperty("level").GetString()!, n.GetProperty("code").GetString()!,
                n.GetProperty("gridNodeId").GetInt64(), ParentId(n))).Order());
        Assert.Equal(20000, snapshot.Node(GridNodeLevels.Substation, "FXD-SUB").GetProperty("ratedCapacityKva").GetDouble());
        Assert.Equal(6000, snapshot.Node(GridNodeLevels.Feeder, "FXD-FDR").GetProperty("ratedCapacityKva").GetDouble());
        Assert.Equal(25, snapshot.Node(GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-1").GetProperty("ratedCapacityKva").GetDouble());
        Assert.Equal(250, snapshot.Node(GridNodeLevels.Premise, "FXD-SCHOOL").GetProperty("ratedCapacityKva").GetDouble());
        Assert.Equal(JsonValueKind.Null, snapshot.Node(GridNodeLevels.Premise, "FXD-OTHER-HOME").GetProperty("ratedCapacityKva").ValueKind);

        // Assets: exactly pg_temp.scope_assets (commissioned only), each on its connection node with its ratings.
        var expectedAssets = await ReferenceQueries.ScopeAssetsAsync(database, GridNodeLevels.Substation, "FXD-SUB", at, Token);
        Assert.Equal(23, expectedAssets.Count);   // fixture D's 24, less the decommissioned home; the planned asset is not counted
        Assert.Equal(expectedAssets.Order(StringComparer.Ordinal), snapshot.Assets.Select(a => a.GetProperty("code").GetString()!).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(snapshot.Assets, a => a.GetProperty("code").GetString() is "G-PLANNED-BESS" or "FXD-HOME-07-BESS");

        var paths = (await ReferenceQueries.AssetPathsAsync(database, at, Token)).ToDictionary(p => p.AssetCode, StringComparer.Ordinal);
        foreach (var asset in snapshot.Assets)
        {
            var path = paths[asset.GetProperty("code").GetString()!];
            Assert.Equal(path.AssetId, asset.GetProperty("id").GetInt64());
            Assert.Equal(path.PremiseNode ?? path.TransformerNode ?? path.FeederNode ?? path.SubstationNode,
                asset.GetProperty("connection").GetProperty("gridNodeId").GetInt64());
            Assert.Equal(path.RatedKva, asset.GetProperty("ratedKva").GetDouble());
            Assert.Equal(path.RatedPMaxKw, asset.GetProperty("ratedPMaxKw").GetDouble());
            Assert.Equal("commissioned", asset.GetProperty("lifecycleState").GetString());
            Assert.Equal(GridStates.ConnectedEnergized, asset.GetProperty("gridState").GetProperty("state").GetString());
            Assert.True(!asset.TryGetProperty("components", out var components) || components.ValueKind == JsonValueKind.Null,
                "components are sent only at the components detail");
        }

        var community = snapshot.Asset("FXD-COMM-BESS");
        Assert.Equal((GridNodeLevels.Feeder, "FXD-FDR"),
            (community.GetProperty("connection").GetProperty("level").GetString(), community.GetProperty("connection").GetProperty("code").GetString()));
        Assert.Equal(-500, community.GetProperty("ratedPMinKw").GetDouble());
    }

    [Fact]
    public async Task G04_the_same_pinned_asOf_gives_byte_identical_responses_before_and_after_an_edit()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await using var host = new TopologyHostFactory(database.ConnectionString);
        using var client = host.CreateClient();
        var pinned = await database.NowAsync(Token);
        var url = SnapshotStream.Url(GridNodeLevels.Feeder, "FXD-FDR", SnapshotDetail.Components, pinned);

        var before = await SnapshotStream.GetBytesAsync(client, url, Token);
        var again = await SnapshotStream.GetBytesAsync(client, url, Token);
        await database.ExecuteAsync(SnapshotEdits.Sql(pinned), Token);
        var after = await SnapshotStream.GetBytesAsync(client, url, Token);

        Assert.Equal(before, again);
        Assert.Equal(before, after);

        // The edit did change the topology: the current snapshot differs, and the pinned one shows the old values.
        var current = await SnapshotStream.GetAsync(client, SnapshotStream.Url(GridNodeLevels.Feeder, "FXD-FDR", SnapshotDetail.Components), Token);
        var old = SnapshotLines.Parse(before);
        Assert.Equal(50, current.Node(GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-1").GetProperty("ratedCapacityKva").GetDouble());
        Assert.Equal(25, old.Node(GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-1").GetProperty("ratedCapacityKva").GetDouble());
        Assert.Equal(GridStates.ConnectedDeenergized, current.Asset("FXD-HOME-06-BESS").GetProperty("gridState").GetProperty("state").GetString());
        Assert.Equal(GridStates.ConnectedEnergized, old.Asset("FXD-HOME-06-BESS").GetProperty("gridState").GetProperty("state").GetString());
        Assert.Equal(pinned, old.Header.GetProperty("asOf").GetDateTimeOffset());
    }

    [Fact]
    public async Task G07_locations_are_GeoJSON_points_and_feeder_lines_in_WGS84_and_a_missing_location_is_null()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await database.ExecuteAsync("""
            UPDATE topology.substations SET location = ST_SetSRID(ST_MakePoint(-122.6765, 45.5231), 4326)::geography WHERE substation_code = 'FXD-SUB';
            UPDATE topology.feeders SET line_geometry = ST_SetSRID(ST_MakeLine(ARRAY[ST_MakePoint(-122.6765, 45.5231), ST_MakePoint(-122.6701, 45.5262), ST_MakePoint(-122.6601, 45.5302)]), 4326)
                WHERE feeder_code = 'FXD-FDR';
            UPDATE topology.neighborhood_transformers SET location = ST_SetSRID(ST_MakePoint(-122.6650, 45.5280), 4326)::geography
                WHERE neighborhood_transformer_code = 'FXD-XFMR-1';
            UPDATE topology.premises SET location = ST_SetSRID(ST_MakePoint(-122.66512, 45.52817), 4326)::geography WHERE premise_code = 'FXD-HOME-01';
            """, Token);
        await using var host = new TopologyHostFactory(database.ConnectionString);
        using var client = host.CreateClient();

        var snapshot = await SnapshotStream.GetAsync(client, SnapshotStream.Url(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Nodes), Token);

        AssertPoint(snapshot.Node(GridNodeLevels.Substation, "FXD-SUB").GetProperty("location"), -122.6765, 45.5231);
        var line = snapshot.Node(GridNodeLevels.Feeder, "FXD-FDR").GetProperty("location");
        Assert.Equal("LineString", line.GetProperty("type").GetString());
        Assert.Equal(new[] { new[] { -122.6765, 45.5231 }, new[] { -122.6701, 45.5262 }, new[] { -122.6601, 45.5302 } },
            line.GetProperty("coordinates").EnumerateArray().Select(p => p.EnumerateArray().Select(c => c.GetDouble()).ToArray()));
        AssertPoint(snapshot.Node(GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-1").GetProperty("location"), -122.6650, 45.5280);
        AssertPoint(snapshot.Node(GridNodeLevels.Premise, "FXD-HOME-01").GetProperty("location"), -122.66512, 45.52817);
        Assert.Equal(JsonValueKind.Null, snapshot.Node(GridNodeLevels.Premise, "FXD-HOME-02").GetProperty("location").ValueKind);
        Assert.Equal(JsonValueKind.Null, snapshot.Node(GridNodeLevels.Feeder, "FXD-FDR-2").GetProperty("location").ValueKind);
        Assert.Equal(JsonValueKind.Null, snapshot.Node(GridNodeLevels.Microgrid, "FXD-MG").GetProperty("location").ValueKind);
        Assert.Empty(snapshot.Assets);
    }

    [Theory]
    [InlineData(GridNodeLevels.Substation, "NO-SUCH-SUB")]
    [InlineData(GridNodeLevels.Feeder, "FXD-SUB")]                      // exists, but only as a substation
    [InlineData(GridNodeLevels.NeighborhoodTransformer, "FXD-FDR")]     // exists, but only as a feeder
    [InlineData(GridNodeLevels.Microgrid, "FXD-HOME-01")]               // exists, but only as a premise
    public async Task G10_an_unknown_root_or_a_code_that_exists_only_at_another_level_is_404(string level, string code)
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await using var host = new TopologyHostFactory(database.ConnectionString);
        using var client = host.CreateClient();

        var response = await client.GetAsync(SnapshotStream.Url(level, code, SnapshotDetail.Assets), Token);

        await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.NotFound, GridTopologyErrors.NodeNotFound);
    }

    [Theory]
    [InlineData("transformer", "FXD-XFMR-1", SnapshotDetail.Assets, GridTopologyErrors.NodeQueryInvalid)]
    [InlineData("Substation", "FXD-SUB", SnapshotDetail.Assets, GridTopologyErrors.NodeQueryInvalid)]   // codes are ordinal
    [InlineData("", "FXD-SUB", SnapshotDetail.Assets, GridTopologyErrors.NodeQueryInvalid)]
    [InlineData(GridNodeLevels.Substation, " ", SnapshotDetail.Assets, GridTopologyErrors.NodeQueryInvalid)]
    [InlineData(GridNodeLevels.Substation, "FXD-SUB", "hierarchy", GridTopologyErrors.SnapshotDetailInvalid)]              // Simulation's vocabulary, not the contract's (D15)
    [InlineData(GridNodeLevels.Substation, "FXD-SUB", "assets_with_components", GridTopologyErrors.SnapshotDetailInvalid)]
    [InlineData(GridNodeLevels.Substation, "FXD-SUB", "Assets", GridTopologyErrors.SnapshotDetailInvalid)]
    [InlineData(GridNodeLevels.Substation, "FXD-SUB", "", GridTopologyErrors.SnapshotDetailInvalid)]
    public async Task G11_an_invalid_level_code_or_detail_is_400(string level, string code, string detail, string errorCode)
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await using var host = new TopologyHostFactory(database.ConnectionString);
        using var client = host.CreateClient();

        var response = await client.GetAsync(SnapshotStream.Url(level, code, detail), Token);

        await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.BadRequest, errorCode);
    }

    [Fact]
    public async Task G11_a_malformed_asOf_is_400()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await using var host = new TopologyHostFactory(database.ConnectionString);
        using var client = host.CreateClient();

        var response = await client.GetAsync(
            SnapshotStream.Url(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Assets) + "&asOf=2026-01-01T00:00:00", Token);

        await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.BadRequest, GridTopologyErrors.AsOfInvalid);
    }

    [Fact]
    public async Task G12_asOf_in_the_future_is_400_and_before_the_root_existed_is_404()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        var beforeFeeder = await database.NowAsync(Token);
        await database.ExecuteAsync("""
            INSERT INTO topology.feeders (substation_id, feeder_code, nominal_voltage_kv, rated_capacity_kva)
            SELECT substation_id, 'G12-FDR', 12.47, 6000 FROM topology.substations WHERE substation_code = 'FXD-SUB'
            """, Token);
        await using var host = new TopologyHostFactory(database.ConnectionString);
        using var client = host.CreateClient();

        var future = await client.GetAsync(
            SnapshotStream.Url(GridNodeLevels.Feeder, "G12-FDR", SnapshotDetail.Assets, DateTimeOffset.UtcNow.AddDays(1)), Token);
        var beforeRoot = await client.GetAsync(SnapshotStream.Url(GridNodeLevels.Feeder, "G12-FDR", SnapshotDetail.Assets, beforeFeeder), Token);
        var now = await SnapshotStream.GetAsync(client, SnapshotStream.Url(GridNodeLevels.Feeder, "G12-FDR", SnapshotDetail.Assets), Token);

        await ProblemAssertions.AssertSanitizedProblemAsync(future, HttpStatusCode.BadRequest, GridTopologyErrors.AsOfInFuture);
        await ProblemAssertions.AssertSanitizedProblemAsync(beforeRoot, HttpStatusCode.NotFound, GridTopologyErrors.NodeNotFound);
        Assert.Single(now.Nodes);
        Assert.Empty(now.Assets);
    }

    private static long? ParentId(JsonElement node) =>
        node.GetProperty("parent") is { ValueKind: JsonValueKind.Object } parent ? parent.GetProperty("gridNodeId").GetInt64() : null;

    private static void AssertPoint(JsonElement geometry, double longitude, double latitude)
    {
        Assert.Equal("Point", geometry.GetProperty("type").GetString());
        Assert.Equal(new[] { longitude, latitude }, geometry.GetProperty("coordinates").EnumerateArray().Select(c => c.GetDouble()).ToArray());
    }
}

/// <summary>
/// The topology edits G-04 makes after pinning a time, as in sim11_reproducibility.sql: a transformer rating, a premise
/// moved to another transformer, a component rating, a new asset, and grid state events, one of them a late report of
/// something that happened before the pinned time. None may show in a snapshot at the pinned time.
/// </summary>
internal static class SnapshotEdits
{
    public static string Sql(DateTimeOffset pinned) => $"""
        UPDATE topology.neighborhood_transformers SET rated_capacity_kva = 50 WHERE neighborhood_transformer_code = 'FXD-XFMR-1';
        UPDATE topology.premises
        SET neighborhood_transformer_id = (SELECT neighborhood_transformer_id FROM topology.neighborhood_transformers WHERE neighborhood_transformer_code = 'FXD-XFMR-2')
        WHERE premise_code = 'FXD-HOME-01';
        UPDATE topology.asset_components SET rated_kwh = 1800
        WHERE asset_id = (SELECT asset_id FROM topology.assets WHERE asset_code = 'FXD-COMM-BESS');
        INSERT INTO topology.assets (asset_lifecycle_state_id, participation_state_id, in_service_date, asset_code, premise_id,
                                     interconnection_type_id, rated_p_min_kw, rated_p_max_kw, rated_kva)
        SELECT topology.asset_lifecycle_state_id('commissioned'), topology.participation_state_id('active'), DATE '2024-06-01',
               'G04-NEW-BESS', premise_id, (SELECT interconnection_type_id FROM topology.interconnection_types WHERE internal_code = 'btm'), -5, 5, 5
        FROM topology.premises WHERE premise_code = 'FXD-HOME-02';
        {GridStateEventSql.Node(GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-2", GridStates.ConnectedDeenergized, pinned.AddMinutes(-5))};
        {GridStateEventSql.Node(GridNodeLevels.Microgrid, "FXD-MG", GridStates.Islanded)};
        """;
}
