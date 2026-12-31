using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Rva.Modules.GridTopology.Persistence.Outbox;
using Serilog.Core;

namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

/// <summary>
/// The real host in memory, in the Production environment (so error responses are what a client would get; Development
/// would show the exception page), with every required setting supplied in memory and the Core connection string
/// pointing at the test's database. Adds the test-only endpoints of <see cref="TestEndpoints"/> and captures Serilog
/// events in <see cref="Logs"/>. Its start is gated (<see cref="StartGate"/>), so a startup failure always surfaces as
/// the failure itself. The module's outbox relay (p1-s01f) runs only when <c>runOutboxRelay</c> is set: a test of the
/// relay in the host opts in, and every other host leaves it out, so it neither holds connections nor updates outbox rows
/// a test reads (J20). Disposing closes the idle connections of the test database's pools.
/// </summary>
internal sealed class TopologyHostFactory(
    string coreConnectionString,
    IReadOnlyDictionary<string, string?>? settings = null,
    Action<IServiceCollection>? configureServices = null,
    bool runOutboxRelay = false) : WebApplicationFactory<Program>
{
    private readonly StartGate gate = new();
    private IHost? host;

    public SerilogCapture Logs { get; } = new();

    public override async ValueTask DisposeAsync()
    {
        // Read before the host's services are disposed; null if the host never started.
        var modulePool = host is null ? null : TestDatabase.ModulePool(host.Services);
        await base.DisposeAsync();
        TestDatabase.ReleaseConnections(coreConnectionString);
        modulePool?.Clear();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Rva:Deployment:UtilityCode"] = "test",
                ["Rva:Deployment:RedisKeyPrefix"] = "rva:test:",
                ["Rva:Deployment:MqttTopicRoot"] = "rva/test",
                ["ConnectionStrings:Core"] = coreConnectionString,
                ["ConnectionStrings:Telemetry"] = "Host=127.0.0.1;Port=1;Database=unused",
                ["ConnectionStrings:Redis"] = "127.0.0.1:1",
            });
            if (settings is not null)
                config.AddInMemoryCollection(settings);
        });
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILogEventSink>(Logs);
            services.AddSingleton<IStartupFilter, TestEndpoints>();
            if (!runOutboxRelay)
                RemoveOutboxRelay(services);
            configureServices?.Invoke(services);
            gate.AddTo(services);
        });
    }

    protected override IHost CreateHost(IHostBuilder builder) => host = gate.Start(builder);

    /// <summary>Removes the hosted service the module registers for the relay; the opt-in only skips this, never adds it.</summary>
    private static void RemoveOutboxRelay(IServiceCollection services)
    {
        for (var i = services.Count - 1; i >= 0; i--)
        {
            if (services[i].ServiceType == typeof(IHostedService) && services[i].ImplementationType == typeof(OutboxRelay))
                services.RemoveAt(i);
        }
    }
}
