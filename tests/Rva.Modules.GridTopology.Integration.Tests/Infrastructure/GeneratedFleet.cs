namespace Rva.Modules.GridTopology.Integration.Tests.Infrastructure;

/// <summary>
/// A generated substation for the snapshot tests that need size (p1-s01g: G-05, G-20, G-21): one substation
/// (<c>{prefix}-SUB</c>), its feeders, transformers on each feeder, and premises on each transformer, each premise with one
/// commissioned, active battery. Written with set-based SQL straight into the topology tables, like the pgTAP fixtures.
/// </summary>
internal sealed record GeneratedFleet(string Prefix, int Feeders, int TransformersPerFeeder, int PremisesPerTransformer)
{
    public string SubstationCode => Prefix + "-SUB";

    public int Transformers => Feeders * TransformersPerFeeder;

    public int Premises => Transformers * PremisesPerTransformer;

    /// <summary>Grid nodes in the substation's subtree: the substation, feeders, transformers, and premises.</summary>
    public int Nodes => 1 + Feeders + Transformers + Premises;

    /// <summary>Commissioned assets in the subtree: one per premise.</summary>
    public int Assets => Premises;

    public Task CreateAsync(TestDatabase database, CancellationToken cancellationToken) =>
        database.ExecuteAsync($"""
            INSERT INTO topology.substations (substation_code, rated_capacity_kva) VALUES ('{Prefix}-SUB', 500000);
            INSERT INTO topology.feeders (substation_id, feeder_code, nominal_voltage_kv, rated_capacity_kva)
            SELECT (SELECT substation_id FROM topology.substations WHERE substation_code = '{Prefix}-SUB'),
                   format('{Prefix}-F%s', f), 12.47, 6000
            FROM generate_series(1, {Feeders}) f;
            INSERT INTO topology.neighborhood_transformers (feeder_id, neighborhood_transformer_code, rated_capacity_kva, secondary_voltage_v)
            SELECT fd.feeder_id, format('%s-X%s', fd.feeder_code, x), 75, 240
            FROM topology.feeders fd CROSS JOIN generate_series(1, {TransformersPerFeeder}) x
            WHERE fd.substation_id = (SELECT substation_id FROM topology.substations WHERE substation_code = '{Prefix}-SUB');
            INSERT INTO topology.premises (neighborhood_transformer_id, premise_code, customer_segment_id, service_capacity_kva)
            SELECT t.neighborhood_transformer_id, format('%s-P%s', t.neighborhood_transformer_code, p),
                   (SELECT customer_segment_id FROM topology.customer_segments WHERE internal_code = 'residential'), 48
            FROM topology.neighborhood_transformers t
            JOIN topology.feeders fd ON fd.feeder_id = t.feeder_id
            CROSS JOIN generate_series(1, {PremisesPerTransformer}) p
            WHERE fd.substation_id = (SELECT substation_id FROM topology.substations WHERE substation_code = '{Prefix}-SUB');
            INSERT INTO topology.assets (asset_lifecycle_state_id, participation_state_id, in_service_date, asset_code, premise_id,
                                         interconnection_type_id, rated_p_min_kw, rated_p_max_kw, rated_kva)
            SELECT topology.asset_lifecycle_state_id('commissioned'), topology.participation_state_id('active'), DATE '2024-06-01',
                   pr.premise_code || '-B', pr.premise_id,
                   (SELECT interconnection_type_id FROM topology.interconnection_types WHERE internal_code = 'btm'), -5, 5, 5
            FROM topology.premises pr
            JOIN topology.neighborhood_transformers t ON t.neighborhood_transformer_id = pr.neighborhood_transformer_id
            JOIN topology.feeders fd ON fd.feeder_id = t.feeder_id
            WHERE fd.substation_id = (SELECT substation_id FROM topology.substations WHERE substation_code = '{Prefix}-SUB');
            """, cancellationToken);
}
