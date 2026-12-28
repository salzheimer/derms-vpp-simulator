using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Npgsql;

namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

/// <summary>
/// Helpers for the asset write tests (plan p1-s01e): request bodies, arranging assets directly in SQL (so a test's
/// failure happens at the request under test, never while setting up), the "nothing written" row counts, the outbox
/// and history rows, and the outbox invariant sweep (E-36).
/// </summary>
internal static class AssetWrites
{
    public const string Assets = "/api/topology/assets";

    public static string Lifecycle(string code) => $"{Assets}/{code}/lifecycle";

    public static string Participation(string code) => $"{Assets}/{code}/participation";

    public static string Location(string code) => $"{Assets}/{code}";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // ------------------------------------------------------------------ request bodies

    /// <summary>
    /// A fixture-A-shaped registration (E-01): BTM at fixture A's premise, behind the hybrid inverter, with fixture A's
    /// battery (2 x 5 kW / 10 kWh) and PV (25 x 0.4 kW) as components. Members can be replaced or removed per test.
    /// </summary>
    public static Dictionary<string, object?> FixtureAShaped(string code) => new()
    {
        ["code"] = code,
        ["premiseCode"] = FixtureCodes.FixtureAPremise,
        ["neighborhoodTransformerCode"] = null,
        ["feederCode"] = null,
        ["substationCode"] = null,
        ["microgridCode"] = null,
        ["interconnectionType"] = "btm",
        ["controlProfileCode"] = "fxa_hybrid_inverter_7_6",
        ["ratedPMinKw"] = -7.6,
        ["ratedPMaxKw"] = 7.6,
        ["ratedKva"] = 7.6,
        ["exportLimitKw"] = null,
        ["components"] = new List<object?>
        {
            Component("bess", "fxa_battery_5kw_10kwh", 2, 10, 20),
            Component("solar_pv", "fxa_pv_module_400w", 25, 10, null),
        },
        ["reason"] = "commissioning paperwork received",
    };

    /// <summary>A plain 5 kW / 10 kWh battery with no control profile at <paramref name="premiseCode"/>.</summary>
    public static Dictionary<string, object?> Battery(string code, string premiseCode = FixtureCodes.FixtureAPremise) => new()
    {
        ["code"] = code,
        ["premiseCode"] = premiseCode,
        ["interconnectionType"] = "btm",
        ["ratedPMinKw"] = -5.0,
        ["ratedPMaxKw"] = 5.0,
        ["ratedKva"] = 5.0,
        ["components"] = new List<object?> { Component("bess", null, 1, 5, 10) },
        ["reason"] = "customer enrolment form",
    };

    /// <summary>A front-of-meter battery at a node other than a premise, ex. <c>("feederCode", "FXD-FDR-2")</c>.</summary>
    public static Dictionary<string, object?> FrontOfMeterBattery(string code, string connectionMember, string connectionCode, double kw = 250)
    {
        var body = Battery(code);
        body.Remove("premiseCode");
        body[connectionMember] = connectionCode;
        body["interconnectionType"] = "ftm";
        body["ratedPMinKw"] = -kw;
        body["ratedPMaxKw"] = kw;
        body["ratedKva"] = kw;
        body["components"] = new List<object?> { Component("bess", null, 1, kw, kw * 2) };
        return body;
    }

    public static Dictionary<string, object?> Component(string? technologyType, string? hardwareProfileCode, int? unitCount, double? ratedKw, double? ratedKwh) => new()
    {
        ["technologyType"] = technologyType,
        ["hardwareProfileCode"] = hardwareProfileCode,
        ["unitCount"] = unitCount,
        ["ratedKw"] = ratedKw,
        ["ratedKwh"] = ratedKwh,
    };

    public static object LifecycleBody(string? state, string? inServiceDate = null, string? decommissionedDate = null, string? reason = "field crew report") =>
        new { state, inServiceDate, decommissionedDate, reason };

    public static object ParticipationBody(string? state, string? reason = "program operations") => new { state, reason };

    public static Task<HttpResponseMessage> PostAsync(HttpClient client, string route, object body) =>
        client.PostAsJsonAsync(route, body, Token);

    /// <summary>Posts <paramref name="json"/> exactly as given, ex. malformed JSON.</summary>
    public static Task<HttpResponseMessage> PostRawAsync(HttpClient client, string route, string json) =>
        client.PostAsync(route, new StringContent(json, Encoding.UTF8, "application/json"), Token);

    // ------------------------------------------------------------------ arranging assets in SQL

    /// <summary>
    /// Inserts an asset with one battery component at fixture A's premise directly in SQL, in the given lifecycle and
    /// participation state, without an outbox row. Take any "nothing written" counts or sweep baseline after this.
    /// </summary>
    public static Task InsertAssetAsync(TestDatabase database, string code, string lifecycle, string participation,
        string? inServiceDate = null, string? decommissionedDate = null) =>
        database.ExecuteAsync($"""
            INSERT INTO topology.assets (asset_code, premise_id, interconnection_type_id, asset_lifecycle_state_id, participation_state_id,
                                         in_service_date, decommissioned_date, rated_p_min_kw, rated_p_max_kw, rated_kva)
            SELECT '{code}', premise_id,
                   (SELECT interconnection_type_id FROM topology.interconnection_types WHERE internal_code = 'btm'),
                   topology.asset_lifecycle_state_id('{lifecycle}'), topology.participation_state_id('{participation}'),
                   {SqlDate(inServiceDate)}, {SqlDate(decommissionedDate)}, -5, 5, 5
            FROM topology.premises WHERE premise_code = '{FixtureCodes.FixtureAPremise}';
            INSERT INTO topology.asset_components (asset_id, technology_type_id, unit_count, rated_kw, rated_kwh)
            SELECT asset_id, (SELECT technology_type_id FROM topology.technology_types WHERE internal_code = 'bess'), 1, 5, 10
            FROM topology.assets WHERE asset_code = '{code}';
            """, Token);

    private static string SqlDate(string? date) => date is null ? "NULL" : $"DATE '{date}'";

    /// <summary>A microgrid at a substation (fixtures A-D have only a feeder microgrid), for E-03b and E-14b.</summary>
    public static Task InsertSubstationMicrogridAsync(TestDatabase database, string code, string substationCode) =>
        database.ExecuteAsync($"""
            INSERT INTO topology.microgrids (microgrid_code, substation_id, can_island)
            SELECT '{code}', substation_id, TRUE FROM topology.substations WHERE substation_code = '{substationCode}'
            """, Token);

    // ------------------------------------------------------------------ reading what was written

    /// <summary>Row counts of every table an asset write touches, for "nothing was written" checks (U1).</summary>
    public sealed record WrittenRows(long Assets, long Components, long AssetsHistory, long ComponentsHistory, long Outbox, long GridStateEvents);

    public static async Task<WrittenRows> CountRowsAsync(TestDatabase database) => new(
        await database.CountAsync("topology.assets", Token),
        await database.CountAsync("topology.asset_components", Token),
        await database.CountAsync("topology.assets_history", Token),
        await database.CountAsync("topology.asset_components_history", Token),
        await database.CountAsync("topology.outbox_messages", Token),
        await database.CountAsync("topology.grid_state_events", Token));

    /// <summary>An outbox row: its event id and type, its payload, and the id of the transaction that wrote it.</summary>
    public sealed record OutboxRow(long Id, Guid EventId, string EventType, JsonElement Payload, string WrittenBy);

    public static async Task<IReadOnlyList<OutboxRow>> OutboxRowsAsync(TestDatabase database, long? assetId = null)
    {
        var filter = assetId is { } id ? $"WHERE (payload->>'assetId')::bigint = {id}" : "";
        var rows = await QueryAsync(database,
            $"SELECT outbox_message_id, event_id, event_type, payload::text, xmin::text FROM topology.outbox_messages {filter} ORDER BY outbox_message_id",
            r => new OutboxRow(r.GetInt64(0), r.GetGuid(1), r.GetString(2), JsonDocument.Parse(r.GetString(3)).RootElement.Clone(), r.GetString(4)));
        return rows;
    }

    public static Task<long> AssetIdAsync(TestDatabase database, string code) =>
        database.ScalarAsync<long>($"SELECT asset_id FROM topology.assets WHERE asset_code = '{code}'", Token);

    public static Task<long> AssetCountAsync(TestDatabase database, string code) =>
        database.ScalarAsync<long>($"SELECT count(*) FROM topology.assets WHERE asset_code = '{code}'", Token);

    /// <summary>The id of the transaction that wrote the asset's current version.</summary>
    public static Task<string> AssetWrittenByAsync(TestDatabase database, string code) =>
        database.ScalarAsync<string>($"SELECT xmin::text FROM topology.assets WHERE asset_code = '{code}'", Token);

    /// <summary>The asset's lifecycle, participation, and field dates (yyyy-MM-dd, or null).</summary>
    public sealed record AssetState(string Lifecycle, string Participation, string? InServiceDate, string? DecommissionedDate);

    public static async Task<AssetState> StateAsync(TestDatabase database, string code) =>
        Assert.Single(await QueryAsync(database, $"""
            SELECT l.internal_code, p.internal_code, to_char(a.in_service_date, 'YYYY-MM-DD'), to_char(a.decommissioned_date, 'YYYY-MM-DD')
            FROM topology.assets a
            JOIN topology.asset_lifecycle_states l USING (asset_lifecycle_state_id)
            JOIN topology.participation_states p USING (participation_state_id)
            WHERE a.asset_code = '{code}'
            """, r => new AssetState(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3))));

    public static Task<long> HistoryCountAsync(TestDatabase database, string code) =>
        database.ScalarAsync<long>(
            $"SELECT count(*) FROM topology.assets_history WHERE asset_id = (SELECT asset_id FROM topology.assets WHERE asset_code = '{code}')", Token);

    /// <summary>The change context of the asset's most recently archived version: the change that replaced it.</summary>
    public sealed record HistoryEntry(string Operation, Guid? ChangedBy, string? ActorType, string? ChangeReason);

    public static async Task<HistoryEntry> LatestHistoryAsync(TestDatabase database, string code) =>
        Assert.Single(await QueryAsync(database, $"""
            SELECT operation, changed_by, actor_type, change_reason FROM topology.assets_history
            WHERE asset_id = (SELECT asset_id FROM topology.assets WHERE asset_code = '{code}')
            ORDER BY upper(sys_period) DESC LIMIT 1
            """, r => new HistoryEntry(r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3))));

    /// <summary>A command that inserts or updates <c>topology.assets</c> (not its components or history).</summary>
    public static bool IsAssetWrite(string sql) => IsAssetInsert(sql) || IsAssetUpdate(sql);

    public static bool IsAssetInsert(string sql) => Unquoted(sql).Contains("INSERT INTO topology.assets (", StringComparison.Ordinal);

    public static bool IsAssetUpdate(string sql) => Unquoted(sql).Contains("UPDATE topology.assets SET", StringComparison.Ordinal);

    private static string Unquoted(string sql) => sql.Replace("\"", "", StringComparison.Ordinal);

    // ------------------------------------------------------------------ E-36: the outbox invariant

    /// <summary>
    /// E-36 / U1: every asset version written after <paramref name="since"/> (in <c>assets</c> or
    /// <c>assets_history</c>) has exactly one outbox event, in the same order, with the matching type
    /// (<c>AssetRegistered.v1</c> for the first version, <c>AssetDecommissioned.v1</c> for a decommissioned one,
    /// <c>AssetUpdated.v1</c> otherwise) and the version's lifecycle and participation state; and no event names an
    /// asset version that was not committed. Versions arranged in SQL before <paramref name="since"/> have no event
    /// and are not checked. Returns the number of versions checked.
    /// </summary>
    public static async Task<int> AssertEveryVersionHasItsEventAsync(TestDatabase database, DateTimeOffset since)
    {
        var versions = await QueryAsync(database, """
            SELECT v.asset_id,
                   CASE WHEN lower(v.sys_period) = v.created_at THEN 'AssetRegistered.v1'
                        WHEN l.internal_code = 'decommissioned' THEN 'AssetDecommissioned.v1'
                        ELSE 'AssetUpdated.v1' END
                   || ' ' || l.internal_code || '/' || p.internal_code
            FROM (SELECT asset_id, created_at, sys_period, asset_lifecycle_state_id, participation_state_id FROM topology.assets
                  UNION ALL
                  SELECT asset_id, created_at, sys_period, asset_lifecycle_state_id, participation_state_id FROM topology.assets_history) v
            JOIN topology.asset_lifecycle_states l USING (asset_lifecycle_state_id)
            JOIN topology.participation_states p USING (participation_state_id)
            WHERE lower(v.sys_period) > @since
            ORDER BY v.asset_id, lower(v.sys_period)
            """, r => (AssetId: r.GetInt64(0), Version: r.GetString(1)), since);
        var events = await QueryAsync(database, """
            SELECT (payload->>'assetId')::bigint, event_type || ' ' || (payload->>'lifecycleState') || '/' || (payload->>'participationState')
            FROM topology.outbox_messages
            WHERE occurred_at > @since
            ORDER BY (payload->>'assetId')::bigint, outbox_message_id
            """, r => (AssetId: r.IsDBNull(0) ? -1 : r.GetInt64(0), Version: r.IsDBNull(1) ? "(no event type or states)" : r.GetString(1)), since);

        var expected = versions.GroupBy(v => v.AssetId).ToDictionary(g => g.Key, g => g.Select(v => v.Version).ToList());
        var actual = events.GroupBy(e => e.AssetId).ToDictionary(g => g.Key, g => g.Select(e => e.Version).ToList());
        foreach (var assetId in expected.Keys.Union(actual.Keys).Order())
        {
            var want = expected.GetValueOrDefault(assetId, []);
            var got = actual.GetValueOrDefault(assetId, []);
            Assert.True(want.SequenceEqual(got),
                $"Asset {assetId}: committed versions [{string.Join(", ", want)}] but outbox events [{string.Join(", ", got)}].");
        }
        return versions.Count;
    }

    private static async Task<List<T>> QueryAsync<T>(TestDatabase database, string sql, Func<NpgsqlDataReader, T> read, DateTimeOffset? since = null)
    {
        await using var connection = await database.OpenAsync(Token);
        await using var command = new NpgsqlCommand(sql, connection);
        if (since is { } at)
            command.Parameters.AddWithValue("since", at.ToUniversalTime());
        await using var reader = await command.ExecuteReaderAsync(Token);
        var rows = new List<T>();
        while (await reader.ReadAsync(Token))
            rows.Add(read(reader));
        return rows;
    }
}
