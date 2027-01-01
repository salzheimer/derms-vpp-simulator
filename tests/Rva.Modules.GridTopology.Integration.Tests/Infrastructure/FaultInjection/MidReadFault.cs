using System.Collections;
using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure.FaultInjection;

/// <summary>
/// FI-2 in the middle of a read (G-21): once <see cref="Arm"/> is called, the next database access of the module's
/// context breaks its connection. <c>pg_terminate_backend</c> ends the connection's backend from a second connection;
/// if the access is a new command, the command then meets the dead connection; if it is the next row of a reader that is
/// already open, the reader throws the <see cref="NpgsqlException"/> a broken connection raises, because rows the
/// server had already sent would otherwise still arrive from the socket's buffers. Fires once; <see cref="Fired"/> counts it.
/// </summary>
internal sealed class MidReadFault(string connectionString) : DbCommandInterceptor
{
    private int armed;
    private int fired;

    /// <summary>Text in the exception the reader throws, so a test can tell the injected failure from any other.</summary>
    public const string Marker = InjectedFaultException.Marker + " connection broken mid-read";

    public int Fired => Volatile.Read(ref fired);

    public void Arm() => Volatile.Write(ref armed, 1);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (TryFire())
            await TerminateAsync((NpgsqlConnection)command.Connection!);
        return result;
    }

    public override async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
    {
        if (TryFire())
            await TerminateAsync((NpgsqlConnection)command.Connection!);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (TryFire())
            await TerminateAsync((NpgsqlConnection)command.Connection!);
        return result;
    }

    public override ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default) =>
        ValueTask.FromResult<DbDataReader>(new FaultingReader(result, this, (NpgsqlConnection)command.Connection!));

    public override DbDataReader ReaderExecuted(DbCommand command, CommandExecutedEventData eventData, DbDataReader result) =>
        new FaultingReader(result, this, (NpgsqlConnection)command.Connection!);

    private bool TryFire() => Volatile.Read(ref armed) == 1 && Interlocked.CompareExchange(ref fired, 1, 0) == 0;

    private async Task TerminateAsync(NpgsqlConnection connection)
    {
        var pid = connection.ProcessID;
        await using var killer = new NpgsqlConnection(connectionString + ";Pooling=false");
        await killer.OpenAsync(CancellationToken.None);
        // Waits up to 5 s for the backend to exit.
        await using var kill = new NpgsqlCommand($"SELECT pg_terminate_backend({pid}, 5000)", killer);
        await kill.ExecuteScalarAsync(CancellationToken.None);
    }

    private async Task FailRowAsync(NpgsqlConnection connection)
    {
        await TerminateAsync(connection);
        throw new NpgsqlException(Marker, new IOException("The database connection was closed (test: backend terminated)."));
    }

    /// <summary>Passes every call to the provider's reader; fails a row read once the fault is armed.</summary>
    private sealed class FaultingReader(DbDataReader inner, MidReadFault fault, NpgsqlConnection connection) : DbDataReader
    {
        public override bool Read()
        {
            if (fault.TryFire())
                fault.FailRowAsync(connection).GetAwaiter().GetResult();
            return inner.Read();
        }

        public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
        {
            if (fault.TryFire())
                await fault.FailRowAsync(connection);
            return await inner.ReadAsync(cancellationToken);
        }

        public override object this[int ordinal] => inner[ordinal];
        public override object this[string name] => inner[name];
        public override int Depth => inner.Depth;
        public override int FieldCount => inner.FieldCount;
        public override bool HasRows => inner.HasRows;
        public override bool IsClosed => inner.IsClosed;
        public override int RecordsAffected => inner.RecordsAffected;
        public override int VisibleFieldCount => inner.VisibleFieldCount;
        public override bool GetBoolean(int ordinal) => inner.GetBoolean(ordinal);
        public override byte GetByte(int ordinal) => inner.GetByte(ordinal);
        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) => inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);
        public override char GetChar(int ordinal) => inner.GetChar(ordinal);
        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) => inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);
        public override string GetDataTypeName(int ordinal) => inner.GetDataTypeName(ordinal);
        public override DateTime GetDateTime(int ordinal) => inner.GetDateTime(ordinal);
        public override decimal GetDecimal(int ordinal) => inner.GetDecimal(ordinal);
        public override double GetDouble(int ordinal) => inner.GetDouble(ordinal);
        public override IEnumerator GetEnumerator() => ((IEnumerable)inner).GetEnumerator();
        public override Type GetFieldType(int ordinal) => inner.GetFieldType(ordinal);
        public override T GetFieldValue<T>(int ordinal) => inner.GetFieldValue<T>(ordinal);
        public override Task<T> GetFieldValueAsync<T>(int ordinal, CancellationToken cancellationToken) => inner.GetFieldValueAsync<T>(ordinal, cancellationToken);
        public override float GetFloat(int ordinal) => inner.GetFloat(ordinal);
        public override Guid GetGuid(int ordinal) => inner.GetGuid(ordinal);
        public override short GetInt16(int ordinal) => inner.GetInt16(ordinal);
        public override int GetInt32(int ordinal) => inner.GetInt32(ordinal);
        public override long GetInt64(int ordinal) => inner.GetInt64(ordinal);
        public override string GetName(int ordinal) => inner.GetName(ordinal);
        public override int GetOrdinal(string name) => inner.GetOrdinal(name);
        public override Type GetProviderSpecificFieldType(int ordinal) => inner.GetProviderSpecificFieldType(ordinal);
        public override object GetProviderSpecificValue(int ordinal) => inner.GetProviderSpecificValue(ordinal);
        public override int GetProviderSpecificValues(object[] values) => inner.GetProviderSpecificValues(values);
        public override System.Data.DataTable? GetSchemaTable() => inner.GetSchemaTable();
        public override Stream GetStream(int ordinal) => inner.GetStream(ordinal);
        public override string GetString(int ordinal) => inner.GetString(ordinal);
        public override TextReader GetTextReader(int ordinal) => inner.GetTextReader(ordinal);
        public override object GetValue(int ordinal) => inner.GetValue(ordinal);
        public override int GetValues(object[] values) => inner.GetValues(values);
        public override bool IsDBNull(int ordinal) => inner.IsDBNull(ordinal);
        public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken) => inner.IsDBNullAsync(ordinal, cancellationToken);
        public override bool NextResult() => inner.NextResult();
        public override Task<bool> NextResultAsync(CancellationToken cancellationToken) => inner.NextResultAsync(cancellationToken);
        public override void Close() => inner.Close();
        public override Task CloseAsync() => inner.CloseAsync();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                inner.Dispose();
            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
