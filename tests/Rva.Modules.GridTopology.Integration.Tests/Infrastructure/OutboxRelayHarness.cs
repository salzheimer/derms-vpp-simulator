using System.Data.Common;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using Rva.Modules.GridTopology.Contracts.Events;
using Rva.Modules.GridTopology.Persistence;
using Rva.Modules.GridTopology.Persistence.Outbox;
using Rva.SharedKernel.Identifiers;
using Rva.SharedKernel.IntegrationEvents;
using Rva.SharedKernel.ReferenceCodes;
using Rva.SharedKernel.Units;

namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

/// <summary>
/// The outbox relay (plan p1-s01f) on its own, without the host: the module's services on a test database, a
/// <see cref="RecordingPublisher"/> as the host's publisher, a <see cref="FastForwardTime"/> as the clock, and the relay
/// created from them. A test drives it one pass at a time (<see cref="OutboxRelay.PublishPendingAsync"/>) or runs its
/// loop (<see cref="StartAsync"/>); disposing stops the loop and releases the database's connections.
/// </summary>
internal sealed class RelayHarness : IAsyncDisposable
{
    /// <summary>How long a test waits for the relay to do something before it fails.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly TestDatabase database;
    private bool started;

    private RelayHarness(TestDatabase database, ModuleServices services, RecordingPublisher publisher, FastForwardTime clock)
    {
        this.database = database;
        Services = services;
        Publisher = publisher;
        Clock = clock;
        // Created the way the host creates a hosted service: from the root provider, with whatever it depends on.
        Relay = ActivatorUtilities.CreateInstance<OutboxRelay>(services.Provider);
    }

    public ModuleServices Services { get; }
    public RecordingPublisher Publisher { get; }
    public FastForwardTime Clock { get; }
    public OutboxRelay Relay { get; }

    public LogCapture Logs => Services.Logs;

    /// <summary>The harness on <paramref name="database"/>; <paramref name="configure"/> may add test services, given the clock.</summary>
    public static async Task<RelayHarness> CreateAsync(TestDatabase database, Action<IServiceCollection, FastForwardTime>? configure = null)
    {
        var clock = new FastForwardTime(await database.NowAsync(TestContext.Current.CancellationToken));
        var publisher = new RecordingPublisher(clock);
        var services = ModuleServices.Create(database.ConnectionString, s =>
        {
            s.AddSingleton<TimeProvider>(clock);
            s.AddSingleton<IIntegrationEventPublisher>(publisher);
            configure?.Invoke(s, clock);
        });
        return new RelayHarness(database, services, publisher, clock);
    }

    /// <summary>Starts the relay's loop, as the host would.</summary>
    public async Task StartAsync()
    {
        started = true;
        await Relay.StartAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Stops the loop, giving it <paramref name="within"/> to finish, as the host's shutdown timeout does.</summary>
    public async Task StopAsync(TimeSpan within)
    {
        if (!started)
            return;
        started = false;
        using var timeout = new CancellationTokenSource(within);
        await Relay.StopAsync(timeout.Token);
    }

    /// <summary>
    /// Waits, a relay wait at a time, until <paramref name="condition"/> holds, ex. a row's <c>published_at</c> is set
    /// after the relay handed it over. Checks again each time one of the relay's waits ends.
    /// </summary>
    public async Task EventuallyAsync(Func<Task<bool>> condition, string failure)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail(failure);
            try
            {
                await WhileRunningAsync(Clock.NextFireAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));
            }
            catch (TimeoutException)
            {
                // No wait ended in that second (the relay is busy); check again.
            }
        }
    }

    /// <summary>
    /// Awaits <paramref name="wait"/> while the relay's loop runs. If the loop ends first, fails with the loop's own
    /// exception (or says it ended), rather than waiting out the timeout.
    /// </summary>
    public async Task WhileRunningAsync(Task wait)
    {
        if (Relay.ExecuteTask is { } loop && await Task.WhenAny(wait, loop) == loop && !wait.IsCompleted)
        {
            await loop;
            Assert.Fail("The relay's loop ended while the test was waiting on it.");
        }
        await wait;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            Relay.Dispose();
            await Services.DisposeAsync();
            TestDatabase.ReleaseConnections(database.ConnectionString);
        }
    }
}

/// <summary>
/// The host's <see cref="IIntegrationEventPublisher"/> for relay tests: records every call (the event id and the
/// clock's time) as an attempt, runs <see cref="BeforeHandOver"/> (which may throw, block, or inject a fault), and
/// records the event as handed over only if that returned. A test waits on <see cref="WaitForHandedOverAsync"/>.
/// </summary>
internal sealed class RecordingPublisher(TimeProvider clock) : IIntegrationEventPublisher
{
    private readonly Lock sync = new();
    private readonly List<(Guid EventId, DateTimeOffset At)> attempts = [];
    private readonly List<IIntegrationEvent> handedOver = [];
    private readonly List<(Func<IReadOnlyList<IIntegrationEvent>, bool> Done, TaskCompletionSource Seen)> waiters = [];

    /// <summary>Runs on each call before the event counts as handed over, with the call's number (from 1).</summary>
    public Func<IIntegrationEvent, int, CancellationToken, Task>? BeforeHandOver { get; set; }

    /// <summary>Every call, including those <see cref="BeforeHandOver"/> failed, in order.</summary>
    public IReadOnlyList<(Guid EventId, DateTimeOffset At)> Attempts
    {
        get
        {
            lock (sync)
                return attempts.ToList();
        }
    }

    /// <summary>The events accepted, in order.</summary>
    public IReadOnlyList<IIntegrationEvent> HandedOver
    {
        get
        {
            lock (sync)
                return handedOver.ToList();
        }
    }

    public async ValueTask PublishAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
    {
        int call;
        lock (sync)
        {
            attempts.Add((OutboxEvents.EventIdOf(integrationEvent), clock.GetUtcNow()));
            call = attempts.Count;
        }

        if (BeforeHandOver is { } before)
            await before(integrationEvent, call, cancellationToken);

        lock (sync)
        {
            handedOver.Add(integrationEvent);
            foreach (var waiter in waiters.Where(w => w.Done(handedOver)).ToList())
            {
                waiters.Remove(waiter);
                waiter.Seen.TrySetResult();
            }
        }
    }

    /// <summary>Waits until the events handed over so far satisfy <paramref name="done"/>.</summary>
    public Task WaitForHandedOverAsync(Func<IReadOnlyList<IIntegrationEvent>, bool> done, TimeSpan timeout)
    {
        lock (sync)
        {
            if (done(handedOver))
                return Task.CompletedTask;
            var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiters.Add((done, seen));
            return seen.Task.WaitAsync(timeout, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>A <see cref="BeforeHandOver"/> that never returns until the relay cancels the call (or the timeout ends).</summary>
    public static Task BlockUntilCancelledAsync(CancellationToken cancellationToken) =>
        new TaskCompletionSource().Task.WaitAsync(RelayHarness.Timeout, cancellationToken);
}

/// <summary>
/// An <see cref="IIntegrationEventHandler{TEvent}"/> a test registers in the host, as a consuming module would
/// (F-02, F-05). Records each event it receives, in order.
/// </summary>
internal sealed class RecordingHandler :
    IIntegrationEventHandler<AssetRegistered>, IIntegrationEventHandler<AssetUpdated>, IIntegrationEventHandler<AssetDecommissioned>
{
    private readonly Lock sync = new();
    private readonly List<IIntegrationEvent> received = [];
    private readonly List<(Func<IReadOnlyList<IIntegrationEvent>, bool> Done, TaskCompletionSource Seen)> waiters = [];

    public IReadOnlyList<IIntegrationEvent> Received
    {
        get
        {
            lock (sync)
                return received.ToList();
        }
    }

    /// <summary>Registers this handler for all three GridTopology events.</summary>
    public void AddTo(IServiceCollection services)
    {
        services.AddSingleton<IIntegrationEventHandler<AssetRegistered>>(this);
        services.AddSingleton<IIntegrationEventHandler<AssetUpdated>>(this);
        services.AddSingleton<IIntegrationEventHandler<AssetDecommissioned>>(this);
    }

    public Task HandleAsync(AssetRegistered integrationEvent, CancellationToken cancellationToken) => Record(integrationEvent);

    public Task HandleAsync(AssetUpdated integrationEvent, CancellationToken cancellationToken) => Record(integrationEvent);

    public Task HandleAsync(AssetDecommissioned integrationEvent, CancellationToken cancellationToken) => Record(integrationEvent);

    /// <summary>Waits until the events received so far satisfy <paramref name="done"/>.</summary>
    public Task WaitForAsync(Func<IReadOnlyList<IIntegrationEvent>, bool> done, TimeSpan timeout)
    {
        lock (sync)
        {
            if (done(received))
                return Task.CompletedTask;
            var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiters.Add((done, seen));
            return seen.Task.WaitAsync(timeout, TestContext.Current.CancellationToken);
        }
    }

    private Task Record(IIntegrationEvent integrationEvent)
    {
        lock (sync)
        {
            received.Add(integrationEvent);
            foreach (var waiter in waiters.Where(w => w.Done(received)).ToList())
            {
                waiters.Remove(waiter);
                waiter.Seen.TrySetResult();
            }
        }
        return Task.CompletedTask;
    }
}

/// <summary>Events for the relay tests, and how to compare them.</summary>
internal static class OutboxEvents
{
    public static AssetRegistered Registered(long assetId, string code) => new(Guid.CreateVersion7(), new AssetId(assetId), code,
        [new TechnologyTypeCode("bess"), new TechnologyTypeCode("solar_pv")], new InterconnectionTypeCode("btm"),
        new Kilowatts(-7.6), new Kilowatts(7.6), new KilovoltAmperes(7.6), null, "planned", "not_enrolled");

    public static AssetUpdated Updated(long assetId, string code, string lifecycle, string participation) => new(Guid.CreateVersion7(),
        new AssetId(assetId), code, [new TechnologyTypeCode("bess")], new InterconnectionTypeCode("btm"),
        new Kilowatts(-5), new Kilowatts(5), new KilovoltAmperes(5), new Kilowatts(3.5), lifecycle, participation);

    public static AssetDecommissioned Decommissioned(long assetId, string code) => new(Guid.CreateVersion7(), new AssetId(assetId), code,
        [new TechnologyTypeCode("bess")], new InterconnectionTypeCode("ftm"),
        new Kilowatts(-250), new Kilowatts(250), new KilovoltAmperes(275), null, "decommissioned", "opted_out");

    public static Guid EventIdOf(IIntegrationEvent integrationEvent) => integrationEvent switch
    {
        AssetRegistered e => e.EventId,
        AssetUpdated e => e.EventId,
        AssetDecommissioned e => e.EventId,
        _ => throw new InvalidOperationException($"Not a GridTopology event: {integrationEvent.GetType().Name}"),
    };

    public static string AssetCodeOf(IIntegrationEvent integrationEvent) => integrationEvent switch
    {
        AssetRegistered e => e.AssetCode,
        AssetUpdated e => e.AssetCode,
        AssetDecommissioned e => e.AssetCode,
        _ => throw new InvalidOperationException($"Not a GridTopology event: {integrationEvent.GetType().Name}"),
    };

    /// <summary>The same event type and every field equal; records compare their list by reference, so it is compared as a sequence.</summary>
    public static void AssertSameEvent(IIntegrationEvent expected, IIntegrationEvent actual)
    {
        switch (expected, actual)
        {
            case (AssetRegistered e, AssetRegistered a):
                Assert.Equal(e with { Technologies = [] }, a with { Technologies = [] });
                Assert.Equal(e.Technologies, a.Technologies);
                break;
            case (AssetUpdated e, AssetUpdated a):
                Assert.Equal(e with { Technologies = [] }, a with { Technologies = [] });
                Assert.Equal(e.Technologies, a.Technologies);
                break;
            case (AssetDecommissioned e, AssetDecommissioned a):
                Assert.Equal(e with { Technologies = [] }, a with { Technologies = [] });
                Assert.Equal(e.Technologies, a.Technologies);
                break;
            default:
                Assert.Fail($"Expected {expected.GetType().Name}, got {actual.GetType().Name}.");
                break;
        }
    }

    /// <summary>An exception and everything it wraps.</summary>
    public static IEnumerable<Exception> Chain(Exception? exception)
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

/// <summary>Arranges and reads <c>topology.outbox_messages</c> rows directly in SQL, outside the module.</summary>
internal static class OutboxRows
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A row for <paramref name="integrationEvent"/> as the module writes it (D19), with the given state. Returns its event id.</summary>
    public static Task<Guid> InsertAsync(TestDatabase database, IIntegrationEvent integrationEvent, DateTimeOffset occurredAt,
        int attemptCount = 0, DateTimeOffset? publishedAt = null)
    {
        var (eventId, eventType, payload) = EventSerializer.Describe(integrationEvent);
        return InsertRawAsync(database, eventId, eventType, payload, occurredAt, attemptCount, publishedAt);
    }

    /// <summary>A row with any type and payload, ex. from a newer version (F-10) or one that does not read (F-11).</summary>
    public static async Task<Guid> InsertRawAsync(TestDatabase database, Guid eventId, string eventType, string payload,
        DateTimeOffset occurredAt, int attemptCount = 0, DateTimeOffset? publishedAt = null)
    {
        await using var connection = await database.OpenAsync(Token);
        await using var command = new NpgsqlCommand("""
            INSERT INTO topology.outbox_messages (event_id, event_type, payload, occurred_at, published_at, attempt_count)
            VALUES (@eventId, @eventType, @payload, @occurredAt, @publishedAt, @attemptCount)
            """, connection);
        command.Parameters.AddWithValue("eventId", eventId);
        command.Parameters.AddWithValue("eventType", eventType);
        command.Parameters.AddWithValue("payload", NpgsqlDbType.Jsonb, payload);
        command.Parameters.AddWithValue("occurredAt", occurredAt.ToUniversalTime());
        command.Parameters.Add(new NpgsqlParameter("publishedAt", NpgsqlDbType.TimestampTz) { Value = (object?)publishedAt?.ToUniversalTime() ?? DBNull.Value });
        command.Parameters.AddWithValue("attemptCount", attemptCount);
        await command.ExecuteNonQueryAsync(Token);
        return eventId;
    }

    /// <summary>A row's delivery state, or null when the row no longer exists.</summary>
    public sealed record RowState(bool Published, int AttemptCount);

    public static async Task<RowState?> StateAsync(TestDatabase database, Guid eventId)
    {
        await using var connection = await database.OpenAsync(Token);
        await using var command = new NpgsqlCommand(
            "SELECT published_at IS NOT NULL, attempt_count FROM topology.outbox_messages WHERE event_id = @eventId", connection);
        command.Parameters.AddWithValue("eventId", eventId);
        await using var reader = await command.ExecuteReaderAsync(Token);
        return await reader.ReadAsync(Token) ? new RowState(reader.GetBoolean(0), reader.GetInt32(1)) : null;
    }

    /// <summary>The event ids of every row with <c>published_at</c> set.</summary>
    public static async Task<IReadOnlySet<Guid>> PublishedAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(Token);
        await using var command = new NpgsqlCommand("SELECT event_id FROM topology.outbox_messages WHERE published_at IS NOT NULL", connection);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var ids = new HashSet<Guid>();
        while (await reader.ReadAsync(Token))
            ids.Add(reader.GetGuid(0));
        return ids;
    }

    public static async Task<bool> AllPublishedAsync(TestDatabase database, IEnumerable<Guid> eventIds)
    {
        var published = await PublishedAsync(database);
        return eventIds.All(published.Contains);
    }
}

/// <summary>
/// FI-1 for the relay: while <see cref="Unreachable"/> is set, opening a connection through the module's context fails
/// as an unreachable server does, like <see cref="FaultInjection.DatabaseOutage"/>. Records the clock's time of each
/// refused attempt, so a test can see the relay back off.
/// </summary>
internal sealed class RecordingOutage(TimeProvider clock) : DbConnectionInterceptor
{
    /// <summary>Text in the injected exception's message.</summary>
    public const string Marker = "test outage 9b2e";

    private readonly Lock sync = new();
    private readonly List<DateTimeOffset> refused = [];
    private readonly List<(int Count, TaskCompletionSource Seen)> waiters = [];

    public volatile bool Unreachable = true;

    public IReadOnlyList<DateTimeOffset> Refused
    {
        get
        {
            lock (sync)
                return refused.ToList();
        }
    }

    /// <summary>Waits until at least <paramref name="count"/> connection attempts have been refused.</summary>
    public Task WaitForRefusedAsync(int count, TimeSpan timeout)
    {
        lock (sync)
        {
            if (refused.Count >= count)
                return Task.CompletedTask;
            var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            waiters.Add((count, seen));
            return seen.Task.WaitAsync(timeout, TestContext.Current.CancellationToken);
        }
    }

    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        ThrowIfUnreachable();
        return result;
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        ThrowIfUnreachable();
        return ValueTask.FromResult(result);
    }

    /// <summary>Adds this interceptor to every context the module creates.</summary>
    public void AddTo(IServiceCollection services) =>
        services.ConfigureDbContext<GridTopologyDbContext>((_, options) => options.AddInterceptors(this));

    private void ThrowIfUnreachable()
    {
        if (!Unreachable)
            return;
        lock (sync)
        {
            refused.Add(clock.GetUtcNow());
            foreach (var waiter in waiters.Where(w => refused.Count >= w.Count).ToList())
            {
                waiters.Remove(waiter);
                waiter.Seen.TrySetResult();
            }
        }
        throw new NpgsqlException($"Failed to connect ({Marker})", new SocketException((int)SocketError.ConnectionRefused));
    }
}
