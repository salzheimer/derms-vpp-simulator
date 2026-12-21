# AGENTS.md

Canonical AI-agent instructions for the Resilient VPP Aggregator (RVA). Any AI coding tool working in this repo should start here. This file is a map, not an encyclopedia — see `.ai/rules/` for detail on each topic.

## What this project is

RVA is an orchestration platform for a Virtual Power Plant: managing 500+ Distributed Energy Resources (DERs, primarily home/grid batteries) across substations in the Portland/PNW grid. See `.ai/plans/MASTER_PLAN.md` for the executive summary and roadmap, and `README.md` for the human-facing pitch.

## Architecture: Hybrid Modular Monolith

- **C# core (`src/Rva.Backend`, .NET 10)** — the source of truth for grid state, security, and dispatch commands. Authoritative and mission-critical. A single `Rva.Host` host composes isolated module projects (`Rva.Modules.*`), each owning its own domain and data, vertically sliced by feature, and sharing only a minimal `Rva.SharedKernel`.
- **Python AI sidecar (`src/Rva.Intelligence`, FastAPI + PyTorch)** — produces load forecasts and dispatch *recommendations only*. It is a **Consultant, not the Decision Maker** — it never has direct dispatch authority.
- **Simulator (`src/Rva.Simulator`)** — Monte Carlo "Chaos Engine" for fault injection (thermal, voltage, comms) to test resilience. A separate process that talks to the backend only over HTTP and MQTT; it is not a backend module.

Full detail: `.ai/rules/csharp-monolith.md` and `.ai/rules/python-sidecar.md`.

## Key patterns

- **Circuit Breaker (Polly)** isolates the grid core from AI sidecar latency or bad output.
- **Reconciliation Loop** continuously compares commanded state vs. actual telemetry.
- **Anti-Corruption Layer (ACL)** on MQTT ingestion into the domain model.
- **CQRS / Saga** for command handling and the reconciliation workflow.
- **Immutable audit trail** via Serilog `AuditTo` — append-only, tamper-evident (the Audit module, Phase 4; until then, the history and event tables).

## How the AI layer is organized

- **`.ai/` is what agents must know:** rules (`.ai/rules/`, constraints that always hold for an area) and plans (`.ai/plans/`, the roadmap, steps, and their status). Every "never" and "must" lives in a rule.
- **`.agents/` is what agents can do:** agent definitions (`.agents/agents/`), skills (`.agents/skills/`, procedures loaded for a task, with any scripts they run), agent hooks (`.agents/hooks/`, scripts every agent tool runs before a shell command or at session start), agent identity (`.agents/identity/`, the GitHub App each tool pushes and opens pull requests as, so only a human approves and merges), agent evals (`.agents/evals/`, merged steps replayed to check that the agent definitions still work: `.agents/evals/README.md`), and factory metrics (`.agents/metrics/metrics.py`, each step's lead time, human-gate wait, spec corrections, and review-item age, from git history and the plans). A skill links to the rules it applies and does not repeat them.
- **Tool folders hold thin adapters only:** `.claude/`, `.codex/`, `.cursor/rules/`, and `.github/copilot-instructions.md` point to the canonical files above and carry only tool-specific notes. The hook adapters (`.claude/settings.json`, `.codex/hooks.json`, `.cursor/hooks.json`) only register scripts from `.agents/hooks/`. Never put project guidance in an adapter; add it to the canonical file.

## Finding the next piece of work

`.ai/plans/MASTER_PLAN.md` (phases) → the phase plan (`PHASE_1_PLAN.md`, steps) → the step plan, such as `P1_S01_GRID_TOPOLOGY_PLAN.md`, whose Parts table holds each part's canonical status, dependencies, and acceptance criteria. Work on the AI harness and the software factory is in `.ai/plans/SOFTWARE_FACTORY_PLAN.md`; `.ai/plans/AI_HARNESS_PLAN.md` records the general harness built before it. A part starts only when a human approves it (`.ai/rules/agent-workflow.md`).

## Where to look next

- `.ai/rules/agent-workflow.md` — human checkpoints, plan-step scope, branch/PR workflow for agents, test spec steps, and what is enforced where.
- `.agents/agents/` — canonical agent definitions (`test-author.md`, `implementer.md`, `reviewer.md`); `.claude/agents/` and `.codex/agents/` hold thin wrappers that point at them. After changing a definition, run its evals (`.agents/evals/README.md`).
- `.agents/skills/` — canonical skills: `verify` (build, test, and lint commands, and `select-checks.py`, which picks and runs the checks a change needs), `run-step` (one plan step from preflight to pull request, with a hard stop for human review of the spec commit), `record-decision` (records a human's keep or change decision on a review item), `decision-brief` (one brief for a human to decide the open review items that hold a part), `write-step-plan` (drafts a step plan with every input the agents need, for a human to approve), `schema-change` (one PostgreSQL schema change in order, test first), `csharp-module-scaffolder` (a new backend module with no features), and `add-feature-slice` (one feature added to a module); `.claude/skills/` holds thin wrappers.
- `.ai/rules/csharp-monolith.md` — C# module layout, conventions, sovereignty principle.
- `.ai/rules/module-conventions.md` — how module code works: `Result` and error kinds, error codes, problem details, `UnitOfWork`, `TimeProvider`, as-of reads, options, readiness, feature folders; GridTopology is the reference.
- `.ai/rules/sql-ddl.md` — SQL DDL standard: required table/column comments and their checked format, naming, types; read before writing or changing any SQL.
- `.ai/rules/python-sidecar.md` — the Consultant constraint and how to check it, what the sidecar has today, the shape of a recommendation, input validation, errors and time, data sources, layout and the image, tests.
- `.ai/rules/testing.md` — test frameworks (xUnit v3 on Microsoft.Testing.Platform, pgTAP, pytest), approved test packages, where test projects live; read before adding or changing any test project.
- `.ai/rules/domain-glossary.md` — domain terms (DER, `Asset`, `GridNode` hierarchy, grid state, constraint path, etc.) and the terms and IDs used in step plans and test names (S/EF/UF, U1–U5, fixtures A–D).
- `.ai/rules/security.md` — what applies now (secrets, no internals in responses, actor and reason on every write, AI output as untrusted input, substation-level dispatch) and what is planned, by phase (JWT, OIDC RBAC, the Audit module, Zero Trust).
- `.ai/plans/MASTER_PLAN.md` — roadmap and phases; `.ai/plans/SOFTWARE_FACTORY_PLAN.md` — hardening the project harness and running the factory (planning loop, observations); `.ai/plans/AI_HARNESS_PLAN.md` — the general harness it follows.
- `docs/architecture/` — diagrams of the target design (project structure, module dependencies, runtime, module contracts, data model, model validation scenarios). Rules win when they disagree; a change that affects a diagram updates it in the same pull request.

## Ground rules

- Do not give the Python sidecar dispatch authority — it advises, the C# core decides.
- Audit logs are append-only; never edit or delete existing audit records.
- Dispatch logic must respect substation-level balance, not just fleet-wide totals.
- Modules never touch another module's entities, `DbContext`, or tables — only its `.Contracts`.
