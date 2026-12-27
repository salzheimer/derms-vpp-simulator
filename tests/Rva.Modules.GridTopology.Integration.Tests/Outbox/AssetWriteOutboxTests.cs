using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Rva.Modules.GridTopology.Contracts;
using Rva.Modules.GridTopology.Integration.Tests.Hosting;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure.FaultInjection;
using Rva.Modules.GridTopology.Persistence;
using Rva.Modules.GridTopology.Persistence.Outbox;
using static Rva.Modules.GridTopology.Integration.Tests.Infrastructure.AssetWrites;

namespace Rva.Modules.GridTopology.Integration.Tests.Outbox;

/// <summary>
/// E-30 to E-36: asset writes under races and faults, through the real host in Production. A committed asset version
/// always has its outbox event, written by the same transaction; a failed write leaves no asset, component, history,
/// or outbox row (U1), answers sanitized problem+json (U2), is logged once at Error (U3), and the host keeps serving
/// (U4). Each test ends with the outbox invariant sweep (E-36) over everything it wrote.
/// </summary>
public class AssetWriteOutboxTests(PostgresContainerFixture postgres)
{
    private static readonly TimeSpan RaceWindow = TimeSpan.FromSeconds(10);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------ E-30, E-31: races (UF -> EF)

    [Fact]
    public async Task E30_two_concurrent_registrations_of_one_code_with_different_bodies_give_one_201_and_one_409()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        var barrier = new CommandBarrier(IsAssetInsert, parties: 2, RaceWindow);
        await using var host = new TopologyHostFactory(database.ConnectionString, configureServices: services =>
            services.ConfigureDbContext<GridTopologyDbContext>((_, options) => options.AddInterceptors(barrier)));
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);
        var assetsBefore = await database.CountAsync("topology.assets", Token);

        var responses = await Task.WhenAll(
            PostAsync(client, Assets, Battery("E30-RACE", FixtureCodes.FixtureAPremise)),
            PostAsync(client, Assets, Battery("E30-RACE", "FXD-HOME-05")));

        Assert.Equal(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }, responses.Select(r => r.StatusCode).Order());
        await ProblemAssertions.AssertSanitizedProblemAsync(responses.Single(r => r.StatusCode == HttpStatusCode.Conflict),
            HttpStatusCode.Conflict, GridTopologyErrors.DuplicateCode);
        Assert.Equal(1L, await AssetCountAsync(database, "E30-RACE"));
        Assert.Equal(assetsBefore + 1, await database.CountAsync("topology.assets", Token));
        Assert.Single(await OutboxRowsAsync(database));
        Assert.Equal(1, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    [Fact]
    public async Task E31_two_concurrent_lifecycle_changes_give_one_success_and_one_concurrent_change_409()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await InsertAssetAsync(database, "E31-RACE", "planned", "not_enrolled");
        var barrier = new CommandBarrier(IsAssetUpdate, parties: 2, RaceWindow);
        await using var host = new TopologyHostFactory(database.ConnectionString, configureServices: services =>
            services.ConfigureDbContext<GridTopologyDbContext>((_, options) => options.AddInterceptors(barrier)));
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);

        var responses = await Task.WhenAll(
            PostAsync(client, Lifecycle("E31-RACE"), LifecycleBody("installed")),
            PostAsync(client, Lifecycle("E31-RACE"), LifecycleBody("commissioned", inServiceDate: "2025-03-01")));

        Assert.Equal(2, barrier.Arrived);   // both read the same version and raced to update it
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }, responses.Select(r => r.StatusCode).Order());
        await ProblemAssertions.AssertSanitizedProblemAsync(responses.Single(r => r.StatusCode == HttpStatusCode.Conflict),
            HttpStatusCode.Conflict, GridTopologyErrors.ConcurrentChange);
        Assert.Equal(1L, await HistoryCountAsync(database, "E31-RACE"));
        Assert.Single(await OutboxRowsAsync(database));
        Assert.Equal(1, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    // ------------------------------------------------------------------ E-32: the outbox write fails (FI-4)

    [Fact]
    public async Task E32_a_failed_outbox_write_on_registration_is_a_sanitized_500_and_writes_nothing()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        var fault = new OutboxFault();
        await using var host = HostWith(database, fault);
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Assets, FixtureAShaped("E32-HOME"));

        var traceId = await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.InternalServerError, "Rva.UnexpectedError",
            InjectedFaultException.Marker);
        AssertInjectedFaultLogged(host.Logs, traceId, fault);
        Assert.Equal(before, await CountRowsAsync(database));                                       // U1
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", Token)).StatusCode);       // U4

        fault.Failing = false;
        var retried = await PostAsync(client, Assets, FixtureAShaped("E32-HOME"));
        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        Assert.Equal(1, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    [Fact]
    public async Task E32_a_failed_outbox_write_on_a_lifecycle_change_is_a_sanitized_500_and_writes_nothing()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await InsertAssetAsync(database, "E32-ASSET", "planned", "not_enrolled");
        var fault = new OutboxFault();
        await using var host = HostWith(database, fault);
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);
        var before = await CountRowsAsync(database);

        var response = await PostAsync(client, Lifecycle("E32-ASSET"), LifecycleBody("installed"));

        var traceId = await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.InternalServerError, "Rva.UnexpectedError",
            InjectedFaultException.Marker);
        AssertInjectedFaultLogged(host.Logs, traceId, fault);
        Assert.Equal(before, await CountRowsAsync(database));
        Assert.Equal("planned", (await StateAsync(database, "E32-ASSET")).Lifecycle);

        fault.Failing = false;
        var retried = await PostAsync(client, Lifecycle("E32-ASSET"), LifecycleBody("installed"));
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
        Assert.Equal(1, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    // ------------------------------------------------------------------ E-33: connection killed before commit (FI-2)

    [Fact]
    public async Task E33_a_connection_killed_after_the_asset_insert_before_commit_is_a_503_and_commits_nothing()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        var commit = new CommitFault(database.ConnectionString);
        await using var host = HostWith(database, commit: commit);
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);
        var before = await CountRowsAsync(database);
        commit.Arm(CommitFaultMode.KillConnection);

        var response = await PostAsync(client, Assets, FixtureAShaped("E33-HOME"));

        Assert.Equal(1, commit.Fired);
        Assert.True(commit.AssetWriteBeforeFault);
        Assert.Contains(commit.Commands, IsAssetInsert);
        var traceId = await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.ServiceUnavailable, "Rva.DatabaseUnavailable");
        ProblemAssertions.AssertOneErrorLogged(host.Logs, traceId);
        Assert.Equal(before, await CountRowsAsync(database));                                       // U1
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", Token)).StatusCode);

        var retried = await PostAsync(client, Assets, FixtureAShaped("E33-HOME"));                 // U4: the fault fired once
        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        Assert.Equal(1, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    // ------------------------------------------------------------------ E-34: cancelled during commit (FI-7)

    [Fact]
    public async Task E34_a_request_cancelled_during_commit_is_committed_with_its_event_or_not_at_all()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        var commit = new CommitFault(database.ConnectionString);
        var completion = new RequestCompletion(Assets);
        await using var host = HostWith(database, commit: commit, configure: services => services.AddSingleton<IStartupFilter>(completion));
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);
        var before = await CountRowsAsync(database);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        commit.Arm(CommitFaultMode.Cancel, caller.Cancel);

        try
        {
            await client.PostAsync(Assets, System.Net.Http.Json.JsonContent.Create(FixtureAShaped("E34-HOME")), caller.Token);
        }
        catch (OperationCanceledException) when (caller.IsCancellationRequested)
        {
            // The client gave up; the server finishes the request on its own.
        }
        await completion.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(1, commit.Fired);
        var after = await CountRowsAsync(database);
        if (await AssetCountAsync(database, "E34-HOME") == 1)
        {
            var row = Assert.Single(await OutboxRowsAsync(database));
            Assert.Equal("AssetRegistered.v1", row.EventType);
            Assert.Equal(await AssetWrittenByAsync(database, "E34-HOME"), row.WrittenBy);
            Assert.Equal(before.Assets + 1, after.Assets);
        }
        else
        {
            Assert.Equal(before, after);
        }
        await AssertEveryVersionHasItsEventAsync(database, since);   // never an asset without its event
    }

    // ------------------------------------------------------------------ E-35: the lifecycle trigger rejects a change (FI-5)

    [Fact]
    public async Task E35_the_database_rejecting_a_lifecycle_change_the_domain_allowed_is_a_500_logged_as_a_validation_gap()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await using var host = new TopologyHostFactory(database.ConnectionString);
        using var client = host.CreateClient();
        var before = await CountRowsAsync(database);

        var response = await client.PostAsync(TestEndpoints.BreakAssetLifecycle, null, Token);

        var traceId = await ProblemAssertions.AssertSanitizedProblemAsync(response, HttpStatusCode.InternalServerError, "Rva.UnexpectedError",
            "in_service_date", "check_asset_lifecycle");
        var logged = ProblemAssertions.AssertOneErrorLogged(host.Logs, traceId);
        var rejection = Assert.IsType<PostgresException>(Chain(logged.Exception).FirstOrDefault(e => e is PostgresException));
        Assert.Equal(PostgresErrorCodes.CheckViolation, rejection.SqlState);
        Assert.Contains("in_service_date", rejection.MessageText, StringComparison.Ordinal);
        // The database rejected something the domain accepted: the entry says so (plan section 4).
        Assert.True(
            logged.RenderMessage().Contains("validation gap", StringComparison.OrdinalIgnoreCase)
            || Chain(logged.Exception).Any(e => e.Message.Contains("validation gap", StringComparison.OrdinalIgnoreCase)),
            $"The Error entry does not call the rejection a validation gap: {logged.RenderMessage()}");
        Assert.Equal(before, await CountRowsAsync(database));                                       // U1
        Assert.Equal(new AssetState("commissioned", "active", "2024-06-01", null), await StateAsync(database, FixtureCodes.FixtureAAsset));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", Token)).StatusCode);
    }

    // ------------------------------------------------------------------ E-36: the invariant over a run of writes and faults

    [Fact]
    public async Task E36_after_successes_rejections_and_faults_every_committed_asset_version_has_its_outbox_event()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        await InsertAssetAsync(database, "E36-ARRANGED", "commissioned", "not_enrolled", "2024-06-01");
        var outbox = new OutboxFault { Failing = false };
        var commit = new CommitFault(database.ConnectionString);
        await using var host = HostWith(database, outbox, commit);
        using var client = host.CreateClient();
        var since = await database.NowAsync(Token);

        // Successes, a no-op, and expected failures.
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(client, Assets, FixtureAShaped("E36-A"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, Assets, FixtureAShaped("E36-A"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(client, Assets, Battery("E36-A", "FXD-HOME-06"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, Lifecycle("E36-A"), LifecycleBody("installed"))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(client, Participation("E36-A"), ParticipationBody("active"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, Participation("E36-ARRANGED"), ParticipationBody("active"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, Participation("E36-ARRANGED"), ParticipationBody("active"))).StatusCode);

        // FI-4: the outbox write fails.
        outbox.Failing = true;
        Assert.Equal(HttpStatusCode.InternalServerError, (await PostAsync(client, Assets, FixtureAShaped("E36-B"))).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await PostAsync(client, Lifecycle("E36-A"), LifecycleBody("commissioned", inServiceDate: "2025-03-01"))).StatusCode);
        outbox.Failing = false;

        // FI-2: the connection dies before commit.
        commit.Arm(CommitFaultMode.KillConnection);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostAsync(client, Assets, FixtureAShaped("E36-C"))).StatusCode);
        commit.Arm(CommitFaultMode.KillConnection);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await PostAsync(client, Participation("E36-ARRANGED"), ParticipationBody("suspended", "storm watch"))).StatusCode);

        // And the host goes on.
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, Lifecycle("E36-A"), LifecycleBody("commissioned", inServiceDate: "2025-03-01"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, Participation("E36-A"), ParticipationBody("active"))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await PostAsync(client, Assets, FixtureAShaped("E36-C"))).StatusCode);

        Assert.Equal(0L, await AssetCountAsync(database, "E36-B"));
        // E36-A: registered, installed, commissioned, active; E36-ARRANGED: active; E36-C: registered.
        Assert.Equal(6, await AssertEveryVersionHasItsEventAsync(database, since));
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The host with the FI-4 outbox decorator and/or the FI-2/FI-7 commit fault installed.</summary>
    private static TopologyHostFactory HostWith(TestDatabase database, OutboxFault? outbox = null, CommitFault? commit = null,
        Action<IServiceCollection>? configure = null) =>
        new(database.ConnectionString, configureServices: services =>
        {
            if (outbox is not null)
                services.AddScoped<IOutboxWriter>(provider =>
                    new FailingOutboxWriter(ActivatorUtilities.CreateInstance<OutboxWriter>(provider), outbox));
            if (commit is not null)
                services.ConfigureDbContext<GridTopologyDbContext>((_, options) => options.AddInterceptors(commit));
            configure?.Invoke(services);
        });

    /// <summary>U3 for FI-4: one Error entry, and its exception is the injected fault, not some other failure.</summary>
    private static void AssertInjectedFaultLogged(SerilogCapture logs, string traceId, OutboxFault fault)
    {
        Assert.True(fault.Hits >= 1, "The failing outbox writer was never called.");
        var logged = ProblemAssertions.AssertOneErrorLogged(logs, traceId);
        Assert.Contains(Chain(logged.Exception), e => e is InjectedFaultException);
    }

    private static IEnumerable<Exception> Chain(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
            if (current is AggregateException aggregate)
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Chain))
                    yield return inner;
        }
    }
}
