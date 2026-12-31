using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Rva.SharedKernel.IntegrationEvents;

namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

/// <summary>
/// The GridTopology module's services on their own, without the host: handler and contract level tests. Logs are
/// captured in <see cref="Logs"/>.
/// </summary>
internal sealed class ModuleServices : IAsyncDisposable
{
    private ModuleServices(ServiceProvider provider, LogCapture logs)
    {
        Provider = provider;
        Logs = logs;
    }

    public ServiceProvider Provider { get; }
    public LogCapture Logs { get; }

    public static ModuleServices Create(string connectionString, Action<IServiceCollection>? configure = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Core"] = connectionString,
                ["GridTopology:UtilityTimeZone"] = "America/Los_Angeles",
            })
            .Build();

        var logs = new LogCapture();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(logs).SetMinimumLevel(LogLevel.Debug));
        services.AddGridTopologyModule(configuration);
        configure?.Invoke(services);
        // The host supplies the publisher; without one, a module service that depends on it (the outbox relay, p1-s01f)
        // could not be built. A test that runs the relay registers its own in configure, which this leaves in place.
        services.TryAddSingleton<IIntegrationEventPublisher, NoPublisher>();
        return new ModuleServices(services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true, ValidateOnBuild = true }), logs);
    }

    public AsyncServiceScope CreateScope() => Provider.CreateAsyncScope();

    /// <summary>Disposes the services and closes the idle connections of the module's pool (<see cref="TestDatabase.ModulePool"/>).</summary>
    public async ValueTask DisposeAsync()
    {
        var pool = TestDatabase.ModulePool(Provider);
        await Provider.DisposeAsync();
        pool?.Clear();
    }
}

/// <summary>The publisher of module tests that do not run the relay: any call is a mistake in the test.</summary>
internal sealed class NoPublisher : IIntegrationEventPublisher
{
    public ValueTask PublishAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("This test registered no IIntegrationEventPublisher; register a RecordingPublisher to run the relay.");
}
