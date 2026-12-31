using System.Diagnostics;
using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Rva.Modules.GridTopology.Contracts.Events;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using Rva.Modules.GridTopology.Persistence.Outbox;
using Rva.SharedKernel.IntegrationEvents;
using static Rva.Modules.GridTopology.Integration.Tests.Infrastructure.AssetWrites;
using static Rva.Modules.GridTopology.Integration.Tests.Infrastructure.OutboxEvents;

namespace Rva.Modules.GridTopology.Integration.Tests.Outbox;

/// <summary>
/// The outbox relay in the real host, on the system clock (plan p1-s01f, F-02, F-05, F-24, F-25). Each test first
/// checks that the module runs the relay as a hosted service, so a missing registration fails as that, not as a timeout.
/// F-02 and F-05 use the host's own publisher and dispatcher, with handlers registered as a consuming module would.
/// </summary>
public class OutboxRelayHostTests(PostgresContainerFixture postgres)
{
    /// <summary>How long a delivery may take: the relay's poll on the system clock, plus the dispatcher.</summary>
    private static readonly TimeSpan Delivery = TimeSpan.FromSeconds(30);

    /// <summary>How long a retry after one failure may take: the relay's first backoff on the system clock.</summary>
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(10);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------ F-02: end to end

    [Fact]
    public async Task F02_a_registered_asset_reaches_a_consuming_modules_handler_with_matching_fields()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        var handler = new RecordingHandler();
        await using var host = new TopologyHostFactory(database.ConnectionString, configureServices: handler.AddTo, runOutboxRelay: true);
        using var client = host.CreateClient();
        HostedRelay(host);

        var response = await PostAsync(client, Assets, FixtureAShaped("F02-HOME"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await handler.WaitForAsync(r => r.Any(e => AssetCodeOf(e) == "F02-HOME"), Delivery);

        var received = Assert.IsType<AssetRegistered>(Assert.Single(handler.Received, e => AssetCodeOf(e) == "F02-HOME"));
        var assetId = await AssetIdAsync(database, "F02-HOME");
        var row = Assert.Single(await OutboxRowsAsync(database, assetId));
        Assert.Equal(row.EventId, received.EventId);
        Assert.Equal(assetId, received.AssetId.Value);
        Assert.Equal(new[] { "bess", "solar_pv" }, received.Technologies.Select(t => t.Value));
        Assert.Equal("btm", received.InterconnectionType.Value);
        Assert.Equal(-7.6, received.RatedPMinKw.Value);
        Assert.Equal(7.6, received.RatedPMaxKw.Value);
        Assert.Equal(7.6, received.RatedKva.Value);
        Assert.Null(received.ExportLimitKw);
        Assert.Equal("planned", received.LifecycleState);
        Assert.Equal("not_enrolled", received.ParticipationState);
    }

    // ------------------------------------------------------------------ F-05: per-asset order

    [Fact]
    public async Task F05_register_commission_decommission_are_delivered_in_that_order()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Fixtures, Token);
        var handler = new RecordingHandler();
        await using var host = new TopologyHostFactory(database.ConnectionString, configureServices: handler.AddTo, runOutboxRelay: true);
        using var client = host.CreateClient();
        HostedRelay(host);

        Assert.Equal(HttpStatusCode.Created, (await PostAsync(client, Assets, FixtureAShaped("F05-HOME"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, Lifecycle("F05-HOME"), LifecycleBody("commissioned", inServiceDate: "2025-03-01"))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(client, Lifecycle("F05-HOME"), LifecycleBody("decommissioned", decommissionedDate: "2025-06-01"))).StatusCode);
        await handler.WaitForAsync(r => r.Count(e => AssetCodeOf(e) == "F05-HOME") >= 3, Delivery);

        var delivered = handler.Received.Where(e => AssetCodeOf(e) == "F05-HOME").ToList();
        Assert.Collection(delivered,
            e => Assert.Equal("planned", Assert.IsType<AssetRegistered>(e).LifecycleState),
            e => Assert.Equal("commissioned", Assert.IsType<AssetUpdated>(e).LifecycleState),
            e => Assert.Equal("decommissioned", Assert.IsType<AssetDecommissioned>(e).LifecycleState));
        var rows = await OutboxRowsAsync(database, await AssetIdAsync(database, "F05-HOME"));
        Assert.Equal(rows.Select(r => r.EventId), delivered.Select(EventIdOf));
    }

    // ------------------------------------------------------------------ F-24: host shutdown during a batch

    [Fact]
    public async Task F24_host_shutdown_during_a_batch_stops_the_relay_in_time_and_marks_only_handed_over_rows_published()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        var events = Enumerable.Range(1, 5).Select(i => (IIntegrationEvent)Registered(i, $"F24-{i}")).ToList();
        for (var i = 0; i < events.Count; i++)
            await OutboxRows.InsertAsync(database, events[i], now.AddMinutes(i - events.Count));
        var publisher = new RecordingPublisher(TimeProvider.System);
        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Guid? held = null;
        publisher.BeforeHandOver = (e, call, cancellationToken) =>
        {
            if (call != 3)
                return Task.CompletedTask;
            held = EventIdOf(e);
            holding.TrySetResult();
            return RecordingPublisher.BlockUntilCancelledAsync(cancellationToken);
        };
        var host = new TopologyHostFactory(database.ConnectionString, configureServices: services =>
        {
            services.AddSingleton<IIntegrationEventPublisher>(publisher);
            services.Configure<HostOptions>(options => options.ShutdownTimeout = ShutdownTimeout);
        }, runOutboxRelay: true);
        OutboxRelay? relay = null;
        Stopwatch stopping;
        try
        {
            using var client = host.CreateClient();
            relay = HostedRelay(host);
            await holding.Task.WaitAsync(Delivery, Token);
        }
        finally
        {
            stopping = Stopwatch.StartNew();
            await host.DisposeAsync();
            stopping.Stop();
        }

        Assert.NotNull(relay);
        Assert.True(relay.ExecuteTask is { IsCompleted: true }, "The relay was still running when the host finished stopping.");
        Assert.True(stopping.Elapsed < ShutdownTimeout, $"Shutdown took {stopping.Elapsed}, beyond the {ShutdownTimeout} timeout.");
        var handedOver = publisher.HandedOver.Select(EventIdOf).ToHashSet();
        var published = await OutboxRows.PublishedAsync(database);
        Assert.Subset(handedOver, published.ToHashSet());
        Assert.DoesNotContain(held!.Value, published);
    }

    // ------------------------------------------------------------------ F-25: a bug-type exception in the loop (FI-4)

    [Fact]
    public async Task F25_a_null_reference_exception_in_the_loop_is_logged_at_error_and_the_relay_and_host_keep_running()
    {
        const string marker = "INJECTED-NRE-5d0c";
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var now = await database.NowAsync(Token);
        var original = Registered(1, "F25-BUG");
        await OutboxRows.InsertAsync(database, original, now.AddMinutes(-1));
        var publisher = new RecordingPublisher(TimeProvider.System);
        var injected = new NullReferenceException($"Object reference not set ({marker})");
        var hits = 0;
        publisher.BeforeHandOver = (_, call, _) =>
        {
            if (call != 1)
                return Task.CompletedTask;
            Interlocked.Increment(ref hits);
            throw injected;
        };
        await using var host = new TopologyHostFactory(database.ConnectionString, configureServices: services =>
            services.AddSingleton<IIntegrationEventPublisher>(publisher), runOutboxRelay: true);
        using var client = host.CreateClient();
        var relay = HostedRelay(host);

        // The loop goes on after the bug: the row is tried again and handed over.
        await publisher.WaitForHandedOverAsync(h => h.Count >= 1, Retry);

        Assert.Equal(1, hits);
        AssertSameEvent(original, Assert.Single(publisher.HandedOver));
        var error = Assert.Single(host.Logs.Errors);   // U3: once, at Error, with the injected exception
        Assert.Contains(Chain(error.Exception), e => ReferenceEquals(e, injected));
        Assert.False(relay.ExecuteTask?.IsCompleted ?? true, "The relay's loop ended after the exception.");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health", Token)).StatusCode);   // U4
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The module's relay, run by the host as a hosted service.</summary>
    private static OutboxRelay HostedRelay(TopologyHostFactory host) =>
        Assert.Single(host.Services.GetServices<IHostedService>().OfType<OutboxRelay>());
}
