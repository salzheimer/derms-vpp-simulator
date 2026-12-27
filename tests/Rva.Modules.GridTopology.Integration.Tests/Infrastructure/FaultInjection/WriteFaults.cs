using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Rva.Modules.GridTopology.Persistence.Outbox;
using Rva.SharedKernel.IntegrationEvents;

namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure.FaultInjection;

/// <summary>The exception the write-path fault injections raise, so a test can tell it from any other.</summary>
internal sealed class InjectedFaultException(string message) : Exception(message)
{
    /// <summary>Text in every injected fault's message; must never reach a response.</summary>
    public const string Marker = "INJECTED-FAULT-4c1d";
}

/// <summary>
/// FI-4: a decorator around the module's <see cref="IOutboxWriter"/> that throws while <see cref="Failing"/> is set,
/// and otherwise passes the event on. <see cref="Hits"/> counts the calls that threw, so a test can check the fault was
/// actually reached.
/// </summary>
internal sealed class FailingOutboxWriter(IOutboxWriter inner, OutboxFault fault) : IOutboxWriter
{
    public void Add(IIntegrationEvent integrationEvent)
    {
        if (fault.Failing)
        {
            Interlocked.Increment(ref fault.Hits);
            throw new InjectedFaultException($"Outbox write failed ({InjectedFaultException.Marker})");
        }
        inner.Add(integrationEvent);
    }
}

/// <summary>The switch shared by every <see cref="FailingOutboxWriter"/> of one host.</summary>
internal sealed class OutboxFault
{
    public volatile bool Failing = true;
    public int Hits;
}

/// <summary>
/// Acts just before a transaction that wrote <c>topology.assets</c> commits, once per <see cref="Arm"/>:
/// FI-2 (<see cref="CommitFaultMode.KillConnection"/>: <c>pg_terminate_backend</c> on the transaction's own backend
/// from a second connection, so the commit fails on a dead connection) or FI-7 (<see cref="CommitFaultMode.Cancel"/>:
/// runs the given action, ex. cancelling the caller's token). A transaction that never wrote an asset row (ex. a
/// current read) is left alone. Records the text of every command, like <see cref="CommandHook"/>.
/// </summary>
internal sealed class CommitFault(string connectionString) : IDbCommandInterceptor, IDbTransactionInterceptor
{
    private readonly ConditionalWeakTable<DbTransaction, object> assetWriters = [];
    private readonly Lock sync = new();
    private CommitFaultMode mode;
    private Action? onCancel;
    private int fired;

    public List<string> Commands { get; } = [];

    /// <summary>How many times the fault has fired.</summary>
    public int Fired => Volatile.Read(ref fired);

    /// <summary>Whether an asset INSERT or UPDATE ran in the transaction the fault fired on, before it fired.</summary>
    public bool AssetWriteBeforeFault { get; private set; }

    /// <summary>Fires once, on the next commit of a transaction that wrote an asset row.</summary>
    public void Arm(CommitFaultMode faultMode, Action? cancel = null)
    {
        lock (sync)
        {
            mode = faultMode;
            onCancel = cancel;
        }
    }

    public ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }

    public ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }

    public ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        Record(command);
        return ValueTask.FromResult(result);
    }

    public async ValueTask<InterceptionResult> TransactionCommittingAsync(
        DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
    {
        CommitFaultMode now;
        Action? cancel;
        lock (sync)
        {
            if (mode == CommitFaultMode.None || !assetWriters.TryGetValue(transaction, out _))
                return result;
            now = mode;
            cancel = onCancel;
            mode = CommitFaultMode.None;
            AssetWriteBeforeFault = true;
        }

        if (now == CommitFaultMode.KillConnection)
        {
            var pid = ((NpgsqlConnection)transaction.Connection!).ProcessID;
            await using var killer = new NpgsqlConnection(connectionString);
            await killer.OpenAsync(CancellationToken.None);
            // Waits up to 5 s for the backend to exit, so the commit below meets a dead connection.
            await using var kill = new NpgsqlCommand($"SELECT pg_terminate_backend({pid}, 5000)", killer);
            await kill.ExecuteScalarAsync(CancellationToken.None);
        }
        else
        {
            cancel?.Invoke();
        }

        Interlocked.Increment(ref fired);
        return result;
    }

    // Npgsql reuses one transaction object per connection, so a transaction's mark is cleared when it starts and ends;
    // otherwise a later transaction on the same connection that never wrote an asset could inherit it.
    DbTransaction IDbTransactionInterceptor.TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result) =>
        Forget(result);

    ValueTask<DbTransaction> IDbTransactionInterceptor.TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken) =>
        ValueTask.FromResult(Forget(result));

    void IDbTransactionInterceptor.TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData) => Forget(transaction);

    Task IDbTransactionInterceptor.TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken)
    {
        Forget(transaction);
        return Task.CompletedTask;
    }

    void IDbTransactionInterceptor.TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) => Forget(transaction);

    Task IDbTransactionInterceptor.TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken)
    {
        Forget(transaction);
        return Task.CompletedTask;
    }

    void IDbTransactionInterceptor.TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData) => Forget(transaction);

    Task IDbTransactionInterceptor.TransactionFailedAsync(DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken)
    {
        Forget(transaction);
        return Task.CompletedTask;
    }

    private DbTransaction Forget(DbTransaction transaction)
    {
        lock (sync)
            assetWriters.Remove(transaction);
        return transaction;
    }

    private void Record(DbCommand command)
    {
        lock (sync)
        {
            Commands.Add(command.CommandText);
            if (command.Transaction is { } transaction && AssetWrites.IsAssetWrite(command.CommandText))
                assetWriters.AddOrUpdate(transaction, true);
        }
    }
}

internal enum CommitFaultMode
{
    None,
    KillConnection,
    Cancel,
}

/// <summary>
/// Holds each command that matches <see cref="Matches"/> until <paramref name="parties"/> of them have arrived, or
/// <paramref name="timeout"/> has passed, then lets them all run. Makes two concurrent requests race at the same
/// statement (E-30, E-31) instead of running one after the other. <see cref="Arrived"/> counts the commands it held.
/// </summary>
internal sealed class CommandBarrier(Func<string, bool> matches, int parties, TimeSpan timeout) : DbCommandInterceptor
{
    private readonly TaskCompletionSource allArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int arrived;

    public Func<string, bool> Matches { get; } = matches;

    public int Arrived => Volatile.Read(ref arrived);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await WaitAsync(command, cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await WaitAsync(command, cancellationToken);
        return result;
    }

    private async Task WaitAsync(DbCommand command, CancellationToken cancellationToken)
    {
        if (!Matches(command.CommandText))
            return;
        if (Interlocked.Increment(ref arrived) >= parties)
            allArrived.TrySetResult();
        try
        {
            await allArrived.Task.WaitAsync(timeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            // The other party never reached this statement (ex. it was refused earlier); go on alone.
        }
    }
}
