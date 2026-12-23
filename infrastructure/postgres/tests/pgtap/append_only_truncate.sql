-- I-06 (P1_S01_GRID_TOPOLOGY_PLAN.md, p1-s01i; decision V5): TRUNCATE is rejected on every append-only table. A row
-- trigger does not fire on TRUNCATE, so each topology.*_history table, topology.grid_state_events,
-- simulation.simulation_run_events, and topology.grid_nodes has a BEFORE TRUNCATE statement trigger that raises the
-- same append-only error as an UPDATE or DELETE.
BEGIN;
\ir ../fixtures/_helpers.sql
\ir ../fixtures/fixture_d_community_microgrid.sql

-- Every history table in the topology schema, found from the catalog so a table versioned later is covered too.
CREATE TEMP TABLE i06_history ON COMMIT DROP AS
SELECT c.relname::text AS history_table
FROM pg_class c
WHERE c.relnamespace = 'topology'::regnamespace AND c.relkind IN ('r', 'p') AND c.relname LIKE '%\_history';

SELECT plan(4 + (SELECT count(*)::int FROM i06_history));

SELECT set_has(
    $$SELECT history_table FROM i06_history$$,
    $$VALUES ('technology_types_history'), ('protocol_mappings_history'), ('interconnection_types_history'),
             ('customer_segments_history'), ('grid_node_types_history'), ('asset_lifecycle_states_history'),
             ('participation_states_history'), ('grid_states_history'), ('hardware_profiles_history'),
             ('substations_history'), ('feeders_history'), ('neighborhood_transformers_history'), ('premises_history'),
             ('microgrids_history'), ('assets_history'), ('asset_components_history')$$,
    'I-06: the history tables under test include every versioned topology table');

-- A row in each event table, so a TRUNCATE that got through would visibly remove something.
DO $$ BEGIN PERFORM pg_temp.record_grid_state('feeder', 'FXD-FDR', 'connected_deenergized', clock_timestamp(), 'pgTAP I-06'); END $$;
CREATE TEMP TABLE i06_run ON COMMIT DROP AS SELECT pg_temp.new_run('substation', 'FXD-SUB') AS run;

SELECT throws_ok(format('TRUNCATE topology.%I', history_table),
    'P0001', format('topology.%s is append-only', history_table),
    format('I-06: TRUNCATE topology.%s raises topology.%s is append-only', history_table, history_table))
FROM i06_history ORDER BY history_table;

SELECT throws_ok($$TRUNCATE topology.grid_state_events$$,
    'P0001', 'topology.grid_state_events is append-only',
    'I-06: TRUNCATE topology.grid_state_events raises topology.grid_state_events is append-only');

SELECT throws_ok($$TRUNCATE simulation.simulation_run_events$$,
    'P0001', 'simulation.simulation_run_events is append-only',
    'I-06: TRUNCATE simulation.simulation_run_events raises simulation.simulation_run_events is append-only');

-- Plain TRUNCATE of grid_nodes is already refused by the foreign keys of the node tables (0A000), before any
-- BEFORE TRUNCATE trigger runs, so only CASCADE reaches the trigger. Last in the file: before the trigger exists it
-- empties the whole hierarchy.
SELECT throws_ok($$TRUNCATE topology.grid_nodes CASCADE$$,
    'P0001', 'topology.grid_nodes is append-only',
    'I-06: TRUNCATE topology.grid_nodes CASCADE raises topology.grid_nodes is append-only');

SELECT * FROM finish();
ROLLBACK;
