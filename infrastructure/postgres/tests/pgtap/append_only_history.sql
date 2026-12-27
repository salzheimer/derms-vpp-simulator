-- I-01..I-04 (P1_S01_GRID_TOPOLOGY_PLAN.md, p1-s01i): the topology history tables are append-only. Every
-- topology.<t>_history table carries trg_<t>_history_append_only (BEFORE UPDATE OR DELETE, topology.reject_change()),
-- created by topology.enable_versioning, and topology.check_versioning fails when one is missing. I-05 is in
-- append_only_versioned_later.sql and I-06 (TRUNCATE) in append_only_truncate.sql.
BEGIN;
\ir ../fixtures/_helpers.sql
\ir ../fixtures/fixture_a_hybrid_home.sql
\ir ../fixtures/fixture_b_nonexport_warehouse.sql
\ir ../fixtures/fixture_c_large_residential.sql
\ir ../fixtures/fixture_d_community_microgrid.sql

-- Every history table in the topology schema, found from the catalog so a table versioned later is covered too.
CREATE TEMP TABLE ao_history ON COMMIT DROP AS
SELECT c.relname::text AS history_table, left(c.relname::text, -length('_history')) AS main_table
FROM pg_class c
WHERE c.relnamespace = 'topology'::regnamespace AND c.relkind IN ('r', 'p') AND c.relname LIKE '%\_history';

SELECT plan(6 + 5 * (SELECT count(*)::int FROM ao_history));

SELECT set_has(
    $$SELECT history_table FROM ao_history$$,
    $$VALUES ('technology_types_history'), ('protocol_mappings_history'), ('interconnection_types_history'),
             ('customer_segments_history'), ('grid_node_types_history'), ('asset_lifecycle_states_history'),
             ('participation_states_history'), ('grid_states_history'), ('hardware_profiles_history'),
             ('substations_history'), ('feeders_history'), ('neighborhood_transformers_history'), ('premises_history'),
             ('microgrids_history'), ('assets_history'), ('asset_components_history')$$,
    'I-01: the history tables under test include every versioned topology table');

-- ---------------------------------------------------------------- I-03: versioning still archives
CREATE TEMP TABLE ao_asset ON COMMIT DROP AS SELECT pg_temp.asset_id('FXA-ASSET') AS asset_id;

DO $$ BEGIN PERFORM set_config('rva.change_reason', 'pgTAP I-03 update', true); END $$;
UPDATE topology.assets SET export_limit_kw = 5 WHERE asset_code = 'FXA-ASSET';
SELECT results_eq(
    $$SELECT operation::text, change_reason::text FROM topology.assets_history WHERE asset_id = (SELECT asset_id FROM ao_asset)$$,
    $$VALUES ('UPDATE', 'pgTAP I-03 update')$$,
    'I-03: an UPDATE on a versioned main table adds one history row');

DO $$ BEGIN PERFORM set_config('rva.change_reason', 'pgTAP I-03 delete', true); END $$;
DELETE FROM topology.assets WHERE asset_code = 'FXA-ASSET';
SELECT results_eq(
    $$SELECT operation::text, change_reason::text FROM topology.assets_history
      WHERE asset_id = (SELECT asset_id FROM ao_asset) ORDER BY upper(sys_period)$$,
    $$VALUES ('UPDATE', 'pgTAP I-03 update'), ('DELETE', 'pgTAP I-03 delete')$$,
    'I-03: a DELETE on a versioned main table adds one more history row');

DO $$ BEGIN PERFORM set_config('rva.change_reason', 'pgTAP fixture', true); END $$;

-- ---------------------------------------------------------------- I-01, I-02: UPDATE and DELETE are rejected
-- One marked row in each history table, archived from a row of its main table, so the row triggers have a row to
-- fire on. protocol_mappings has no fixture rows (only seed/catalog.sql fills it), so it gets one here.
INSERT INTO topology.protocol_mappings (technology_type_id, protocol_standard, resource_category, asset_type_code)
VALUES (pg_temp.technology('bess'), 'OpenADR_3.0', 'Storage', 'Battery');

CREATE FUNCTION pg_temp.seed_history_row(main text) RETURNS void
LANGUAGE plpgsql AS $$
DECLARE
    cols    text;
    n       bigint;
BEGIN
    SELECT string_agg(format('%I', attname), ', ' ORDER BY attnum) INTO cols
    FROM pg_attribute
    WHERE attrelid = format('topology.%I', main)::regclass AND attnum > 0 AND NOT attisdropped;

    EXECUTE format('INSERT INTO topology.%I (%s, operation, change_reason) SELECT %s, %L, %L FROM (SELECT * FROM topology.%I LIMIT 1) m',
                   main || '_history', cols, cols, 'UPDATE', 'pgTAP I-01 seed', main);
    GET DIAGNOSTICS n = ROW_COUNT;
    IF n <> 1 THEN
        RAISE EXCEPTION 'setup: topology.% has no row to archive into its history table', main;
    END IF;
END $$;

-- The marked row of a history table, as text, so a test can tell whether it changed or went away.
CREATE FUNCTION pg_temp.seeded_row(history text) RETURNS text
LANGUAGE plpgsql AS $$
DECLARE
    result  text;
BEGIN
    EXECUTE format('SELECT string_agg(md5(h::text), '','') FROM topology.%I h WHERE change_reason = %L',
                   history, 'pgTAP I-01 seed') INTO result;
    RETURN result;
END $$;

DO $$
DECLARE
    t   text;
BEGIN
    FOR t IN SELECT main_table FROM ao_history ORDER BY main_table LOOP
        PERFORM pg_temp.seed_history_row(t);
    END LOOP;
END $$;

CREATE TEMP TABLE ao_seeded ON COMMIT DROP AS
SELECT history_table, pg_temp.seeded_row(history_table) AS seeded FROM ao_history;

SELECT has_trigger('topology', history_table, 'trg_' || history_table || '_append_only',
    format('I-01: topology.%s has trigger trg_%s_append_only', history_table, history_table))
FROM ao_history ORDER BY history_table;

SELECT throws_ok(
    format('UPDATE topology.%I SET change_reason = %L WHERE change_reason = %L', history_table, 'pgTAP tampered', 'pgTAP I-01 seed'),
    'P0001', format('topology.%s is append-only', history_table),
    format('I-01: UPDATE on topology.%s raises topology.%s is append-only', history_table, history_table))
FROM ao_history ORDER BY history_table;

SELECT is(pg_temp.seeded_row(s.history_table), s.seeded,
    format('I-01: the row in topology.%s is unchanged after the rejected UPDATE', s.history_table))
FROM ao_seeded s ORDER BY s.history_table;

SELECT throws_ok(
    format('DELETE FROM topology.%I WHERE change_reason = %L', history_table, 'pgTAP I-01 seed'),
    'P0001', format('topology.%s is append-only', history_table),
    format('I-02: DELETE on topology.%s raises topology.%s is append-only', history_table, history_table))
FROM ao_history ORDER BY history_table;

SELECT is(pg_temp.seeded_row(s.history_table), s.seeded,
    format('I-02: the row in topology.%s is still there after the rejected DELETE', s.history_table))
FROM ao_seeded s ORDER BY s.history_table;

-- ---------------------------------------------------------------- I-04: the self-check finds a missing trigger
-- Last in the file: it drops a trigger the tests above rely on. IF EXISTS keeps the file running before the trigger
-- exists; the throws_ok below then fails, as it should.
SELECT lives_ok($$SELECT topology.check_versioning('substations')$$,
    'I-04: check_versioning passes for topology.substations while its history trigger is in place');

DROP TRIGGER IF EXISTS trg_substations_history_append_only ON topology.substations_history;

SELECT throws_ok($$SELECT topology.check_versioning('substations')$$, 'P0001', NULL,
    'I-04: with trg_substations_history_append_only dropped, check_versioning raises');
SELECT throws_like($$SELECT topology.check_versioning('substations')$$, '%topology.substations\_history%',
    'I-04: ... and the error names topology.substations_history');

SELECT * FROM finish();
ROLLBACK;
