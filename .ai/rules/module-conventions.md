# Module Conventions (`src/Rva.Backend/Modules`)

How a backend module's code works inside the layout that `.ai/rules/csharp-monolith.md` sets. Every module follows these; GridTopology (`src/Rva.Backend/Modules/Rva.Modules.GridTopology`) is the reference implementation, and each section names the file that shows it. Where the reference was built differently from its plan and a human has not yet decided to keep it, the section says so and names the review item in `.ai/plans/P1_S01_GRID_TOPOLOGY_PLAN.md` ("Departures in `p1-s01c`, for review"). A pending item is not a convention yet: follow the reference, and do not copy it into a new module's design without asking.

Failures come in two kinds, written **EF** and **UF** in plans and test catalogues: an **expected failure** is a `Result` failure the caller can act on; an **unexpected failure** is an exception.

## 1. Results and error kinds

* **Expected failures return `Result` or `Result<T>` with an `Error`; they are never thrown.** Unexpected faults are exceptions, and an in-process contract caller receives the exception, not a `Result`. Types: `src/Rva.Backend/Rva.SharedKernel/Results/Error.cs` and `src/Rva.Backend/Rva.SharedKernel/Results/Result.cs`.
* **Each `ErrorKind` maps to one HTTP status at a module's endpoints:**

  | `ErrorKind` | HTTP | Used for |
  |---|---|---|
  | Validation | 400 | request shape, ranges, missing fields, times in the future |
  | NotFound | 404 | the resource in the route, or its version as of a time |
  | Conflict | 409 | duplicate code, illegal state transition, concurrent change |
  | Rule | 422 | a domain invariant broken by a reference in the request |

* **The mapping is module-local**, because a module cannot reference `Rva.Host`: `src/Rva.Backend/Modules/Rva.Modules.GridTopology/Http/ResultHttpMapping.cs`. An exception to the table is named in the mapping with its reason.
* **One exception (GridTopology, X4):** `GridTopology.ConstraintPathIncomplete` is a Rule error for contract callers, but an endpoint answers 500, not 422, because it means corrupt stored topology and is never the client's fault. A new `ErrorKind` for data-integrity faults is added only when a second module needs one.

## 2. Error codes

* **Every error code is `<Module>.<Code>`**, for example `GridTopology.AssetNotFound`, and is a `public const string` in a `<Area>Errors` class in the module's `.Contracts` project, with a doc comment that names its `ErrorKind`. Callers match on the code; the message is for people and may change. Example: `src/Rva.Backend/Modules/Rva.Modules.GridTopology.Contracts/GridTopologyErrors.cs`.
* Keep that exact form: the contract change check reports a constant as an error code only when its value is `<Module>.<Code>` (`.agents/skills/verify/SKILL.md`, "Harness checks").
* An error code is public surface. A new one needs a human's approval (`.ai/rules/agent-workflow.md`, "Review items").

## 3. Error responses

* **Every error response is RFC 9457 `application/problem+json`** with the error's `code` and a `traceId`. A module's endpoints return `error.ToProblem()` (`Http/ResultHttpMapping.cs`); the host adds the `traceId`, turns unhandled exceptions into 500, and transient database faults (unreachable, dropped connection, timeout) into 503: `src/Rva.Backend/Rva.Host/Errors/ProblemDetailsRegistration.cs`.
* **No response leaks internals:** no exception text, SQL, SQLSTATE, constraint name, stack trace, or connection string, in any environment but Development. A readiness or health description follows the same rule (section 8).
* **Logging:** an expected failure logs at Warning or below; an unexpected one is logged once at Error, with the exception; a caller's cancellation logs at Information.
* **A test's leak scan removes the module's own error-code prefix first** (`GridTopology.`), so an error code does not match its schema name (`topology.`); schema-qualified names such as `topology.assets` are still caught (X12).

## 4. Writes: `UnitOfWork` and the change context

* **`UnitOfWork` is the only path to `SaveChanges`.** It runs one command in one transaction that starts with the change context (`SET LOCAL rva.actor`, `rva.actor_type`, `rva.change_reason`, `csharp-monolith.md` section 9), saves, and commits, so a change is written with its history and outbox rows or not at all. A save outside it throws. Example: `src/Rva.Backend/Modules/Rva.Modules.GridTopology/Persistence/UnitOfWork.cs`, with `Persistence/ChangeContextInterceptor.cs`.
* **One transaction id per command.** Automatic savepoints are off, so every row a command writes (the change, its history, its outbox row) shares one `xmin`; a failure rolls back the whole transaction, so nothing needs a savepoint. When the work needs a value the database generates before it can write what depends on it (a new asset's identity key for its outbox event), it calls `UnitOfWork.SaveAsync`, which saves inside the running transaction and commits nothing; outside `ExecuteAsync` it throws (K22).
* **Every write carries a change reason**, checked before the transaction starts; the history tables hold 255 characters.
* **Database errors are classified, not guessed.** A module's `DatabaseErrorClassifier` names the few SQLSTATEs and constraints that are expected outcomes (a raced duplicate is Conflict). Any other constraint violation is unexpected: the database rejected something the domain accepted, which is a validation gap: `UnitOfWork` rethrows any class 23 or P0001 rejection not classified as expected as `DatabaseValidationGapException`, with the rejection inside, and does not log it; the host logs the one Error entry and answers 500. The wrapper's message names the SQLSTATE and constraint for the log only, so no response may carry an exception message (`security.md`). Examples: `Persistence/DatabaseErrorClassifier.cs`, `Persistence/DatabaseValidationGapException.cs` (K22).
* Until the Identity module exists (Phase 3), writes run as the system actor (GridTopology plan, D17).

## 5. Time

* **Read the time from an injected `TimeProvider`, never from `DateTime.UtcNow` or `DateTimeOffset.Now`**, so tests can set it. The module registers `TimeProvider.System` with `TryAddSingleton`, so a test host's replacement wins: `GridTopologyModule.cs`.
* **The database clock stamps stored times** (`clock_timestamp()`, `csharp-monolith.md` section 9). When a time a caller sends may have come from the database clock, compare it with the database clock before refusing it.
* **Times from callers are ISO 8601 with a UTC offset**; a time without one is rejected, not guessed. Example: `Features/Reads/AsOf.cs`.
* **A time ahead of the app clock is checked again against the database clock before it is refused**, in contract handlers as well as endpoints. The extra round trip happens only in that case (X5).

## 6. Reads: as-of and current

* **Every read of versioned data takes an optional `asOf`** (null = current; a future time is Validation). As-of reads go through the `<table>_as_of(timestamptz)` functions, never the history tables directly: `Persistence/AsOfReads.cs`, with the argument's parsing and checks in `Features/Reads/AsOf.cs`.
* Reads are `AsNoTracking` and never go through `UnitOfWork`.
* **A current read (`asOf` null) that takes several statements runs them in one REPEATABLE READ transaction**, so a commit between them cannot mix versions (`AsOfReads.cs`; X6). `p1-s01g`'s snapshot follows the same rule.
* **A paged read's cursor pins the version it read**, to the database clock on the first page when no `asOf` is given, so a listing taken while data changes is complete and has no duplicates (`Features/GetAssetsBySubstation/AssetPageCursor.cs`; X7).

## 7. Options

* **Each module binds one configuration section, `<Area>`, to an `<Area>Options` class, validated at startup** (`ValidateOnStart` with an `IValidateOptions<T>` validator). A missing or invalid setting fails startup with a message that names the full key (`<Area>:<Setting>`). Example: `src/Rva.Backend/Modules/Rva.Modules.GridTopology/GridTopologyOptions.cs`.
* An optional setting has a default in the options class; a required one has no default and fails validation when missing.

## 8. Startup and readiness

* **Registration opens no database connection**, so the host starts without a database; the connection string is read when a context is created (GridTopology plan, D16). Example: `AddGridTopologyModule` in `GridTopologyModule.cs`.
* **Each module adds one readiness check, tagged `ready`**, which the host serves at `/health/ready`. It reads the database on every check (never a cache) and reports what is missing, never exception text: `Persistence/ReadinessCheck.cs`.
* Lookup tables are read by code into a catalog on first use, not per request: `Persistence/LookupCatalog.cs` (GridTopology plan, D22).

## 9. Folders and endpoints

The folders are listed in `csharp-monolith.md` section 4. Within them:

* **One folder per feature** under `Features/`, holding its handler and, when it has one, its endpoint and request and response types. Handlers are called directly; there is no mediator library.
* **`Features/Reads/`** holds read helpers that several features share (for example the `asOf` argument). A helper one feature uses stays in that feature's folder.
* **Response types:** a response the endpoint maps from a contract snapshot goes in the endpoint file, below the endpoint class, with a static `From(<Snapshot>)` that turns shared units into plain numbers: `GetAssetResponse` in `Features/GetAsset/GetAssetEndpoint.cs`. A response the handler builds itself, in an endpoint-only feature with no snapshot, goes in `<Feature>Response.cs`: `Features/GetSubstationTree/SubstationTreeResponse.cs`.
* **Request types:** a request body is a record in `<Feature>Request.cs` whose members are all nullable, so a missing field reaches the handler and is a Validation error with the module's error code, not a binding failure without one: `Features/RecordGridStateEvent/RecordGridStateEventRequest.cs`.
* **`Http/`** holds the module's HTTP plumbing that is not one feature's: the `Result` to problem+json mapping, and shared response shapes (`Http/GeoJson.cs`).
* **Endpoints:** each feature's endpoint class has a static `Map(IEndpointRouteBuilder group)`, and `Map<Area>Endpoints` groups them under `/api/<area>`. External callers name things by natural code, not surrogate id. Example: `Features/GetAsset/GetAssetEndpoint.cs`.
* **`<Area>Queries.cs`** implements the module's contract interface, and each method delegates to its feature's handler: `GridTopologyQueries.cs`.

In this file, a path that starts with a module folder (`Http/`, `Features/`, `Persistence/`) or a root file name is relative to `src/Rva.Backend/Modules/Rva.Modules.GridTopology/`.
