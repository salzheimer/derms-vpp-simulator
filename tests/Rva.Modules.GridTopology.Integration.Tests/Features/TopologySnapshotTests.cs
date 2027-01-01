using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Contracts.Snapshots;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure.FaultInjection;
using Rva.Modules.GridTopology.Integration.Tests.Parity;
using Rva.Modules.GridTopology.Persistence;
using Rva.SharedKernel.ReferenceCodes;
using Rva.SharedKernel.Results;
using Rva.SharedKernel.Units;

namespace Rva.Modules.GridTopology.Integration.Tests.Features;

/// <summary>
/// G-02, G-03, G-04 (contract), and the expected failures at the contract: <see cref="IGridTopologyQueries.GetTopologySnapshotAsync"/>
/// on fixture D (plan p1-s01g, D15, X6).
/// </summary>
public class TopologySnapshotTests(PostgresContainerFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<string, string> Scopes => new()
    {
        { GridNodeLevels.Feeder, "FXD-FDR" },
        { GridNodeLevels.Feeder, "FXD-FDR-2" },
        { GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-1" },
        { GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-2" },
        { GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-SCH" },
        { GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-OTHER" },
        { GridNodeLevels.Premise, "FXD-HOME-01" },
        { GridNodeLevels.Premise, "FXD-HOME-07" },
        { GridNodeLevels.Premise, "FXD-SCHOOL" },
        { GridNodeLevels.Premise, "FXD-OTHER-HOME" },
        { GridNodeLevels.Microgrid, "FXD-MG" },
    };

    [Theory]
    [MemberData(nameof(Scopes))]
    public async Task G02_each_scope_holds_exactly_the_reference_assets_and_nodes_of_its_subtree(string level, string code)
    {
        await using var context = await ReadContext.CreateAsync(postgres);
        await context.ExecuteAsync(TopologySnapshotEndpointTests.NotCommissionedAssets);
        var at = await context.NowAsync();

        var snapshot = Success(await context.QueryAsync(q => q.GetTopologySnapshotAsync(level, code, SnapshotDetail.Assets, at, Token)));

        Assert.Equal((level, code), (snapshot.Root.Level, snapshot.Root.Code));
        Assert.Equal(await context.GridNodeIdAsync(Table(level), code), snapshot.Root.GridNodeId);
        Assert.Equal(SnapshotDetail.Assets, snapshot.Detail);
        Assert.Equal(at, snapshot.AsOf);
        Assert.Equal(snapshot.Root, snapshot.Nodes[0].Node);

        var expected = await ReferenceQueries.ScopeAssetsAsync(context.Database, level, code, at, Token);
        Assert.Equal(expected.Order(StringComparer.Ordinal), snapshot.Assets.Select(a => a.Asset.Code).Order(StringComparer.Ordinal));
        Assert.Equal(snapshot.Assets.Count, snapshot.Assets.Select(a => a.Asset.Id).Distinct().Count());

        // Each asset is the asset GetAssetAsync reads at the same time, with the grid state GetGridStateAsync derives.
        foreach (var asset in snapshot.Assets)
        {
            Assert.Equal(Success(await context.QueryAsync(q => q.GetAssetAsync(asset.Asset.Id, at, Token))), asset.Asset);
            Assert.Equal(Success(await context.QueryAsync(q => q.GetGridStateAsync(asset.Asset.Id, at, Token))), asset.GridState);
            Assert.Null(asset.Components);
        }

        // Nodes: the hierarchy below the root, each once, after its parent. Which nodes a microgrid scope holds beyond
        // the microgrid itself, and whether a feeder scope lists the microgrid whose PCC is on it, are not fixed here.
        AssertParentsFirst(snapshot);
        if (level != GridNodeLevels.Microgrid)
        {
            var reference = await ReferenceQueries.ScopeNodesAsync(context.Database, level, code, at, Token);
            Assert.Equal(
                reference.Where(n => n.Level != GridNodeLevels.Microgrid).Select(n => (n.Level, n.Code, n.GridNodeId, n.ParentGridNodeId)).Order(),
                snapshot.Nodes.Where(n => n.Node.Level != GridNodeLevels.Microgrid)
                    .Select(n => (n.Node.Level, n.Node.Code, n.Node.GridNodeId.Value, n.Parent?.GridNodeId.Value)).Order());
        }
    }

    [Fact]
    public async Task G02_the_node_attributes_are_those_of_each_level()
    {
        await using var context = await ReadContext.CreateAsync(postgres);

        var snapshot = Success(await context.QueryAsync(q => q.GetTopologySnapshotAsync(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Nodes, null, Token)));

        var substation = Node(snapshot, GridNodeLevels.Substation, "FXD-SUB");
        Assert.Null(substation.Parent);
        Assert.Equal(new KilovoltAmperes(20000), substation.RatedCapacityKva);
        var feeder = Node(snapshot, GridNodeLevels.Feeder, "FXD-FDR");
        Assert.Equal(substation.Node, feeder.Parent);
        Assert.Equal((new KilovoltAmperes(6000), 12.47), (feeder.RatedCapacityKva!.Value, feeder.NominalVoltageKv!.Value));
        var school = Node(snapshot, GridNodeLevels.NeighborhoodTransformer, "FXD-XFMR-SCH");
        Assert.Equal(feeder.Node, school.Parent);
        Assert.Equal((new KilovoltAmperes(300), 480.0), (school.RatedCapacityKva!.Value, school.SecondaryVoltageV!.Value));
        var premise = Node(snapshot, GridNodeLevels.Premise, "FXD-SCHOOL");
        Assert.Equal(school.Node, premise.Parent);
        Assert.Equal(new KilovoltAmperes(250), premise.RatedCapacityKva);
        Assert.Equal(new SiteSnapshot(premise.Node, "commercial_industrial", new KilovoltAmperes(250), null, true), premise.Site);
        var microgrid = Node(snapshot, GridNodeLevels.Microgrid, "FXD-MG");
        Assert.Equal(feeder.Node, microgrid.Parent);
        Assert.Null(microgrid.RatedCapacityKva);
        Assert.False(microgrid.IsRated);
        Assert.Equal(new MicrogridSnapshot(microgrid.Node, new Kilowatts(1000), new Kilowatts(500), true), microgrid.Microgrid);
        Assert.True(feeder.IsRated);
        Assert.All(snapshot.Nodes, n => Assert.Null(n.Location));   // fixture D records no locations
    }

    [Fact]
    public async Task G02_an_unrated_feeder_is_reported_as_unrated_never_unbounded()
    {
        await using var context = await ReadContext.CreateAsync(postgres);
        await context.ExecuteAsync("UPDATE topology.feeders SET rated_capacity_kva = NULL WHERE feeder_code = 'FXD-FDR-2'");

        var snapshot = Success(await context.QueryAsync(q => q.GetTopologySnapshotAsync(GridNodeLevels.Feeder, "FXD-FDR-2", SnapshotDetail.Nodes, null, Token)));

        var feeder = snapshot.Nodes[0];
        Assert.Equal((GridNodeLevels.Feeder, "FXD-FDR-2"), (feeder.Node.Level, feeder.Node.Code));
        Assert.Null(feeder.RatedCapacityKva);
        Assert.False(feeder.IsRated);
    }

    [Fact]
    public async Task G03_nodes_detail_has_no_assets_and_components_detail_adds_each_assets_components()
    {
        await using var context = await ReadContext.CreateAsync(postgres);
        var at = await context.NowAsync();

        async Task<TopologySnapshot> Read(string level, string code, string detail) =>
            Success(await context.QueryAsync(q => q.GetTopologySnapshotAsync(level, code, detail, at, Token)));

        var nodes = await Read(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Nodes);
        var assets = await Read(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Assets);
        var components = await Read(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Components);

        Assert.Equal(SnapshotDetail.Nodes, nodes.Detail);
        Assert.Empty(nodes.Assets);
        Assert.Equal(Canonical(assets.Nodes), Canonical(nodes.Nodes));
        Assert.Equal(Canonical(assets.Nodes), Canonical(components.Nodes));

        Assert.Equal(SnapshotDetail.Components, components.Detail);
        Assert.Equal(24, assets.Assets.Count);
        Assert.Equal(assets.Assets.Select(a => a.Asset), components.Assets.Select(a => a.Asset));
        Assert.All(assets.Assets, a => Assert.Null(a.Components));
        Assert.All(components.Assets, a => Assert.NotNull(a.Components));

        var community = Assert.Single(components.Assets.Single(a => a.Asset.Code == "FXD-COMM-BESS").Components!);
        Assert.Equal(new AssetComponentSnapshot(new TechnologyTypeCode("bess"), null, 4, new Kilowatts(500), new KilowattHours(2000)), community);
        Assert.Empty(components.Assets.Single(a => a.Asset.Code == "FXD-HOME-01-BESS").Components!);

        var hybrid = Success(await context.QueryAsync(q => q.GetTopologySnapshotAsync(GridNodeLevels.Premise, "FXA-PREM", SnapshotDetail.Components, at, Token)));
        Assert.Equal(
            new[]
            {
                new AssetComponentSnapshot(new TechnologyTypeCode("bess"), "fxa_battery_5kw_10kwh", 2, new Kilowatts(10), new KilowattHours(20)),
                new AssetComponentSnapshot(new TechnologyTypeCode("solar_pv"), "fxa_pv_module_400w", 25, new Kilowatts(10), null),
            },
            Assert.Single(hybrid.Assets).Components!.OrderBy(c => c.Technology.Value, StringComparer.Ordinal));
    }

    [Fact]
    public async Task G04_a_pinned_asOf_gives_the_same_snapshot_before_and_after_an_edit()
    {
        await using var context = await ReadContext.CreateAsync(postgres);
        var pinned = await context.NowAsync();

        async Task<string> ReadAsync(DateTimeOffset? at) =>
            Canonical(Success(await context.QueryAsync(q => q.GetTopologySnapshotAsync(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Components, at, Token))));

        var before = await ReadAsync(pinned);
        await context.ExecuteAsync(SnapshotEdits.Sql(pinned));
        var after = await ReadAsync(pinned);
        var current = await ReadAsync(null);

        Assert.Equal(before, after);
        Assert.NotEqual(Without(before, "asOf"), Without(current, "asOf"));
    }

    [Fact]
    public async Task G04_a_current_snapshot_reads_one_version_and_equals_the_snapshot_pinned_at_the_time_it_reports()
    {
        // X6: a change committed while the current read is running, after the first of its statements that reads the
        // topology or grid state tables, must not show in it: the snapshot it returns equals the one read again as of the
        // time it reports. Lookup loads and clock reads are not counted.
        var reads = 0;
        string? connectionString = null;
        var hook = new CommandHook(sql => ReadsTopology(sql) && Interlocked.Increment(ref reads) == 2, () =>
        {
            using var other = new NpgsqlConnection(connectionString + ";Pooling=false");
            other.Open();
            using var change = new NpgsqlCommand(SnapshotEdits.Sql(DateTimeOffset.UtcNow.AddMinutes(-10)), other);
            change.ExecuteNonQuery();
        });
        await using var context = await ReadContext.CreateAsync(postgres, configure: services =>
            services.ConfigureDbContext<GridTopologyDbContext>((_, options) => options.AddInterceptors(hook)));
        connectionString = context.Database.ConnectionString;

        var current = Success(await context.QueryAsync(q => q.GetTopologySnapshotAsync(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Components, null, Token)));
        var edited = await context.Database.ScalarAsync<double>(
            "SELECT rated_capacity_kva FROM topology.neighborhood_transformers WHERE neighborhood_transformer_code = 'FXD-XFMR-1'", Token);
        var pinned = Success(await context.QueryAsync(q => q.GetTopologySnapshotAsync(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Components, current.AsOf, Token)));

        Assert.Equal(50, edited);   // the concurrent edit did commit, during the current read
        Assert.Equal(Canonical(pinned), Canonical(current));
    }

    /// <summary>A statement that reads the hierarchy, asset, component, or grid state tables (directly or as of a time).</summary>
    private static bool ReadsTopology(string sql) =>
        new[]
        {
            "topology.substations", "topology.feeders", "topology.neighborhood_transformers", "topology.premises",
            "topology.microgrids", "topology.assets", "topology.asset_components", "topology.grid_state_events", "topology.latest_grid_states",
        }.Any(table => sql.Contains(table, StringComparison.Ordinal));

    [Theory]
    [InlineData(GridNodeLevels.Substation, "NO-SUCH-SUB")]
    [InlineData(GridNodeLevels.Feeder, "FXD-SUB")]
    [InlineData(GridNodeLevels.Premise, "FXD-XFMR-1")]
    public async Task G10_an_unknown_root_is_NotFound_at_the_contract(string level, string code)
    {
        await using var context = await ReadContext.CreateAsync(postgres);

        var result = await context.QueryAsync(q => q.GetTopologySnapshotAsync(level, code, SnapshotDetail.Assets, null, Token));

        Assert.Equal((ErrorKind.NotFound, GridTopologyErrors.NodeNotFound), (result.Error.Kind, result.Error.Code));
    }

    [Theory]
    [InlineData("transformer", "FXD-XFMR-1", SnapshotDetail.Assets, GridTopologyErrors.NodeQueryInvalid)]
    [InlineData(GridNodeLevels.Substation, "", SnapshotDetail.Assets, GridTopologyErrors.NodeQueryInvalid)]
    [InlineData(GridNodeLevels.Substation, "FXD-SUB", "hierarchy", GridTopologyErrors.SnapshotDetailInvalid)]
    [InlineData(GridNodeLevels.Substation, "FXD-SUB", "full", GridTopologyErrors.SnapshotDetailInvalid)]
    public async Task G11_an_invalid_level_code_or_detail_is_a_Validation_error_at_the_contract(string level, string code, string detail, string errorCode)
    {
        await using var context = await ReadContext.CreateAsync(postgres);

        var result = await context.QueryAsync(q => q.GetTopologySnapshotAsync(level, code, detail, null, Token));

        Assert.Equal((ErrorKind.Validation, errorCode), (result.Error.Kind, result.Error.Code));
    }

    [Fact]
    public async Task G12_asOf_in_the_future_is_a_Validation_error_and_before_the_root_existed_NotFound_at_the_contract()
    {
        await using var context = await ReadContext.CreateAsync(postgres);
        var beforeFeeder = await context.NowAsync();
        await context.ExecuteAsync("""
            INSERT INTO topology.feeders (substation_id, feeder_code, nominal_voltage_kv, rated_capacity_kva)
            SELECT substation_id, 'G12-FDR', 12.47, 6000 FROM topology.substations WHERE substation_code = 'FXD-SUB'
            """);

        var future = await context.QueryAsync(q => q.GetTopologySnapshotAsync(GridNodeLevels.Feeder, "G12-FDR", SnapshotDetail.Assets, DateTimeOffset.UtcNow.AddDays(1), Token));
        var before = await context.QueryAsync(q => q.GetTopologySnapshotAsync(GridNodeLevels.Feeder, "G12-FDR", SnapshotDetail.Assets, beforeFeeder, Token));

        Assert.Equal((ErrorKind.Validation, GridTopologyErrors.AsOfInFuture), (future.Error.Kind, future.Error.Code));
        Assert.Equal((ErrorKind.NotFound, GridTopologyErrors.NodeNotFound), (before.Error.Kind, before.Error.Code));
    }

    [Fact]
    public async Task The_database_down_is_an_exception_to_the_caller_never_a_snapshot()
    {
        var outage = new DatabaseOutage { Unreachable = true };
        await using var context = await ReadContext.CreateAsync(postgres, configure: services =>
            services.ConfigureDbContext<GridTopologyDbContext>((_, options) => options.AddInterceptors(outage)));

        var failure = await Record.ExceptionAsync(() =>
            context.QueryAsync(q => q.GetTopologySnapshotAsync(GridNodeLevels.Substation, "FXD-SUB", SnapshotDetail.Assets, null, Token)));

        Assert.IsAssignableFrom<NpgsqlException>(Unwrap(failure));
    }

    internal static T Success<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, result.IsFailure ? $"{result.Error.Code}: {result.Error.Message}" : null);
        return result.Value;
    }

    /// <summary>A snapshot as text, member by member, for comparing two snapshots (records compare lists by reference).</summary>
    internal static string Canonical(object value) => JsonSerializer.Serialize(value, CanonicalOptions);

    private static readonly JsonSerializerOptions CanonicalOptions = new() { WriteIndented = true };

    private static string Without(string canonical, string member)
    {
        using var document = JsonDocument.Parse(canonical);
        return string.Join("\n", document.RootElement.EnumerateObject()
            .Where(p => !string.Equals(p.Name, member, StringComparison.OrdinalIgnoreCase)).Select(p => p.Name + "=" + p.Value.GetRawText()));
    }

    private static void AssertParentsFirst(TopologySnapshot snapshot)
    {
        var inScope = snapshot.Nodes.Select(n => n.Node.GridNodeId).ToHashSet();
        var seen = new HashSet<Rva.SharedKernel.Identifiers.GridNodeId>();
        foreach (var node in snapshot.Nodes)
        {
            if (node.Parent is { } parent && inScope.Contains(parent.GridNodeId))
                Assert.Contains(parent.GridNodeId, seen);
            Assert.True(seen.Add(node.Node.GridNodeId), $"{node.Node.Level} {node.Node.Code} appears twice");
        }
    }

    private static TopologyNodeSnapshot Node(TopologySnapshot snapshot, string level, string code) =>
        snapshot.Nodes.Single(n => n.Node.Level == level && n.Node.Code == code);

    private static Exception? Unwrap(Exception? e)
    {
        for (var current = e; current is not null; current = current.InnerException)
        {
            if (current is NpgsqlException)
                return current;
        }

        return e;
    }

    private static string Table(string level) => level switch
    {
        GridNodeLevels.Substation => "substations",
        GridNodeLevels.Feeder => "feeders",
        GridNodeLevels.NeighborhoodTransformer => "neighborhood_transformers",
        GridNodeLevels.Premise => "premises",
        GridNodeLevels.Microgrid => "microgrids",
        _ => throw new ArgumentOutOfRangeException(nameof(level), level, null),
    };
}
