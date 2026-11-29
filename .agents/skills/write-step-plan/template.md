# Plan <step-id>: <Area> module

**Step:** `<step-id>` (Phase <n> Step <n> in `<PHASE_PLAN>.md`) · **Status:** draft, not approved; part statuses are tracked in the Parts table below · **Depends on:** <steps and parts, with their status>

<One paragraph. Name the sources this plan builds on and does not restate: the phase plan's step section (domain, features, contracts), the schema in `infrastructure/postgres/core/rva_core_init.sql`, the validation scenarios in `docs/architecture/model-validation-scenarios.md`, and the upstream modules' contracts as built (`docs/architecture/module-contracts.md` and their `.Contracts` projects). Say what this plan adds: the module's structure, the parts, the error-handling contract, and the tests.>

## 1. Scope

**In scope:** <what the step builds>

**Out of scope (later steps or phases):**
- <each item, with where it goes>

## 2. Decisions

<Only choices a human has made: in the phase plan, a rule, or the human's own words while planning. Each with its source. A choice the drafter proposes is an open question in section 5, not a row here.>

| # | Choice | Decided |
|---|---|---|
| D1 | <the choice> | <source: phase plan Step n, a rule, or (who, date)> |

## 3. Project structure

<The module and `.Contracts` layout (`.ai/rules/csharp-monolith.md`), as a tree with one line per folder or file that matters.>

### Public surface

<Everything the step adds that another module, a caller, or a test depends on. Each item names its part. Mark a proposed item "(proposed, Qn)".>

- **Contracts:** <interfaces, records, and their members>
- **Error codes:** `<Area>.<Code>`, each with its `Error.Kind`
- **Routes:** <method, path, and the feature that maps it>
- **Options:** `<Area>:<Setting>`, default and validation
- **Events:** <integration events, with their version>

## 4. Error-handling contract

**Expected failures** return `Result` failures with an `Error`; they are never thrown.

| `Error.Kind` | HTTP | Used for |
|---|---|---|
| Validation | 400 | <in this module> |
| NotFound | 404 | <in this module> |
| Conflict | 409 | <in this module> |
| Rule | 422 | <in this module> |

**Unexpected failures:** the rules every unexpected-failure test asserts (U1, U2, …): what is logged and how often, what the caller sees (a problem response that leaks no internals), and what is left written (nothing, or the named partial state).

**Fault injections** (FI-1, FI-2, …): each fault the tests inject, and how (an interceptor, a closed connection, a throwing fake).

## 5. Parts

Each part is one branch (`step/<step-id>x-<slug>`) and one PR. Every part's acceptance criteria also include: <the checks every part must pass, for example the solution builds and tests pass with no warnings, the architecture and test-guardrail suites pass, `run_tests.sh` passes, `ci` passes, every test listed for the part in section 6 exists and passes, and the docs named in the part are updated>.

| Part | Scope | Depends on | Status | Acceptance criteria |
|---|---|---|---|---|
| `<step-id>a` | <scope> | <parts, or —> | Not started | <test IDs that must pass, and any other check> |

### Open questions, for review

Proposals and open choices raised while planning. Each needs a human decision before the plan is approved; the plan is not approved while any is `open`. Upstream items this step depends on (another plan's open review items) are listed with their owner, not decided here.

| # | Part | Question | Proposed | Why | Decision |
|---|---|---|---|---|---|
| Q1 | `<step-id>a` | <the open point> | <the drafter's proposal> | <why> | `open` |

## 6. Test catalogue

Kinds: **S** success; **EF** expected failure (a `Result` error or 4xx, and nothing written); **UF** unexpected failure (asserts the U rules as they apply, with the named FI). Layers: **U** unit, **I** integration, **E** endpoint, **A** architecture.

### <step-id>a — <name>

| ID | Case | Kind | Layer | Expected |
|---|---|---|---|---|
| <L>-01 | <case> | S | U | <the observable result> |

## 7. Traceability to the validation scenarios

Every "Domain (pending)" item in `docs/architecture/model-validation-scenarios.md` that this module owns, with the tests that close it, or "out of scope" and where it goes.

| Scenario | Pending item | Tests |
|---|---|---|
| <ID> | <item> | <test IDs> |

## 8. Risks

| Risk | Mitigation in this step | Still needed later |
|---|---|---|
| **R1** <risk> | <mitigation> | <follow-up> |

## 9. Verification

- Per part: <the commands, from `.agents/skills/verify/SKILL.md`>.
- The test catalogue is the checklist: the PR description lists the part's test IDs and their results.
- <End-to-end check once the step is complete.>
