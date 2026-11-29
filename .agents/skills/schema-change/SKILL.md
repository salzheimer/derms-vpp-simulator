---
name: schema-change
description: Make one PostgreSQL schema change in infrastructure/postgres, in order - the pgTAP test first, the DDL, comments with facts tags, versioning or append-only triggers, the init script's self-check lists, data-model.md, and run_tests.sh. Use when adding or changing a table, column, constraint, trigger, function, or seed row. Never weakens the lint or a test.
---

# schema-change

The steps for changing the schema, in order. The constraints are in `.ai/rules/sql-ddl.md`; this skill applies them and does not repeat or override them. Read the rule first: section 1 (comments and the facts tag), sections 2 to 4 (naming, types, keys and module boundaries), and sections 5 to 8 (change tracking, scripts, tests, the lint).

It covers the `topology` and `simulation` schemas in `infrastructure/postgres/core/rva_core_init.sql`. The telemetry database (`infrastructure/postgres/telemetry/telemetry_init.sql`) has no self-check and no commented tables yet; a change there follows the rule, but steps 5 and 6 have nothing to update until it gets them.

## Commands

| Purpose | Command | Needs |
|---|---|---|
| Rebuild both databases, run the lint and every pgTAP file | `infrastructure/postgres/tests/run_tests.sh` | Docker |
| One pgTAP file | `infrastructure/postgres/tests/run_tests.sh pgtap/<file>.sql` | Docker |
| Checks the change selects | `.agents/skills/verify/scripts/select-checks.py --worktree` | |

In a Claude Code sandbox, Docker needs the sandbox disabled for the command (the verify skill's notes).

## 1. The pgTAP test first

Write the test before the DDL, and run it to watch it fail for the right reason (rule, section 7).

* Find the scenario in `docs/architecture/model-validation-scenarios.md`. A new behavior gets a new scenario entry there first, with its ID.
* The file is `infrastructure/postgres/tests/pgtap/<id>_<slug>.sql` (for example `gt05_local_overload.sql`), one per scenario. Start every assertion description with the ID (`'GT-05: ...'`).
* Build data from the shared fixtures in `infrastructure/postgres/tests/fixtures/`. If the test needs schema that does not exist yet, put that data in the test file itself, not in a shared fixture: every existing test loads the fixtures, and they may only reference schema that exists.
* Assert a rejection by SQLSTATE, and make sure the rule under test raises it. A good way to check: run the test against the current schema and confirm it fails with the expected message, not because of some other constraint.
* A gap the schema will not close in this change goes between `todo_start` and `todo_end`, with the decision it needs.

The red run: `run_tests.sh pgtap/<file>.sql`. The new assertions fail, and every other file still passes.

**In a step with a test spec** (`.ai/rules/agent-workflow.md`, "Test spec steps"), this step is the test author's reviewed spec commit. PostgreSQL has no stubs, so the red run is the test against the schema without the change. The implementer starts at step 2 and never changes a line of the reviewed test; the `harness / test-spec` check fails if it does.

## 2. The DDL

Edit the init script in place, keeping each schema's objects in dependency order: lookups, tables, comments, triggers, versioning, seeds, outbox, self-check (rule, section 6).

* Make every statement re-runnable: `CREATE ... IF NOT EXISTS`, `CREATE OR REPLACE` for functions and triggers.
* Seed rows: `INSERT ... ON CONFLICT (<natural key>) DO NOTHING`. For a table with a `BEFORE INSERT` trigger that writes to another table (the grid node tables register a `topology.grid_nodes` row), use `INSERT ... SELECT ... WHERE NOT EXISTS (<natural key>)` instead. That trigger runs before `ON CONFLICT` is checked, so `DO NOTHING` would leave an orphan row on every re-run.
* A cross-module reference is a plain ID or code with no foreign key (rule, section 4).
* Only an empty database runs the init scripts. A change to a deployed schema needs a migration tool, which does not exist yet (`PHASE_1_PLAN.md`); if a step changes a deployed schema, stop and ask.

## 3. Comments

Every new table and column gets a `COMMENT` in the format of rule section 1, which defines the facts tag. A template:

```sql
COMMENT ON TABLE <schema>.<table> IS '<what one row is, why the table exists, and what a reader must know to use it correctly>';
COMMENT ON COLUMN <schema>.<table>.<column> IS
    '<purpose: what the value means, its unit, what NULL or other special values mean>. [<TYPE>; <NOT NULL|NULL>; <the other facts items that apply, from rule section 1>]';
```

For a column that refers to another module's data with no foreign key, add a `REF` item that says how it is validated, as in rule section 1's `simulation_asset_states.asset_id` example.

Do not write comments on `created_at`, `sys_period`, or any `_history` column by hand; step 4 generates them.

## 4. Change tracking

Choose by the kind of data (rule, section 5):

* **Edited state** (`topology`): system-versioned. Add the table to the `SELECT topology.enable_versioning(t)` call list near the end of the `topology` section. After an `ALTER TABLE` on a versioned table, or a changed main-column comment, call `topology.enable_versioning('<table>')` again in the same script. A renamed or retyped column is changed in the history table by hand first.
* **Things that happen** (grid state events, simulation run events, later telemetry): append-only. Add a `trg_<table>_append_only` trigger that rejects `UPDATE` and `DELETE`, as `topology.grid_state_events` and `simulation.simulation_run_events` have.
* **Who and why:** writes take the actor and reason from `SET LOCAL rva.*`, recorded by the versioning trigger or the event table.

## 5. The self-check

Search the init script for `-- self-check:` and update its lists:

* a new versioned table goes in the `check_versioning` array;
* a new grid node table goes in the `trg_<table>_grid_node` array.

The self-check also fails the init when any `topology` or `simulation` table or column has no comment, so step 3 is checked here too.

## 6. Docs

* `docs/architecture/data-model.md`: update the ERD for every new or changed table, column, or relationship, in the same pull request.
* `docs/architecture/model-validation-scenarios.md`: the scenario's row points at its pgTAP file, and a "Domain (pending)" item the change closes is updated.

## 7. Run and check

Run `run_tests.sh`. It recreates both databases from their init scripts, runs the lint, and runs the whole pgTAP suite. Before opening the pull request, confirm:

1. Every new table and column has a comment in the rule's format, and the history comments were regenerated (step 4).
2. `run_tests.sh` passes: the init, the self-check, the lint, and every pgTAP file. The new assertions now pass, and no other file changed result.
3. The change ships with the pgTAP tests that cover it, and `data-model.md` is updated.
4. A lint failure was fixed in the schema or the comment, never by changing the lint (rule, section 8).

Then run `select-checks.py --worktree` for the rest of the change's checks; a change under `infrastructure/postgres/` also selects the GridTopology integration tests.
