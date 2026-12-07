# Security & Compliance Rules

The target is alignment with NERC CIP; nothing is certified or assessed against it yet. This rule says what applies to code written today, and what is planned and when. Anything named here that does not exist yet says which phase brings it (`.ai/plans/MASTER_PLAN.md`, section 4), or that no phase does yet.

## What applies now

### Secrets

* **No password, key, or token in a committed settings file.** `appsettings*.json` hold connection strings without a password; the real values come from environment variables (`ConnectionStrings__Core`) or from a git-ignored `.env` file next to `infrastructure/docker/.env.example`, copied from it.
* The one exception is the local development default: `docker-compose.yml` falls back to `${RVA_DB_PASSWORD:-password}`, and `.env.example` shows the same value. It is for a developer's machine only; never reuse it, or add another default, for anything deployed.
* Compose, and any MCP server configuration added later (`.mcp/`), read secrets from the git-ignored `.env` files, never inline (`.gitignore`).
* A missing connection string fails startup with the name of its key, never its value: `src/Rva.Backend/Rva.Host/Deployment/DeploymentSettingsRegistration.cs`.
* Deployed secrets go in a managed vault, which arrives with the Phase 4 infrastructure as code (Key Vault).

### No internal details in responses

Every backend error response is problem+json with a `code` and a `traceId`, and carries no exception text, SQL, SQLSTATE, constraint name, stack trace, or connection string; neither does a readiness or health description. The rule is `.ai/rules/module-conventions.md` section 3; the host side is `src/Rva.Backend/Rva.Host/Errors/ProblemDetailsRegistration.cs`, and `ProblemAssertions.AssertSanitizedProblemAsync` (`tests/Rva.Modules.GridTopology.Integration.Tests/Hosting/ProblemAssertions.cs`) checks every endpoint failure against it. The Python sidecar keeps the same no-internals rule in its own format (`.ai/rules/python-sidecar.md`, section 5).

### Who and why, on every write

* **Every write records an actor and a change reason**, set at the start of its transaction (`.ai/rules/csharp-monolith.md` section 9; `.ai/rules/module-conventions.md` section 4). A save outside the module's `UnitOfWork` throws.
* Until the Identity module exists (Phase 3), the actor is the module's fixed system actor with `actor_type = system` (GridTopology plan, D17). Do not invent a user or service identity before then.
* **Change records are append-only.** Never write code that updates or deletes a row in a `_history` table or an event table (`topology.grid_state_events`, `simulation.simulation_run_events`). The event tables' `trg_<table>_append_only` triggers reject it, and a change that removes or weakens any `trg_<table>_append_only` trigger (including `topology.grid_nodes`') is never allowed. The history tables have no such trigger: only the versioning trigger writes them, and this rule is their only guard until one is added (`.ai/plans/AI_HARNESS_PLAN.md`, section 7, item 6). Until the Audit module exists, the history tables are the only audit record of topology changes (GridTopology plan, R7).

### AI output is untrusted input

* The Python sidecar advises and never decides (`.ai/rules/python-sidecar.md`, "The Consultant constraint"). Treat anything it returns like input from an external caller: validate it, and never let it reach a grid-impacting command except through the C# core's own checks.
* Any code that dispatches caps every command, whatever its source, by the grid's limits (no dispatch code exists yet; see the Dispatch row under "What is planned"). Today those limits are the node ratings and per-asset limits in GridTopology (`ConstraintPathSnapshot`, `docs/architecture/module-contracts.md`); `OperatingEnvelope`, which a utility's DERMS may supply instead, has no phase yet (`MASTER_PLAN.md`, section 2).
* Nothing calls the sidecar yet. The calls, their Polly circuit breaker, and the Safe-Fail defaults arrive in Phase 2.

### Access control today

No endpoint and no MQTT client is authenticated yet: the host maps no authentication or authorization, and the development broker allows anonymous clients (`infrastructure/mosquitto/mosquitto.conf`). Do not expose either outside a developer's machine or a test environment. Never skip or relax a check because a caller is on localhost, an internal address, or the compose network: network position never implies trust. Do not add an ad hoc authentication scheme (API keys, basic auth, a custom header) ahead of the planned ones below; ask instead.

### Dispatch: substation-level balance

Dispatch logic must respect substation-level balance (see `SubstationId` and the grid hierarchy in `.ai/rules/domain-glossary.md`), not just aggregate fleet totals: a fix that looks correct fleet-wide can still overload a single substation. No phase schedules the dispatch module yet (`.ai/plans/PHASE_1_PLAN.md`, "Audit module timing and dispatch phases"); the rule applies to any code that chooses or limits what assets do, including tests and the simulator.

## What is planned

Each item below does not exist yet. Until its phase, follow the "Until then" column; do not build a stand-in.

| Item | Phase | What it will require | Until then |
|---|---|---|---|
| Service-to-service authentication with JWT | 2 | Every call between services (host, simulator, sidecar) carries a JWT the receiver verifies | Calls are unauthenticated; see "Access control today" |
| User identity with OIDC, and RBAC with `Operator` and `Auditor` roles | 3 | Strict separation: an `Operator` controls, an `Auditor` monitors. No endpoint or command path lets an `Auditor` trigger a grid-impacting action. A login provider's `(issuer, subject)` maps to a UUIDv7 user ID (`csharp-monolith.md` section 9) | Writes run as the system actor (D17) |
| Audit module: an `IAuditProvider` contract in the Audit module's `.Contracts` project, and a synchronous Serilog `AuditTo` sink configured in `Rva.Host` to a tamper-evident store | 4 | Every grid-impacting command is recorded through `IAuditProvider`, synchronously, before it takes effect; audit records are append-only and are never edited or deleted | The history and event tables are the record (above). Today Serilog writes to the console only |
| Secrets in a managed vault (Key Vault) | 4 | Deployed connection strings and keys come from the vault | Environment variables and the git-ignored `.env` |
| Zero Trust device identity: every device and service proves a cryptographic identity, and network position never implies trust | Not scheduled (JWT in Phase 2 covers services, not devices) | MQTT clients authenticate; the broker stops allowing anonymous clients | The development broker allows anonymous clients |
| Audit before the first grid-impacting command, and the Dispatch phases | Not scheduled: a pending roadmap change (`PHASE_1_PLAN.md`, "Audit module timing and dispatch phases") | The Audit module exists before any code sends a command to a device | No code sends a command to a device |
