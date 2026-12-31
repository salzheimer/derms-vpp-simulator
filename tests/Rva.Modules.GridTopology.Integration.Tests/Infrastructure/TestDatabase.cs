using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Storage.Internal;
using Rva.Modules.GridTopology.Persistence;

namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

/// <summary>One test's own database, with helpers to inspect it directly (outside the module).</summary>
public sealed class TestDatabase(string connectionString)
{
    public string ConnectionString { get; } = connectionString;

    /// <summary>The database's name, ex. for psql inside the container.</summary>
    public string Name { get; } = new NpgsqlConnectionStringBuilder(connectionString).Database
        ?? throw new ArgumentException("The connection string names no database.", nameof(connectionString));

    /// <summary>The same database, with extra connection string settings, ex. "Command Timeout=2".</summary>
    public string ConnectionStringWith(string settings) => ConnectionString + ";" + settings;

    public async Task<T> ScalarAsync<T>(string sql, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    /// <summary>A bare module context on this database, without the module's interceptors.</summary>
    internal GridTopologyDbContext CreateContext() =>
        new(((DbContextOptionsBuilder<GridTopologyDbContext>)GridTopologyDbContext.Configure(new DbContextOptionsBuilder<GridTopologyDbContext>(), ConnectionString)).Options);

    /// <summary>
    /// Closes the idle pooled connections to this database that the test opened directly (<see cref="OpenAsync"/>).
    /// Each test database has its own pool, and idle connections would otherwise stay open after the test, adding up to
    /// the server's connection limit over a run. The module's context does not use this pool: see <see cref="ModulePool"/>.
    /// </summary>
    public static void ReleaseConnections(string connectionString)
    {
        using var connection = new NpgsqlConnection(connectionString);
        NpgsqlConnection.ClearPool(connection);
    }

    /// <summary>
    /// The pool the module's context in <paramref name="services"/> takes its connections from. With a plugin
    /// (NetTopologySuite), EF Core's provider builds an <see cref="NpgsqlDataSource"/> per connection string and keeps it
    /// for the life of the process, shared by every host and module provider configured alike; neither disposing the
    /// provider nor <see cref="NpgsqlConnection.ClearPool"/> closes its connections. Read it while the provider is
    /// alive, and <see cref="NpgsqlDataSource.Clear"/> it once the provider is disposed (not Dispose: EF keeps handing
    /// it out). Opens no connection.
    /// </summary>
    internal static NpgsqlDataSource? ModulePool(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<GridTopologyDbContext>();
#pragma warning disable EF1001 // Internal EF Core API: the provider exposes the data source it built nowhere else.
        return context.GetService<INpgsqlRelationalConnection>().DataSource as NpgsqlDataSource;
#pragma warning restore EF1001
    }

    /// <summary>The database clock (<c>clock_timestamp()</c>), which stamps every version, in UTC.</summary>
    public async Task<DateTimeOffset> NowAsync(CancellationToken cancellationToken) =>
        new(DateTime.SpecifyKind(await ScalarAsync<DateTime>("SELECT clock_timestamp()", cancellationToken), DateTimeKind.Utc));

    /// <summary>Rows in a table, ex. a _history table, for "nothing was written" checks (U1).</summary>
    public Task<long> CountAsync(string table, CancellationToken cancellationToken) =>
        ScalarAsync<long>($"SELECT count(*) FROM {table}", cancellationToken);
}
