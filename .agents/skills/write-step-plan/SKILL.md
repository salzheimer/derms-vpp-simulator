---
name: write-step-plan
description: Draft the plan for one phase-plan step (for example p1-s02) in the shape that test spec steps need - scope, decisions, project structure and public surface, error-handling contract, parts with acceptance criteria, a test catalogue with IDs, traceability, risks, verification, and open questions for review - as a draft for a human to approve. Use when a human asks to plan a step. Never approves the plan or decides its open questions.
---

# write-step-plan

Drafts the step plan that the test author and implementer work from. What each agent needs from a plan is listed in `.ai/rules/agent-workflow.md` ("What the step's plan gives the agents"); this skill produces a plan with every input in that table, and does not change the rule. The reference is `.ai/plans/P1_S01_GRID_TOPOLOGY_PLAN.md`; the shape is in `template.md` next to this file.

**The draft proposes; a human decides.** The plan is a draft until a human approves it, and every choice the drafter makes is an open question for that human. This skill never approves a plan, never marks a question decided, and never starts a part.

This skill assumes today's Markdown plans, with status and review items in the repo (`.ai/plans/AI_HARNESS_PLAN.md`, section 10, question 1). The planning cycle (section 10, questions 2 and 3) may change the format; this skill follows when it does.

## Commands

| Purpose | Command |
|---|---|
| A part's row and dependencies read as the preflight reads them | `.agents/skills/run-step/scripts/preflight.py <part-id>` |
| What the test author would receive | `.agents/skills/run-step/scripts/handoff.py test-author <part-id>` |
| Checks for the change | `.agents/skills/verify/scripts/select-checks.py --worktree` |

## 1. The request

A human names the step (an ID in the phase plan, for example `p1-s02`). Planning a step is not approval to build it. If the step is not in a phase plan, or its phase plan section is missing, stop and ask.

## 2. Read the sources

Read these before writing. The plan links them and does not restate them:

* the step's section in the phase plan (domain, features, contracts) and the phase's Definition of Done;
* `AGENTS.md` and the rules for the area: `csharp-monolith.md`, `sql-ddl.md`, `testing.md`, `security.md`, `domain-glossary.md`, and `python-sidecar.md` for the sidecar;
* the schema the module owns (`infrastructure/postgres/core/rva_core_init.sql`) and its pgTAP tests;
* `docs/architecture/model-validation-scenarios.md`: the scenarios the module owns, and their "Domain (pending)" items;
* the upstream modules' contracts as built, not as planned: `docs/architecture/module-contracts.md` and their `.Contracts` code;
* the upstream plans' review items. An item still `open` that shapes this step (for example a contract this step calls) is listed as an upstream dependency, never decided here.

## 3. Draft

Copy `template.md` to `.ai/plans/P<phase>_S<nn>_<AREA>_PLAN.md` (for example `P1_S02_SIMULATION_PLAN.md`) and fill every section. Section by section:

* **Scope:** in scope and out of scope, each out-of-scope item with where it goes.
* **Decisions:** only choices a human has made, each with its source. The column is "Choice", never "Decision": `run-step`'s preflight reads a table with a `#` column and a header starting with "Decision" as review items.
* **Project structure and public surface:** every contract type and member, error code (`<Area>.<Code>`), route, option, and event the step adds, each with its part. The test author stubs exactly this (`agent-workflow.md`, "Review items"), so a name left out becomes a shape it has to invent.
* **Error-handling contract:** the `Error.Kind` to HTTP table for this module, the rules every unexpected-failure test asserts, and the fault injections. Reuse an upstream module's rules by linking them, and say what differs.
* **Parts:** each part small enough for one reviewable PR, with IDs `<step-id>a`, `<step-id>b`, …, a "Depends on" column of part IDs, status `Not started`, and acceptance criteria that name the test IDs. Put the checks every part shares in the paragraph above the table, as the reference plan does.
* **Open questions:** every proposal, in one table with a Part column and `open` decisions. That covers each public-surface name, error code, route, option, and design choice not decided in step 2's sources.
* **Test catalogue:** one subsection per part, with the part ID in its heading (the test author's handoff includes every section whose heading names the part). Every row has an ID, a kind (S, EF, UF), a layer, and an observable expected result. Every expected failure in the contract has an EF row, and every fault injection a UF row.
* **Traceability:** each pending scenario item the module owns, mapped to test IDs or marked out of scope with where it goes.
* **Risks and verification:** as in the reference plan.

Keep the plan to what an agent needs. Link a source rather than copying it, so the plan does not drift from it. There is no size limit yet (section 10, question 3).

## 4. Check the draft

* **Every input is there.** Go through each row of "What the step's plan gives the agents" and name where the draft has it.
* **The tooling reads it.** For each part, run `preflight.py <part-id>`. The part has one canonical row, and its dependencies resolve. No Decisions row appears as a review item. The plan's own open questions appear as FAIL only for parts that depend on the part they belong to.
* **The handoff is complete.** For each part, run `handoff.py test-author <part-id>`. The handoff has the part's row and its test-catalogue subsection.
* **The test author could start.** Read each part's handoff as the test author would (`.agents/agents/test-author.md`, "What you need before starting"). List every point where it would stop. An open question the part depends on is such a point, and that is expected until a human decides it.
* **Paths resolve.** The reference check does not scan plans (review item Z3), so check each path in the draft by hand.

## 5. Hand it to the human

Commit the plan as `<step-id>: plan draft` on a branch `step/<step-id>-plan`, starting from the latest `main`. Also add a link to the plan from the phase plan's step section. Open a pull request whose description lists:

* the open questions;
* the upstream items the step waits on;
* the result of each check in step 4, including where the test author would stop.

Then stop. A human decides the open questions (recorded with `record-decision`), sets the plan's status to approved, and approves each part before it starts (`agent-workflow.md`).
