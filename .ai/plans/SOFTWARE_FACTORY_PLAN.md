# Plan sf: Harden the project harness and start the software factory

**Status:** approved (S. A., 2026-12-20: PR #73 merged, and confirmed when starting `sf-01`); every planning question decided (S. A., 2026-12-20, section 2) · **Follows:** `AI_HARNESS_PLAN.md` (the general harness; `ai-24` finishes there) · **Runs alongside:** project work in `PHASE_1_PLAN.md` · **Last plan file:** once `sf-12` lands, this plan's open parts move to GitHub Issues and this file is frozen as history (F11)

## 1. Goal and scope

`AI_HARNESS_PLAN.md` built a general harness: rules, three agents, seven skills, CI checks, hooks, agent identity, evals, and metrics. This plan does three things with it:

1. **Harden the harness for this project.** Require the build and database checks, split reference material out of the rules, and prove the build loop with a first live `run-step`.
2. **Start the factory, with a planning loop.** Agents carry work from an idea to a pull request, with a human gate at each stage. Planning moves out of large Markdown files in the repo and into GitHub Issues, so planning needs no commits (section 3).
3. **Observe and improve.** Each run leaves data: time, stops, cost, eval scores, review findings, stakeholder concerns. A retro turns that data into proposals, and the human decides each one (section 5).

**The factory, not the product.** This plan covers how work is done: planning, gates, agents, skills, evals, metrics, and instructions. What the product must do, including grid safety, belongs in product plans and product tests (section 7). Stakeholder personas raise product concerns while planning, but they never decide, and the checks they ask for are built as product work.

**Why now.** The evaluation of 2026-12-11 found the bottleneck is the human decision queue, not the agents. X1–X13 and Y1–Y6 in `P1_S01_GRID_TOPOLOGY_PLAN.md` have been `open` since 2026-11-07 and 2026-11-12, `p1-s01e` cannot start under the decision gate, and `run-step` has never run live (`AI_HARNESS_PLAN.md`, Z22). The human also wants help finding gaps in domain areas they know less well, which is what the stakeholder panel is for (section 4).

**In scope:** `AGENTS.md`, `.ai/` (rules, a new `.ai/reference/`, a new `.ai/specs/`, plans), `.agents/`, the tool adapters, `.githooks/`, `.github/`, and the repository's GitHub Issues and labels.

**Out of scope:** product code and tests (F6, section 7), the decisions themselves (only the human makes them), and `ai-24`.

## 2. Decisions

All decided by the human: in this conversation on 2026-12-20 unless another source is given. None is open.

| # | Choice | Decided |
|---|---|---|
| F1 | No new `ai-NN` parts; new harness and factory work goes here. | S. A., 2026-12-12 and 2026-12-20 |
| F2 | This plan owns `AI_HARNESS_PLAN.md` section 10, questions 2–5. Question 1 changes: planning moves to GitHub Issues (F8), superseding "status, ordering, and approvals stay in the repo" (S. A., 2026-11-16). | S. A., 2026-12-20 |
| F3 | Scope: harden the project harness, start the factory with a planning loop, and observe it for improvements. | S. A., 2026-12-20 |
| F4 | Factory and product stay apart. Grid-safety checks are product work, in product plans. | S. A., 2026-12-20 |
| F5 | Domain definitions are reference, not rules. Reference lives in `.ai/reference/`. The glossary's binding statements become a rule, `.ai/rules/grid-model.md`. | S. A., 2026-12-20 |
| F6 | H1–H5 of `AI_HARNESS_PLAN.md` stay in force, and so does H6: no part of this plan changes a file under `src/` or `tests/`. Work that needs either goes to a product step. | S. A., 2026-12-20; H1–H6 approved 2026-11-14 |
| F7 | This plan's parts are `sf-NN`, on branches `step/sf-NN-<slug>`. After the move to Issues, every step keeps a readable ID (`p1-s01e`, `sf-14`) at the start of its issue title, and branches and commit titles keep using it. | S. A., 2026-12-20 |
| F8 | **Repo and Issues.** GitHub Issues hold the backlog, briefs, stakeholder concerns, questions, decisions, stages, order, and approvals. The repo keeps rules, reference, and each approved step spec: `.ai/specs/<step-id>.md`, copied from the approved issue as the first commit on the step branch, so tests, evals, and checks trace to a fixed version. | S. A., 2026-12-20 |
| F9 | **Approvals are labels the human's account adds** (`approved`, `decision:*`). `preflight.py` accepts one only if the issue timeline shows the human added it, not an agent's app, and only if the issue body was not edited afterwards. | S. A., 2026-12-20 |
| F10 | **Stages are `stage:*` labels**, set by agents through their GitHub Apps. A Project board may show them; nothing depends on it. | S. A., 2026-12-20 |
| F11 | **Migration:** open work (open parts in the product plans, open X and Y items, this plan's open parts) becomes issues. The plan files are frozen as history, each with a pointer to its issues. | S. A., 2026-12-20 |
| F12 | **Stakeholder panel:** one agent definition, one charter per persona. Grid operations & safety and security & compliance review every time. DER integration & firmware, utility executive & regulator, architecture, and quality are chosen by the area the work touches. The panel reviews the shaped brief and again the draft step plan. Every concern cites a source or is marked unsourced. | S. A., 2026-12-20 |
| F13 | **M1 first:** `p1-s01e` runs through `run-step` on today's repo plans (after the human decides X1–X13), before the move to Issues. Parts after Stage 3 start only after M1. | S. A., 2026-12-20 |
| F14 | **Work in progress:** at most one product step and one factory part between `approved` and `done` at a time. | S. A., 2026-12-20 |
| F15 | **Required checks** added to `main`: `build-test`, `image (backend)`, `image (simulator)`, `image (intelligence)`, `db-tests`, and the `harness` jobs `run-step`, `select-checks`, `evals`, and `metrics`. | S. A., 2026-12-20 |
| F16 | **Spec size:** warn when a step spec is over 200 lines; split the step at planning time. | S. A., 2026-12-20 |
| F17 | **No revert guard.** Its cause, merges of `main` reverting decided rows in plan files (PRs #66, #71), goes away with F8 and F11. This supersedes the 2026-12-12 routing of that check here. | S. A., 2026-12-20 |
| F18 | Remove `.cursor/hooks.json` (Cursor's agent is not used, Z28). Keep the `.cursor/rules/` adapters for the editor. | S. A., 2026-12-20 |
| F19 | **CI reviewer:** runs only when the human adds the `agent-review` label, posts one comment (never a review), capped at USD 5 a run. | S. A., 2026-12-20 |
| F20 | **Dependabot:** NuGet, pip, Docker, and GitHub Actions, weekly, grouped by ecosystem, minor and patch only; major versions by hand. | S. A., 2026-12-20 |

## 3. The planning loop

### Stages and gates

Each row is a stage of one piece of work, recorded as a `stage:*` label on its issue (F10). A gate is something only the human does (F9).

| Stage (`stage:` label) | What exists | Who acts | Leaves the stage when |
|---|---|---|---|
| `idea` | An idea issue: title, source (`source:human`, `retro`, `reviewer`, `deferred`), one paragraph | The human, `step-retro`, the reviewer, or a deferred item | **Gate G1:** the human adds `shape` |
| `shaping` | A brief in the issue body (template below), then the panel's concerns as sub-issues | `shape-work`, then `stakeholder-review` | Every `blocking` concern has a decision label (G2) |
| `planning` | A step issue whose body is the draft spec (the `write-step-plan` sections, at most 200 lines, F16), its questions as sub-issues, and the panel's second pass | `write-step-plan`, `stakeholder-review`, `decision-brief` | Every question and blocking concern is decided, then **Gate G3:** the human adds `approved` |
| `ready` | An approved step whose dependencies are done | `next-work` lists it | A work-in-progress slot is free (F14) |
| `in-progress` | The step branch: `<id>: spec` (copied from the approved issue), `<id>: test spec`, then code | `run-step`: preflight, test author, **Gate G4** (spec review, as today), implementer | The implementer opens the pull request |
| `in-review` | The pull request (`Closes #<issue>`) | The reviewer, when the human asks or adds `agent-review` | **Gate G5:** the human merges |
| `done` | The merged step and its retro comment | `step-retro`; new ideas it proposes start at `idea` | — |

`blocked` and `deferred` labels can be added at any stage, with a comment saying why. Nothing moves an issue backwards without a comment.

### Issues, labels, and records

* **Kinds:** `kind:idea`, `kind:step`, `kind:question`. A question or concern is a sub-issue of the step or brief it belongs to. Dependencies between steps use GitHub's issue dependencies ("blocked by"), or a `Depends on:` line where the API lacks them (`sf-09` checks).
* **Decisions** (the review items of `agent-workflow.md`): the human adds `decision:keep`, `decision:change`, `decision:information`, or `decision:non-blocking`, with a comment giving the reason. `record-decision` closes the question with a link to that comment. A `change` names its follow-up issue.
* **Approval** (G3): the human adds `approved` to the step issue. `preflight.py` rejects an approval when anyone other than the human added the label, or when the body was edited after it (F9). Editing an approved spec means removing `approved`, editing, and approving again.
* **Spec commit:** `run-step` writes the approved body to `.ai/specs/<step-id>.md` and commits it as `<step-id>: spec`, the first commit on the step branch. The test author reads that file, not the issue. The `test-spec` check and the reviewer compare against it, and the evals replay it.
* **Brief template** (`kind:idea` body once shaped): problem; who it is for; the outcome and how it will be checked; size the human will spend; out of scope; areas touched (which choose the personas); risks; owning phase; candidate dependencies.

### The stakeholder panel

* **One agent, many charters (F12).** `.agents/agents/stakeholder.md` reviews one brief or draft spec through one persona. Each persona is a charter in `.ai/reference/personas/<persona>.md`: the role, what it cares about, the rules and reference it grounds in, the questions it always asks, what it ignores, and the real-world expert who could confirm its concerns.

  | Persona | Runs on | Grounded in |
  |---|---|---|
  | Grid operations & safety | Every review | `grid-model.md`, `security.md` (dispatch), IEEE 1547, the validation scenarios |
  | Security & compliance | Every review | `security.md`, NERC CIP as the target, the audit plans |
  | DER integration & firmware | Telemetry, device integration, protocol mappings, the simulator | Protocol mappings, OpenADR and IEEE 2030.5, the telemetry plans |
  | Utility executive & regulator | Programs, settlement, envelopes, customer data, reporting | `MASTER_PLAN.md` section 2, programs and settlement |
  | Architecture | A new module, contract, or cross-module dependency | `csharp-monolith.md`, `module-conventions.md`, `module-contracts.md` |
  | Quality | Every draft spec; a brief only when its outcome is hard to check | `testing.md`, the test catalogue conventions, the fixtures |

* **One round, then a merge.** The `stakeholder-review` skill runs the chosen personas in parallel, merges duplicates, flags conflicts between personas, and opens one `kind:question` sub-issue per concern. Each concern has: persona; the concern; why it matters; its source (a rule, reference, standard and section, or plan item), or `unsourced: verify with <expert>`; `blocking` or `advisory`; and the question the human should answer. Personas do not debate each other.
* **Trust is measured.** The panel's evals (`sf-16`) replay the `p1-s01c` and `p1-s01d` briefs and count how many of X1–X13 and Y1–Y6 it raises. Unsourced concerns are reported as a share of all concerns in every review.

## 4. Parts

Each part is one branch and one PR. In every part the acceptance criteria also include: the `harness`, `ci`, `db-tests`, and `test-guardrail` workflows pass; `check-references.sh` passes; `select-checks.py` reports every selected check as passed; and `git diff --name-only origin/main...HEAD -- src/ tests/` is empty (F6).

### Stage 1: Close-out and gates

| Part | Scope | Depends on | Status | Acceptance criteria |
|---|---|---|---|---|
| `sf-01` | **Close out the harness plan; teach the scripts `sf-NN`.** Mark `AI_HARNESS_PLAN.md` closed except `ai-24`, with a pointer here from its section 10, rewriting nothing (Z1). Link each section 7 item to its new home (section 7 below; item 8 is `sf-18`). Replace the step-ID patterns in `preflight.py` (`STEP_ID`, `DEP`) and `metrics.py` (`STEP_ID`) with one shared pattern that also accepts `sf-NN`. | — | Done (PR #77) | `preflight.py sf-02` finds its row and dependencies. `metrics.py` lists every `sf-` part. Both scripts' tests cover `ai-07a`, `p1-s01c`, and `sf-01`. Every item in `AI_HARNESS_PLAN.md` section 7 links to its new home. |
| `sf-02` | **Required checks (F15).** Add them to `.github/rulesets/main.json`. Remove `db-tests`'s paths filter, or add a job that reports success when no database path changed, so the required check always reports. Update "Current enforcement" in `agent-workflow.md`. The human applies the ruleset live. | — | Not started | A PR that changes only a plan file gets a result from every required check. The live ruleset matches the file (`gh api`). |

### Stage 2: Prepare and observe the first live run

| Part | Scope | Depends on | Status | Acceptance criteria |
|---|---|---|---|---|
| `sf-03` | **`decision-brief` skill.** Collects every `open` item that blocks a part, plus reviewer findings not yet in a table (`AI_HARNESS_PLAN.md` section 7, item 1: eight undeclared `p1-s01c` error codes, `MaxAssetPageSize`, the 50 ms budget, three `p1-s01d` notes), adds the missing ones as `open`, and writes one brief: for each item the question, options, a recommendation with its reason, and the parts it blocks. Written for today's plan tables; `sf-10` moves it to Issues. | `sf-01` | Done (PR #81) | Run for `p1-s01e`, the brief covers X1–X13 and every finding above. No `Decision` cell changes. |
| `sf-04` | **Run records.** `handoff.py` and the three agents append one record per run to `.agents/metrics/runs.jsonl`: step, agent, start and end, outcome (done, stopped, failed), stop reason (wrong test, public surface, missing input, failed check, preflight), cost if known, and the definition's version. `metrics.py` reports stops by reason. Closes Z66. | `sf-01` | Not started | A `run-step` dry run on `p1-s01e` writes a valid record; `metrics.py` counts stops by reason from it and from a fixture. |
| `sf-05` | **Eval baselines** for the test author and implementer: run the four evals with no result and record them. | — | Not started | Every eval in `evals.json` has a recorded result. A failure becomes an `open` item here, not a scorer change. |

**Milestone M1:** the human decides X1–X13 from the `sf-03` brief; `p1-s01e` (owned by `P1_S01_GRID_TOPOLOGY_PLAN.md`) runs through `run-step` and merges. `sf-04` records the run.

### Stage 3: Rules and reference (may run during M1)

| Part | Scope | Depends on | Status | Acceptance criteria |
|---|---|---|---|---|
| `sf-06` | **Create `.ai/reference/`; split the glossary (F5).** First move the binding statements (about 15: unknown capacity is never unconstrained; dispatch is capped by the smallest limit; callers never build a constraint path from parent IDs; grid state events are append-only; a fail-safe read never falls back; and the rest) into `.ai/rules/grid-model.md`, with a Cursor adapter in place of `domain-glossary.mdc` (H3: adapters point at rules). Then move the definitions to `.ai/reference/domain-glossary.md` and the plan and test terms to `.ai/reference/plan-terms.md`. Extend `check-references.sh` and `select-checks.py`, and their tests, to `.ai/reference/`. Update `AGENTS.md` and the agents' "Read first" lists. | `sf-01` | Not started | Every "must", "never", and "only" from the old glossary is in a rule, listed in the PR. No file in `.ai/rules/` is mostly definitions. The reference check covers the new folder. |
| `sf-07` | **Slim `agent-workflow.md`.** Keep the constraints. Move "What the step's plan gives the agents" to `.ai/reference/`, the pre-review checklist to `reviewer.md` and the PR template, and the description of rulesets, hooks, and identity to `.agents/identity/README.md`, keeping one line: never bypass a check. | `sf-06` | Not started | Every constraint is still in the rule, listed in the PR. The rule is under 1,200 words. The reviewer evals pass unchanged. |
| `sf-08` | **Trim the other rules; remove Cursor hooks (F18).** `security.md`: "What is planned" moves to the phase plans. `python-sidecar.md`: "What exists today" and the layout move to reference. `csharp-monolith.md`: the solution layout becomes a link to `docs/architecture/project-structure.md`, and the ingestion design moves to the architecture docs. Delete `.cursor/hooks.json` and its entries in `check-references.sh` and the hook tests. | `sf-06` | Not started | Each moved section exists in its new home; no "must" or "never" left a rule. The rules total under 8,000 words. The hook tests pass without the Cursor sample. |

### Stage 4: Planning on GitHub Issues (after M1)

| Part | Scope | Depends on | Status | Acceptance criteria |
|---|---|---|---|---|
| `sf-09` | **Issues foundation.** A script that creates the labels (section 3) and issue forms (`.github/ISSUE_TEMPLATE/`: idea, step, question). Check and record what the agents' GitHub Apps can do: issues, labels, sub-issues, issue dependencies, and whether they can write to a Project board owned by a personal account. One shared reading layer (`.agents/skills/run-step/scripts/issues.py`) over `gh api`, with tests that run on recorded responses. | M1, `sf-01` | Not started | Labels and forms exist on the repository. Each agent app can create an issue, add a `stage:*` label, and open a sub-issue; the results are written down. The reading layer's tests pass with no network. |
| `sf-10` | **Gates on Issues (F9).** `preflight.py` reads the step issue: `approved` added by the human and the body unedited since; no open `kind:question` sub-issue without a decision label; dependencies done, milestones such as M1 included (W1); a work-in-progress slot free (F14). `record-decision` and `decision-brief` work on issues. `agent-workflow.md` ("Review items", "Plan Status Tracking") and `AGENTS.md` ("Finding the next piece of work") describe the loop. | `sf-09` | Not started | On test issues, preflight fails when an app added `approved`, when the body changed after approval, when a question is undecided, when a milestone it depends on is not reached, and when both slots are taken, and passes otherwise. |
| `sf-11` | **Spec commits (F8, F16).** `run-step` writes `.ai/specs/<id>.md` from the approved issue as `<id>: spec`. The test author, implementer, reviewer, `check-test-spec.sh`, and the evals read the spec file. `check-references.sh` checks `.ai/specs/` and warns above 200 lines. | `sf-10` | Not started | A dry run on a test step creates the spec commit before the test spec. The evals for `p1-s01c` and `p1-s01d` still pass on their plan-file fixtures. |
| `sf-12` | **Migrate open work (F11).** Open parts of the product plans, X1–X13 (if any remain) and Y1–Y6, and this plan's open parts become issues with their IDs, links, and decisions. Each plan file gets a frozen header pointing at its issues. `metrics.py` reads stages and decisions from Issues for new work, and from the frozen plans for history. | `sf-10`, `sf-11` | Not started | Every open part and item has an issue. No plan file has an open row without an issue link. `metrics.py` reports both old and new steps. |
| `sf-13` | **`next-work`.** A script that lists the steps in `ready`: approved, dependencies done, in order, with the free work-in-progress slots. | `sf-10` | Not started | On test issues it lists exactly the ready steps and refuses a third concurrent step. |

### Stage 5: Shaping and the stakeholder panel

| Part | Scope | Depends on | Status | Acceptance criteria |
|---|---|---|---|---|
| `sf-14` | **Planning skills on Issues.** A new `shape-work` skill turns a `shape`-labelled idea into a brief (section 3 template) and moves it to `shaping`. `write-step-plan` writes the draft spec into a step issue, under 200 lines, with each question as a sub-issue. | `sf-12` | Not started | Shaping `p1-s02` (Simulation) produces a brief that names the GridTopology contract method it needs (Z34), and its draft spec passes the `sf-11` size check. |
| `sf-15` | **Stakeholder panel (F12).** `.agents/agents/stakeholder.md`, the six charters in `.ai/reference/personas/`, the Claude and Codex wrappers, and the `stakeholder-review` skill (persona choice by "areas touched", parallel runs, merge, one sub-issue per concern, a cost cap per review). | `sf-14` | Not started | On the `p1-s02` brief, the two core personas and the personas its areas select each run once; every concern has a source or `unsourced: verify with …`; duplicates are merged. |
| `sf-16` | **Panel evals.** Briefs and draft specs rebuilt from `p1-s01c` and `p1-s01d` as they stood before their X and Y items were found; score how many of X1–X13 and Y1–Y6 the panel raises, and the share of unsourced concerns. | `sf-15` | Not started | Each eval has a recorded result per charter version. |

### Stage 6: Observe and improve

| Part | Scope | Depends on | Status | Acceptance criteria |
|---|---|---|---|---|
| `sf-17` | **`step-retro` skill.** After a merge it reads the metrics, run records, eval results, spec corrections, decisions, and stakeholder concerns, compares what was built with the spec, and opens `kind:idea` issues (`source:retro`) for proposed changes to rules, skills, agents, or charters. | `sf-12`, `sf-04` | Not started | Run on `p1-s01e`, it reports lead time, gate waits, stops by reason, and cost, and opens each proposal as an idea. |
| `sf-18` | **Eval fixtures no harness file describes** (`AI_HARNESS_PLAN.md` section 7, item 8): test-author and implementer evals on `p1-s01e`. | M1, `sf-05` | Not started | No file the eval overlay copies names `p1-s01e`'s code. Each new eval has a result. |
| `sf-19` | **Reviewer in CI (F19).** A workflow that runs the reviewer when the human adds `agent-review` and posts one comment. | M1 | Not started | On a test PR, the label produces one comment within the cap; no label, no run. |

### Stage 7: After the merge

| Part | Scope | Depends on | Status | Acceptance criteria |
|---|---|---|---|---|
| `sf-20` | **Dependabot (F20).** | `sf-02` | Not started | Grouped PRs open on schedule and run the required checks. |
| `sf-21` | **Architecture docs drift.** A warning-only check comparing `docs/architecture/module-contracts.md` with the `.Contracts` projects. | `sf-01` | Not started | It lists today's differences, if any, and reports a planted one. |

**Deferred:** a read-only Postgres and Timescale MCP server for agents, after Phase 3 telemetry exists (`AI_HARNESS_PLAN.md` section 7, item 5); release, deploy, and operate stages, once there is an environment (Phase 4).

### Review items

Raised by the parts above, for a human's decision (`agent-workflow.md`, "Review items"; the decision gate applies).

| # | Part | Item | Proposed | Why | Decision |
|---|---|---|---|---|---|
| W1 | `sf-01` | `preflight.py` reads only step IDs from a "Depends on" cell, so the milestone in `sf-09`'s and `sf-18`'s (`M1`) is dropped: `preflight.py sf-09` checks `sf-01` alone | Leave it to `sf-10`, which rewrites the dependency check for Issues; until then, `run-step` for `sf-09` or `sf-18` asks the human to confirm M1. Or now: preflight fails on any token in the cell it cannot read | The preflight fails closed everywhere else; a dropped dependency passes silently | `keep (S. A., 2026-12-20, PR #77)` |
| W2 | `sf-01` | Section 7 names owners for the contract surface snapshot test and the append-only `_history` tables (`PHASE_1_PLAN.md`, GridTopology, before `p1-s01e`), but neither owning plan has an entry for them yet; `AI_HARNESS_PLAN.md` section 7 now links here | Add both as parts in `P1_S01_GRID_TOPOLOGY_PLAN.md` ahead of `p1-s01e`, in their own product-plan pull request with `write-step-plan` or by hand | Without a row, nothing gates `p1-s01e` on them and M1 can start without them | `keep (S. A., 2026-12-20, PR #77)` |

## 5. Observations and improvement

| Source | What it records | Read by |
|---|---|---|
| `metrics.py` (`ai-23`, `sf-12`) | Lead time, gate waits (G1–G5), spec corrections, decision age, per step | `step-retro` |
| `runs.jsonl` (`sf-04`) | Each agent run: outcome, stop reason, cost, definition version | `metrics.py`, `step-retro` |
| Eval results (`ai-22`, `sf-05`, `sf-16`, `sf-18`) | Score per agent or charter version | Anyone changing an agent or charter |
| Stakeholder concerns (`sf-15`) | Concerns per persona, sourced or not, and how each was decided | `step-retro`, the panel evals |
| Reviewer reports (`ai-11`, `sf-19`) | Findings per PR | `decision-brief`, `step-retro` |

The loop: a step merges; `step-retro` opens ideas; the human shapes the ones worth doing (G1); they go through the same planning loop as product work. Nothing changes a rule, skill, agent, or charter without a human's decision.

## 6. Human actions

* Approve this plan, then each part before it starts.
* Decide X1–X13 from the `sf-03` brief (M1), and Y1–Y6 before `p1-s01g`.
* Apply the ruleset from `sf-02` live; create the `agent-review` label (`sf-19`).
* Grant each agent's GitHub App issue permissions for `sf-09`, if it lacks them.
* Write the Claude wrapper for each new skill and agent (`.claude/skills/` is write-denied in the agent sandbox).
* Finish `ai-24`'s live Codex check.

## 7. Handed to the product plans

Tracked in their owning plans (as issues after `sf-12`); `sf-01` adds the links.

| Item | Why the factory needs it | Owner | Source |
|---|---|---|---|
| Decisions on X1–X13 and Y1–Y6 | The decision gate blocks `p1-s01e` and `p1-s01g` | `P1_S01_GRID_TOPOLOGY_PLAN.md` | `AI_HARNESS_PLAN.md` §7.1; `sf-03` prepares them |
| Contract surface snapshot test | Sees signatures, which `contracts` and `test-spec` cannot (Z12, R2) | `P1_S01_GRID_TOPOLOGY_PLAN.md`, `p1-s01h` (W2) | §7.2 |
| Append-only `_history` tables | The only audit record of topology changes until the Audit module | `P1_S01_GRID_TOPOLOGY_PLAN.md`, `p1-s01i` (W2) | §7.6 |
| Sidecar test tooling and Consultant tests | `select-checks.py` reports pytest and ruff as not available | Before Phase 2 sidecar work | §7.4, §7.7 |
| Grid-safety invariants as tests | The panel can raise them; only product tests enforce them | The Phase 2 dispatch step | F4 |

## 8. Risks

| Risk | Mitigation |
|---|---|
| **R1** Harness work keeps outpacing product work. | M1 comes first (F13); one factory part at a time (F14); retros propose only what a run showed. |
| **R2** A persona sounds authoritative but is wrong about the domain, and the human cannot tell. | Every concern cites a source or is marked unsourced with the expert to ask; concerns are questions, not answers; the panel's recall and unsourced share are measured (`sf-16`). |
| **R3** An agent records its own approval. | Preflight accepts only labels the human's account added, and only on an unedited body (F9). Agents act as their apps, never as the human. |
| **R4** Moving text out of rules loses a constraint (H4). | `sf-06`–`sf-08` move binding statements first and list each in the PR. |
| **R5** Planning in Issues loses history or traceability. | Plan files are frozen, not deleted; each approved spec is committed (F8); metrics read both (`sf-12`). |
| **R6** GitHub's issue APIs or app permissions fall short (sub-issues, dependencies, user-owned boards). | `sf-09` checks and records them first; dependencies fall back to a `Depends on:` line; nothing depends on a board (F10). |
| **R7** New required checks block PRs on flaky tests. | `ai-07a` fixed the known causes; a new flake is fixed as its own step, never by removing the check. |
