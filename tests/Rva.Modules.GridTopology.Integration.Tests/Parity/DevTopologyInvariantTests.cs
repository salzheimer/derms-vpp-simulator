using System.Net;
using Npgsql;
using Rva.Modules.GridTopology.Integration.Tests.Infrastructure;
using static Rva.Modules.GridTopology.Integration.Tests.Infrastructure.AssetWrites;

namespace Rva.Modules.GridTopology.Integration.Tests.Parity;

/// <summary>
/// E-09: every asset in the development seed (loaded by seed.sh into the test's own database, as in
/// <see cref="DevTopologyTests"/>) passes the domain's rules: FTM above the meter, microgrid membership, components
/// and their profiles. Each seeded asset is registered again through <c>POST /api/topology/assets</c> under a new code
/// with exactly its seeded connection, microgrid, interconnection type, control profile, ratings, and components; the
/// domain must accept every one.
/// </summary>
public class DevTopologyInvariantTests(PostgresContainerFixture postgres)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // The registration body of each seeded asset, built from its rows, under code E09-<asset_id>.
    private const string SeededBodies = """
        SELECT a.asset_code, json_build_object(
            'code', 'E09-' || a.asset_id,
            'premiseCode', p.premise_code,
            'neighborhoodTransformerCode', x.neighborhood_transformer_code,
            'feederCode', f.feeder_code,
            'substationCode', s.substation_code,
            'microgridCode', m.microgrid_code,
            'interconnectionType', i.internal_code,
            'controlProfileCode', h.hardware_profile_code,
            'ratedPMinKw', a.rated_p_min_kw,
            'ratedPMaxKw', a.rated_p_max_kw,
            'ratedKva', a.rated_kva,
            'exportLimitKw', a.export_limit_kw,
            'components', (SELECT json_agg(json_build_object(
                                'technologyType', t.internal_code,
                                'hardwareProfileCode', ch.hardware_profile_code,
                                'unitCount', c.unit_count,
                                'ratedKw', c.rated_kw,
                                'ratedKwh', c.rated_kwh) ORDER BY c.asset_component_id)
                           FROM topology.asset_components c
                           JOIN topology.technology_types t USING (technology_type_id)
                           LEFT JOIN topology.hardware_profiles ch ON ch.hardware_profile_id = c.hardware_profile_id
                           WHERE c.asset_id = a.asset_id),
            'reason', 'E-09: dev seed asset checked against the domain rules')::text
        FROM topology.assets a
        JOIN topology.interconnection_types i USING (interconnection_type_id)
        LEFT JOIN topology.premises p ON p.premise_id = a.premise_id
        LEFT JOIN topology.neighborhood_transformers x ON x.neighborhood_transformer_id = a.neighborhood_transformer_id
        LEFT JOIN topology.feeders f ON f.feeder_id = a.feeder_id
        LEFT JOIN topology.substations s ON s.substation_id = a.substation_id
        LEFT JOIN topology.microgrids m ON m.microgrid_id = a.microgrid_id
        LEFT JOIN topology.hardware_profiles h ON h.hardware_profile_id = a.control_hardware_profile_id
        ORDER BY a.asset_id
        """;

    [Fact]
    public async Task E09_every_dev_seed_asset_passes_the_domain_invariants()
    {
        var database = await postgres.CreateDatabaseAsync(TestDatabaseTemplate.Empty, Token);
        var seed = await postgres.RunSeedAsync(database, Token);
        Assert.True(seed.ExitCode == 0, seed.Stdout + seed.Stderr);
        var bodies = await SeededBodiesAsync(database);
        Assert.True(bodies.Count >= 500, $"The dev seed has {bodies.Count} assets; at least 500 expected (B-01).");
        await using var host = new TopologyHostFactory(database.ConnectionString);
        using var client = host.CreateClient();

        var refused = new List<string>();
        foreach (var (code, body) in bodies)
        {
            var response = await PostRawAsync(client, Assets, body);
            if (response.StatusCode != HttpStatusCode.Created)
                refused.Add($"{code}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Token)}");
        }

        Assert.True(refused.Count == 0, $"{refused.Count} of {bodies.Count} dev seed assets fail the domain rules:\n{string.Join("\n", refused.Take(20))}");
    }

    private static async Task<List<(string Code, string Body)>> SeededBodiesAsync(TestDatabase database)
    {
        await using var connection = await database.OpenAsync(Token);
        await using var command = new NpgsqlCommand(SeededBodies, connection);
        await using var reader = await command.ExecuteReaderAsync(Token);
        var bodies = new List<(string, string)>();
        while (await reader.ReadAsync(Token))
            bodies.Add((reader.GetString(0), reader.GetString(1)));
        return bodies;
    }
}
