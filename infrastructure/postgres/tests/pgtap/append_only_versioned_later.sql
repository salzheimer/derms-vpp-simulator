-- I-05 (P1_S01_GRID_TOPOLOGY_PLAN.md, p1-s01i): a table versioned later gets an append-only history table too.
-- topology.enable_versioning creates trg_<t>_history_append_only on the history table it creates, so I-01 and I-02
-- (append_only_history.sql) hold for a table that is not in the init script.
BEGIN;
\ir ../fixtures/_helpers.sql

SELECT plan(10);

CREATE TABLE topology.pgtap_widgets
(
    pgtap_widget_id     BIGINT GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    pgtap_widget_code   VARCHAR(50) NOT NULL UNIQUE,
    rated_kw            DOUBLE PRECISION NOT NULL,
    created_at          TIMESTAMPTZ NOT NULL DEFAULT clock_timestamp(),
    sys_period          TSTZRANGE NOT NULL DEFAULT tstzrange(clock_timestamp(), NULL, '[)')
);
COMMENT ON TABLE topology.pgtap_widgets IS 'pgTAP test table, versioned after initialization (I-05)';
COMMENT ON COLUMN topology.pgtap_widgets.pgtap_widget_id IS 'Surrogate key. [BIGINT; NOT NULL; IDENTITY; PK]';
COMMENT ON COLUMN topology.pgtap_widgets.pgtap_widget_code IS 'Natural code. [VARCHAR(50); NOT NULL; UNIQUE]';
COMMENT ON COLUMN topology.pgtap_widgets.rated_kw IS 'Rating in kW. [DOUBLE PRECISION; NOT NULL]';

SELECT lives_ok($$SELECT topology.enable_versioning('pgtap_widgets')$$,
    'I-05: enable_versioning versions a table created after initialization');
SELECT has_table('topology', 'pgtap_widgets_history', 'I-05: enable_versioning creates the history table');
SELECT has_trigger('topology', 'pgtap_widgets_history', 'trg_pgtap_widgets_history_append_only',
    'I-05: enable_versioning creates trg_pgtap_widgets_history_append_only on the new history table');

INSERT INTO topology.pgtap_widgets (pgtap_widget_code, rated_kw) VALUES ('I05-W', 10);
DO $$ BEGIN PERFORM set_config('rva.change_reason', 'pgTAP I-05 uprate', true); END $$;
UPDATE topology.pgtap_widgets SET rated_kw = 12 WHERE pgtap_widget_code = 'I05-W';

SELECT results_eq(
    $$SELECT operation::text, rated_kw, change_reason::text FROM topology.pgtap_widgets_history$$,
    $$VALUES ('UPDATE', 10::double precision, 'pgTAP I-05 uprate')$$,
    'I-05: the new table''s history archives an UPDATE');

CREATE TEMP TABLE i05_row ON COMMIT DROP AS
SELECT md5(h::text) AS archived FROM topology.pgtap_widgets_history h;

SELECT throws_ok(
    $$UPDATE topology.pgtap_widgets_history SET rated_kw = 99, change_reason = 'pgTAP tampered'$$,
    'P0001', 'topology.pgtap_widgets_history is append-only',
    'I-05: UPDATE on topology.pgtap_widgets_history raises topology.pgtap_widgets_history is append-only (I-01)');
SELECT set_eq(
    $$SELECT md5(h::text) FROM topology.pgtap_widgets_history h$$,
    $$SELECT archived FROM i05_row$$,
    'I-05: the history row is unchanged after the rejected UPDATE (I-01)');

SELECT throws_ok(
    $$DELETE FROM topology.pgtap_widgets_history$$,
    'P0001', 'topology.pgtap_widgets_history is append-only',
    'I-05: DELETE on topology.pgtap_widgets_history raises topology.pgtap_widgets_history is append-only (I-02)');
SELECT set_eq(
    $$SELECT md5(h::text) FROM topology.pgtap_widgets_history h$$,
    $$SELECT archived FROM i05_row$$,
    'I-05: the history row is still there after the rejected DELETE (I-02)');

SELECT throws_ok(
    $$TRUNCATE topology.pgtap_widgets_history$$,
    'P0001', 'topology.pgtap_widgets_history is append-only',
    'I-05: TRUNCATE on topology.pgtap_widgets_history raises topology.pgtap_widgets_history is append-only (I-06, shape 8)');
SELECT set_eq(
    $$SELECT md5(h::text) FROM topology.pgtap_widgets_history h$$,
    $$SELECT archived FROM i05_row$$,
    'I-05: the history row is still there after the rejected TRUNCATE (I-06, shape 8)');

SELECT * FROM finish();
ROLLBACK;
