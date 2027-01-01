using Npgsql;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

namespace Rva.Modules.GridTopology.Integration.Tests.Parity;

/// <summary>
/// The pgTAP reference queries in infrastructure/postgres/tests/fixtures/_helpers.sql, run against a test database so
/// the C# results can be compared with the executable spec. The helpers are <c>pg_temp</c> functions and set
/// transaction-local settings, so they are created on one dedicated, unpooled connection inside a transaction that
/// is rolled back.
/// </summary>
internal static class ReferenceQueries
{
    /// <summary>One row of <c>pg_temp.asset_paths(at)</c>.</summary>
    public sealed record AssetPath(
        string AssetCode, long AssetId, string Lifecycle, string Participation,
        double RatedKva, double RatedPMaxKw, double? AssetExportLimitKw, string Interconnection,
        string? PremiseCode, double? PremiseExportLimitKw,
        string? TransformerCode, double? TransformerKva,
        string? FeederCode, double? FeederKva,
        string? SubstationCode, double? SubstationKva,
        string? MicrogridCode, double? MicrogridExportLimitKw,
        long? SubstationNode, long? FeederNode, long? MicrogridNode, long? TransformerNode, long? PremiseNode);

    public static async Task<IReadOnlyList<AssetPath>> AssetPathsAsync(TestDatabase database, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var helpers = await File.ReadAllTextAsync(
            Path.Combine(RepositoryPaths.Root, "infrastructure", "postgres", "tests", "fixtures", "_helpers.sql"), cancellationToken);

        await using var connection = new NpgsqlConnection(database.ConnectionString + ";Pooling=false");
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var setup = new NpgsqlCommand(helpers, connection, transaction))
            await setup.ExecuteNonQueryAsync(cancellationToken);

        await using var query = new NpgsqlCommand("""
            SELECT asset_code, asset_id, lifecycle, participation, rated_kva, rated_p_max_kw, asset_export_limit_kw, interconnection,
                   premise_code, premise_export_limit_kw, transformer_code, transformer_kva, feeder_code, feeder_kva,
                   substation_code, substation_kva, microgrid_code, microgrid_export_limit_kw,
                   substation_node, feeder_node, microgrid_node, transformer_node, premise_node
            FROM pg_temp.asset_paths($1)
            ORDER BY asset_code
            """, connection, transaction) { Parameters = { new() { Value = at.ToUniversalTime() } } };

        var rows = new List<AssetPath>();
        await using (var reader = await query.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                T? Nullable<T>(int i) where T : struct => reader.IsDBNull(i) ? null : reader.GetFieldValue<T>(i);
                string? Text(int i) => reader.IsDBNull(i) ? null : reader.GetString(i);
                rows.Add(new AssetPath(
                    reader.GetString(0), reader.GetInt64(1), reader.GetString(2), reader.GetString(3),
                    reader.GetDouble(4), reader.GetDouble(5), Nullable<double>(6), reader.GetString(7),
                    Text(8), Nullable<double>(9), Text(10), Nullable<double>(11), Text(12), Nullable<double>(13),
                    Text(14), Nullable<double>(15), Text(16), Nullable<double>(17),
                    Nullable<long>(18), Nullable<long>(19), Nullable<long>(20), Nullable<long>(21), Nullable<long>(22)));
            }
        }

        await transaction.RollbackAsync(cancellationToken);
        return rows;
    }

    /// <summary>
    /// <c>pg_temp.asset_grid_states(at)</c> joined with <c>pg_temp.dispatch_eligible(at)</c>: each asset's effective
    /// grid state and whether it is eligible, by asset code (GT-18).
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, (string GridState, bool Eligible)>> AssetGridStatesAsync(
        TestDatabase database, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var helpers = await File.ReadAllTextAsync(
            Path.Combine(RepositoryPaths.Root, "infrastructure", "postgres", "tests", "fixtures", "_helpers.sql"), cancellationToken);

        await using var connection = new NpgsqlConnection(database.ConnectionString + ";Pooling=false");
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var setup = new NpgsqlCommand(helpers, connection, transaction))
            await setup.ExecuteNonQueryAsync(cancellationToken);

        await using var query = new NpgsqlCommand("""
            SELECT g.asset_code, g.grid_state, EXISTS (SELECT 1 FROM pg_temp.dispatch_eligible($1) e WHERE e = g.asset_code)
            FROM pg_temp.asset_grid_states($1) g
            ORDER BY g.asset_code
            """, connection, transaction) { Parameters = { new() { Value = at.ToUniversalTime() } } };

        var rows = new Dictionary<string, (string, bool)>(StringComparer.Ordinal);
        await using (var reader = await query.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                rows.Add(reader.GetString(0), (reader.GetString(1), reader.GetBoolean(2)));
        }

        await transaction.RollbackAsync(cancellationToken);
        return rows;
    }

    /// <summary>
    /// <c>pg_temp.scope_assets(level, code, at)</c>: the codes of the commissioned assets in the subtree under one node,
    /// as a run with that scope loads them (SIM-01).
    /// </summary>
    public static async Task<IReadOnlySet<string>> ScopeAssetsAsync(
        TestDatabase database, string level, string code, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var helpers = await File.ReadAllTextAsync(
            Path.Combine(RepositoryPaths.Root, "infrastructure", "postgres", "tests", "fixtures", "_helpers.sql"), cancellationToken);

        await using var connection = new NpgsqlConnection(database.ConnectionString + ";Pooling=false");
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var setup = new NpgsqlCommand(helpers, connection, transaction))
            await setup.ExecuteNonQueryAsync(cancellationToken);

        await using var query = new NpgsqlCommand("SELECT pg_temp.scope_assets($1, $2, $3)", connection, transaction)
        {
            Parameters = { new() { Value = level }, new() { Value = code }, new() { Value = at.ToUniversalTime() } },
        };

        var codes = new HashSet<string>(StringComparer.Ordinal);
        await using (var reader = await query.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
                codes.Add(reader.GetString(0));
        }

        await transaction.RollbackAsync(cancellationToken);
        return codes;
    }

    /// <summary>One grid node in a subtree, with the grid node id of the node above it (null for a substation).</summary>
    public sealed record ScopeNode(string Level, string Code, long GridNodeId, long? ParentGridNodeId);

    /// <summary>
    /// The grid nodes in the subtree under a substation, feeder, transformer, or premise at a point in time, read through
    /// the <c>_as_of</c> functions as <c>pg_temp.asset_paths</c> reads assets: the root, and every feeder, transformer,
    /// premise (by transformer or primary service), and microgrid (by its PCC's feeder or substation) below it. Written
    /// for the topology snapshot (p1-s01g); the pgTAP suite has no node-level counterpart.
    /// </summary>
    public static async Task<IReadOnlyList<ScopeNode>> ScopeNodesAsync(
        TestDatabase database, string level, string code, DateTimeOffset at, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString + ";Pooling=false");
        await connection.OpenAsync(cancellationToken);
        await using var query = new NpgsqlCommand("""
            WITH s AS (SELECT * FROM topology.substations_as_of($1)),
                 f AS (SELECT * FROM topology.feeders_as_of($1)),
                 x AS (SELECT * FROM topology.neighborhood_transformers_as_of($1)),
                 p AS (SELECT * FROM topology.premises_as_of($1)),
                 m AS (SELECT * FROM topology.microgrids_as_of($1)),
                 nodes (lvl, code, id, parent, sub, fdr, xfmr, prem) AS (
                     SELECT 'substation', s.substation_code, s.grid_node_id, NULL::bigint, s.substation_code, NULL, NULL, NULL FROM s
                     UNION ALL
                     SELECT 'feeder', f.feeder_code, f.grid_node_id, s.grid_node_id, s.substation_code, f.feeder_code, NULL, NULL
                     FROM f JOIN s ON s.substation_id = f.substation_id
                     UNION ALL
                     SELECT 'neighborhood_transformer', x.neighborhood_transformer_code, x.grid_node_id, f.grid_node_id,
                            s.substation_code, f.feeder_code, x.neighborhood_transformer_code, NULL
                     FROM x JOIN f ON f.feeder_id = x.feeder_id JOIN s ON s.substation_id = f.substation_id
                     UNION ALL
                     SELECT 'premise', p.premise_code, p.grid_node_id, COALESCE(x.grid_node_id, f.grid_node_id),
                            s.substation_code, f.feeder_code, x.neighborhood_transformer_code, p.premise_code
                     FROM p LEFT JOIN x ON x.neighborhood_transformer_id = p.neighborhood_transformer_id
                     JOIN f ON f.feeder_id = COALESCE(p.feeder_id, x.feeder_id) JOIN s ON s.substation_id = f.substation_id
                     UNION ALL
                     SELECT 'microgrid', m.microgrid_code, m.grid_node_id, COALESCE(f.grid_node_id, s.grid_node_id),
                            s.substation_code, f.feeder_code, NULL, NULL
                     FROM m LEFT JOIN f ON f.feeder_id = m.feeder_id JOIN s ON s.substation_id = COALESCE(m.substation_id, f.substation_id))
            SELECT lvl, code, id, parent FROM nodes
            WHERE CASE $2 WHEN 'substation' THEN sub WHEN 'feeder' THEN fdr WHEN 'neighborhood_transformer' THEN xfmr
                          WHEN 'premise' THEN prem END = $3
            ORDER BY lvl, code
            """, connection)
        {
            Parameters = { new() { Value = at.ToUniversalTime() }, new() { Value = level }, new() { Value = code } },
        };

        var nodes = new List<ScopeNode>();
        await using var reader = await query.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            nodes.Add(new ScopeNode(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.IsDBNull(3) ? null : reader.GetInt64(3)));
        return nodes;
    }
}
