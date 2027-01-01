using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Contracts.Snapshots;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure.FaultInjection;
using Rva.Modules.GridTopology.Persistence;

namespace Rva.Modules.GridTopology.Integration.Tests.Features;

/// <summary>
/// G-20 and G-21: failures while the topology snapshot is streaming. The scope is a generated substation large enough
/// (about 15 MB of NDJSON) that the response is still being written, and the database still being read, when the client
/// has its first line: the in-memory test server holds only about 64 KB that the client has not read.
/// </summary>
public class TopologySnapshotStreamFailureTests(PostgresContainerFixture postgres)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private static readonly GeneratedFleet Fleet = new("GST", Feeders: 20, TransformersPerFeeder: 20, PremisesPerTransformer: 50);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task G20_a_client_that_disconnects_mid_stream_stops_the_query_releases_the_connection_and_logs_no_error()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await Fleet.CreateAsync(database, Token);
        var completion = new RequestCompletion(SnapshotStream.Path);
        await using var host = new TopologyHostFactory(database.ConnectionString, configureServices: services =>
            services.AddSingleton<IStartupFilter>(completion));
        using var client = host.CreateClient();

        var response = await client.GetAsync(
            SnapshotStream.Url(GridNodeLevels.Substation, Fleet.SubstationCode, SnapshotDetail.Components), HttpCompletionOption.ResponseHeadersRead, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Token));
        var header = await reader.ReadLineAsync(Token);
        Assert.Contains("\"record\":\"snapshot\"", header, StringComparison.Ordinal);
        Assert.False(completion.HasCompleted, "the server finished before the client left; the scope is too small to test a disconnect");

        response.Dispose();   // the client goes away mid-stream
        await completion.WaitAsync(Timeout);

        // Query stopped and connection released: nothing of the request is still running or holds a transaction open.
        var busy = await database.ScalarAsync<long>("""
            SELECT count(*) FROM pg_stat_activity
            WHERE datname = current_database() AND pid <> pg_backend_pid() AND backend_type = 'client backend'
              AND state IN ('active', 'idle in transaction', 'idle in transaction (aborted)')
            """, Token);
        Assert.Equal(0, busy);
        Assert.Empty(host.Logs.Errors);

        // The host keeps serving.
        var next = await SnapshotStream.GetAsync(client, SnapshotStream.Url(GridNodeLevels.Substation, "FXA-SUB", SnapshotDetail.Assets), Token);
        Assert.Single(next.Assets);
    }

    [Fact]
    public async Task G21_the_database_failing_mid_stream_ends_the_response_without_its_end_marker_and_logs_one_error()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await Fleet.CreateAsync(database, Token);
        var completion = new RequestCompletion(SnapshotStream.Path);
        var fault = new MidReadFault(database.ConnectionString);
        await using var host = new TopologyHostFactory(database.ConnectionString, configureServices: services =>
        {
            services.AddSingleton<IStartupFilter>(completion);
            services.ConfigureDbContext<GridTopologyDbContext>((_, options) => options.AddInterceptors(fault));
        });
        using var client = host.CreateClient();

        using var response = await client.GetAsync(
            SnapshotStream.Url(GridNodeLevels.Substation, Fleet.SubstationCode, SnapshotDetail.Components), HttpCompletionOption.ResponseHeadersRead, Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(SnapshotStream.ContentType, response.Content.Headers.ContentType?.MediaType);
        var reader = new StreamReader(await response.Content.ReadAsStreamAsync(Token));
        var header = await reader.ReadLineAsync(Token);
        Assert.Contains("\"record\":\"snapshot\"", header, StringComparison.Ordinal);

        fault.Arm();   // FI-2: the next database access of the request breaks its connection
        var (rest, _) = await SnapshotStream.ReadRestAsync(reader, Token);
        await completion.WaitAsync(Timeout);

        Assert.Equal(1, fault.Fired);
        // Cut short, and detectably so: no end marker, and fewer records than the scope holds.
        Assert.DoesNotContain(rest, line => line.Contains("\"record\":\"end\"", StringComparison.Ordinal));
        Assert.True(rest.Count < Fleet.Nodes + Fleet.Assets, $"{rest.Count} lines arrived after the header");

        // Logged once at Error, with the database failure, not a stub's NotImplementedException.
        var error = Assert.Single(host.Logs.Errors);
        Assert.NotNull(error.TraceId);
        Assert.Contains(Chain(error.Exception), e => e is NpgsqlException);
        Assert.DoesNotContain(Chain(error.Exception), e => e is NotImplementedException);

        // U4: the host keeps serving once the fault is gone.
        var next = await SnapshotStream.GetAsync(client, SnapshotStream.Url(GridNodeLevels.Substation, "FXA-SUB", SnapshotDetail.Assets), Token);
        Assert.Single(next.Assets);
    }

    private static IEnumerable<Exception> Chain(Exception? exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            yield return e;
            if (e is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Chain))
                    yield return inner;
            }
        }
    }
}
