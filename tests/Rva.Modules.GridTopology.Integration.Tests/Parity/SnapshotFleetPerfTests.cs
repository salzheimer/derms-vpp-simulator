using System.Diagnostics;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Contracts.Snapshots;
using Rva.Modules.GridTopology.Integration.Tests.Features;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

namespace Rva.Modules.GridTopology.Integration.Tests.Parity;

/// <summary>
/// G-05: the topology snapshot of a generated substation of 50,051 nodes and 49,000 assets within a time budget. Opt-in
/// (<c>RVA_PERF_TESTS=1</c>, as C-34): it times a call rather than checking behavior.
/// </summary>
public class SnapshotFleetPerfTests(PostgresContainerFixture postgres)
{
    /// <summary>
    /// Provisional: the plan sets no number. For the contract call at <c>components</c> detail, as of a pinned time,
    /// warm pool, local container. A review item for the spec review.
    /// </summary>
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(10);

    private static readonly GeneratedFleet Fleet = new("G05", Feeders: 50, TransformersPerFeeder: 20, PremisesPerTransformer: 49);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>G-05 runs only when RVA_PERF_TESTS=1, as C-34 does.</summary>
    public static bool PerfTestsEnabled => DevTopologyTests.PerfTestsEnabled;

    [Fact(Skip = "Opt-in timing check: set RVA_PERF_TESTS=1", SkipUnless = nameof(PerfTestsEnabled))]
    public async Task G05_a_50000_node_substation_snapshot_is_read_within_the_budget()
    {
        await using var context = await ReadContext.CreateAsync(postgres, TestDatabaseTemplate.Empty);
        await Fleet.CreateAsync(context.Database, Token);
        await context.ExecuteAsync("ANALYZE");
        var at = await context.NowAsync();
        Assert.Equal(50_051, Fleet.Nodes);

        // Warm the pool and the lookups on a small scope first.
        TopologySnapshotTests.Success(await context.QueryAsync(q =>
            q.GetTopologySnapshotAsync(GridNodeLevels.Premise, "G05-F1-X1-P1", SnapshotDetail.Components, at, Token)));

        var clock = Stopwatch.StartNew();
        var snapshot = TopologySnapshotTests.Success(await context.QueryAsync(q =>
            q.GetTopologySnapshotAsync(GridNodeLevels.Substation, Fleet.SubstationCode, SnapshotDetail.Components, at, Token)));
        clock.Stop();

        Assert.Equal(Fleet.Nodes, snapshot.Nodes.Count);
        Assert.Equal(Fleet.Assets, snapshot.Assets.Count);
        Assert.True(clock.Elapsed <= Budget, $"The snapshot took {clock.Elapsed.TotalSeconds:F1} s; the budget is {Budget.TotalSeconds} s.");
    }
}
