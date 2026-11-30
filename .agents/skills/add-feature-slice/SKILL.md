---
name: add-feature-slice
description: Add one feature to a backend module in src/Rva.Backend - its contract method or endpoint, handler, Result and error codes, HTTP mapping, as-of reads or a UnitOfWork write, DI and route wiring, unit and integration tests, and the module-contracts.md rows - from the plan's error-handling contract and test catalogue. Use when a plan part adds a read or a write to an existing module (GridTopology, or one the scaffolder created). Never invents public surface the plan does not name.
---

# add-feature-slice

The steps for adding one feature to a module, in order. How each piece works is `.ai/rules/module-conventions.md`, and the layout is `.ai/rules/csharp-monolith.md` section 4; this skill applies both and does not repeat them. Read the conventions rule first. The module must already exist: GridTopology, or one created with `csharp-module-scaffolder` (`.agents/skills/csharp-module-scaffolder/SKILL.md`); a new table or column the feature needs comes first, through `schema-change` (`.agents/skills/schema-change/SKILL.md`).

GridTopology (`src/Rva.Backend/Modules/Rva.Modules.GridTopology`) is the reference. Pick the feature closest to yours and copy its shape:

| Kind of feature | Reference (`Features/...`) | Tests |
|---|---|---|
| Read, contract and endpoint | `GetAsset/` | `Integration.Tests/Features/GetAssetTests.cs` |
| Read, contract only | `ResolveNode/` | `Integration.Tests/Features/ResolveNodeTests.cs` |
| Read, endpoint only, with an option | `GetSubstationTree/` (`GridTopology:MaxSubstationTreeSize`) | `Integration.Tests/Features/SubstationTreeTests.cs` |
| Paged read | `GetAssetsBySubstation/` | `Integration.Tests/Features/AssetsBySubstationTests.cs`, `Tests/Features/ReadArgumentTests.cs` |
| Write, endpoint with a request body | `RecordGridStateEvent/` | `Integration.Tests/Features/RecordGridStateEventTests.cs`, `RecordGridStateEventInputTests.cs` |

In this file, `src/` paths under `Features/`, `Http/`, `Persistence/`, or a root file name are relative to `src/Rva.Backend/Modules/Rva.Modules.<Area>/`, and `Tests/` and `Integration.Tests/` mean `tests/Rva.Modules.<Area>.Tests/` and `tests/Rva.Modules.<Area>.Integration.Tests/`.

## Inputs

Everything below comes from the step's plan; the skill never invents it:

* the feature's name and callers: a contract method other modules call, an endpoint external clients call, or both;
* its signature or route, request and response shape, and the snapshot it returns;
* its error-handling contract: each expected failure (EF) with its `ErrorKind` and error code, and each unexpected failure (UF) the plan lists;
* its test IDs and acceptance criteria (for example `C-01`..`C-23` for `p1-s01c` in the GridTopology plan).

A contract method, snapshot, integration event, error code, or route the plan does not name is new public surface: stop and report it, and list it under "Additions for review" (`.ai/rules/agent-workflow.md`, "Review items"). Every changed `.Contracts` file is named in the pull request's "Review items", which the contract change check requires.

## In a step with a test spec

The work splits between the two agents (`.ai/rules/agent-workflow.md`, "Test spec steps"):

* **Test author:** step 2 (the contract members and error codes as stubs), the stubs of steps 3 and 4 that the tests call, the step 5 wiring the tests need to reach them, and step 6's tests. Every stub throws `NotImplementedException`.
* **Implementer:** steps 3 to 5 for real, step 7, and step 8. The reviewed tests are never changed; the `harness / test-spec` check fails if a line of them is. Add unit tests for internals the implementer creates, alongside the reviewed ones.

## 1. Name and shape

* `<Feature>` is a verb and a noun in PascalCase, the name the plan uses: `GetAsset`, `ResolveNode`, `RecordGridStateEvent`. It names the folder, the handler, the endpoint, and the route's `WithName`.
* Decide which of steps 2 to 4 apply: a contract method (step 2), an endpoint (step 4), or both. A read and a write differ only in step 3.
* If this is the module's first feature, read "The first feature in a module" at the end first.

## 2. Contracts (public surface)

In `src/Rva.Backend/Modules/Rva.Modules.<Area>.Contracts/`:

* **The contract method** on `I<Area>Queries` (example `GetAssetAsync` in `IGridTopologyQueries.cs`): `Task<Result<T>>`, a `DateTimeOffset? asOf` for any versioned data (conventions section 6), and a `CancellationToken` last. Its doc comment names the expected failures by error code.
* **Snapshots** in `Snapshots/`: immutable records of shared-kernel types (`AssetId`, `Kilowatts`), never entities (`docs/architecture/module-contracts.md`, "What goes in a `.Contracts` project").
* **Error codes** in `<Area>Errors.cs`, in the form of conventions section 2, with a doc comment that starts with the kind (`/// <summary>NotFound: ...</summary>`). Reuse a code the module has when the plan says to (`AssetNotFound` serves `GetAsset`, `GetConstraintPath`, and `GetGridState`); add one only when the plan names it.

## 3. Handler

`Features/<Feature>/<Feature>Handler.cs`: an `internal sealed class` with a primary constructor taking what it uses (the module's `DbContext`, `TimeProvider`, `UnitOfWork`, a shared reader), and one `HandleAsync` per input form returning `Result` or `Result<T>`. Expected failures are returned, never thrown (conventions section 1).

* **Doc comment:** the contract method (`<see cref="I<Area>Queries.<Method>Async"/>`) or route (`<c>GET /api/<route>/...</c>`) it serves, and the plan decisions it carries out. When it checks several things, a `<remarks>` list gives the order and each check's error code (`RecordGridStateEventHandler`).
* **Order:** check the arguments before any database call (shape, range, known codes, Validation); then `asOf` (`AsOf.CheckNotInFutureAsync`, conventions section 5); then read. The checks that need no database get unit tests in step 6.
* **A read** (`GetAssetHandler`, `ResolveNodeHandler`): `AsNoTracking`, through the module's as-of read helpers when the data is versioned, never through `UnitOfWork` (conventions section 6). A missing row is NotFound, with a message that names the code and, for an as-of read, the time (`AsOf.Format`). A read several features share goes in `Features/Reads/` (`AssetReader`); one this feature alone uses stays in its folder.
  * Pending (X5, X6, X7): the database-clock recheck of `asOf`, one REPEATABLE READ transaction for a multi-statement current read, and a cursor that pins the version. Follow the reference in GridTopology; in a new module's design, ask before copying them (conventions sections 5 and 6).
* **A write** (`RecordGridStateEventHandler`): validate the whole request first, with nothing sent to the database; check the change reason (1 to `UnitOfWork.MaxChangeReasonLength` characters, `ChangeReasonInvalid`) before the transaction starts; then do every read and write inside one `unitOfWork.ExecuteAsync(reason, ...)`, returning a Rule failure from inside it when a referenced row does not exist. A database rejection the domain cannot rule out in advance (a raced duplicate code is a Conflict) gets its SQLSTATE and constraint name added to `Persistence/DatabaseErrorClassifier.cs`, which `UnitOfWork` applies to every save; any other database error stays an exception (conventions section 4). An event or audit table is append-only: add rows, never update or delete them.
* **An integration event** (an outbox row written in the same `UnitOfWork` transaction) has no reference yet: no GridTopology feature writes one. The plan must name the event and its contract record; stop and ask if it does not.
* **Time** comes from the injected `TimeProvider` (conventions section 5).

## 4. Endpoint (if the feature has a route)

`Features/<Feature>/<Feature>Endpoint.cs`, an `internal static class` (`GetAssetEndpoint`):

* `public static void Map(IEndpointRouteBuilder group) => group.MapGet("/<resource>/{code}", HandleAsync).WithName("<Feature>");`. The route names things by natural code, not surrogate id (conventions section 9).
* `HandleAsync` takes the route values, a `string? asOf`, the handler, and the `CancellationToken`. It parses `asOf` with `AsOf.Parse` and returns `at.Error.ToProblem()` on failure, then calls the handler. A read returns `Results<Ok<<Feature>Response>, ProblemHttpResult>`; a write returns `IResult` (`TypedResults.Created()` with no body in `RecordGridStateEventEndpoint`). Every failure is `error.ToProblem()` from `Http/ResultHttpMapping.cs` (conventions section 3).
* **Response and request types** are feature-local `internal sealed record`s (`csharp-monolith.md` section 4). A response the endpoint maps from a contract snapshot goes in the endpoint file, below the endpoint class, with a static `From(<Snapshot>)` that turns shared units into plain numbers (`GetAssetResponse` in `GetAssetEndpoint.cs`). A response the handler builds itself, in an endpoint-only feature with no snapshot, goes in `<Feature>Response.cs` (`GetSubstationTree/SubstationTreeResponse.cs`); a request body in `<Feature>Request.cs` with nullable members, so a missing field is the handler's Validation error rather than a binding failure (`RecordGridStateEventRequest`). A response shape several endpoints share goes in `Http/` (`Http/GeoJson.cs`).
* An error that must not map by its kind gets its exception in `ResultHttpMapping.StatusCodeOf(Error)`, with the reason, and a unit test in `Tests/Http/ResultHttpMappingTests.cs`. Pending (X4): GridTopology's one exception, `ConstraintPathIncomplete` to 500; do not add another without asking.

## 5. Wiring

Add each that applies, next to the existing lines of the same kind:

* `<Area>Module.cs`, `Add<Area>Module`: `services.AddScoped<<Feature>Handler>();` with the other handlers, and a shared reader's registration if this feature adds one.
* `<Area>Module.cs`, `Map<Area>Endpoints`: `<Feature>Endpoint.Map(group);`.
* `<Area>Queries.cs`: a constructor parameter for the handler, and the contract method delegating to it in one line (conventions section 9).
* A new setting: a property on `<Area>Options` with its default or its required check in `<Area>OptionsValidator`, and a case in `Tests/Persistence/<Area>OptionsTests.cs` (create it if the module has none) (conventions section 7; `GridTopologyOptions.MaxSubstationTreeSize`).

## 6. Tests

Each test ID from the plan gets at least one test, and each test class's `<summary>` lists the IDs it covers and what it reaches (`/// <summary>C-13, C-25: <see cref="IGridTopologyQueries.ResolveNodeAsync"/> on fixtures A-D.</summary>`). Rules for test code: `.ai/rules/testing.md`. Names are sentences with underscores (`An_unknown_asset_is_not_found`).

* **Integration** (`Integration.Tests/Features/<Feature>Tests.cs`, real PostgreSQL): a contract method is called as another module would, through `ReadContext.QueryAsync` in a new scope; an endpoint through the host factory's client. Cover the success cases, every EF row (kind and code asserted together: `Assert.Equal((ErrorKind.NotFound, <Area>Errors.X), (result.Error.Kind, result.Error.Code))`), as-of before and after a change, and an `asOf` before the row existed. Every endpoint failure is checked with `ProblemAssertions.AssertSanitizedProblemAsync(response, status, code)`, which also checks nothing internal leaked. Pending (X12): that helper strips the module's own error codes before its leak scan; keep it as it is.
* **Unexpected failures** the plan lists for the feature go in `Integration.Tests/Hosting/UnexpectedFailureTests.cs`, using the fault interceptors in `Infrastructure/FaultInjection/`.
* **Unit** (`Tests/Features/`, no Docker): the argument checks of step 3 that run before the database (`ReadArgumentTests.cs`), and any pure domain logic in `Tests/Domain/`.
* Fixture data the feature needs: the shared fixtures (`infrastructure/postgres/tests/fixtures/`) only reference schema that exists; data for a new table goes in the test (`.agents/agents/test-author.md`, "What you may change").

## 7. Docs and plan

In the same pull request:

* `docs/architecture/module-contracts.md`: a row in the module's contract table (method, returns, expected failures) and, for an endpoint, in its endpoints table (route, what it returns, each failure's code and status).
* The plan's traceability and part status (`agent-workflow.md`, "Plan Status Tracking").
* Any other diagram in `docs/architecture/` the feature changes.

## 8. Verify and the pull request

Run `.agents/skills/verify/scripts/select-checks.py --worktree` and every check it selects (`.agents/skills/verify/SKILL.md`); a change under `src/Rva.Backend/` or `tests/` selects the .NET build and every .NET test project, including the architecture tests. Before opening the pull request, confirm:

1. Each of the plan's test IDs for the feature maps to a passing test, and no other test changed result.
2. "Review items" names every changed `.Contracts` file, and "Additions for review" names any public surface the plan did not.
3. No response or log message from the feature contains exception text, SQL, or a connection string (conventions section 3).

## The first feature in a module

The scaffolder leaves three things to the first feature. Add each before step 2:

* **`I<Area>Queries` and `<Area>Queries.cs`**, if the feature has a contract method: the interface in the Contracts project root, its implementation `internal sealed` in the module root, and `services.AddScoped<I<Area>Queries, <Area>Queries>();` after the handlers. The interface is public surface (Inputs).
* **The route group**, if it has an endpoint: the scaffolder's `Map<Area>Endpoints` calls `endpoints.MapGroup("/api/<route>")` and discards it; change it to `var group = endpoints.MapGroup("/api/<route>");` and map the endpoint on `group`.
* **The integration harness**, for tests against a real database: copy from `tests/Rva.Modules.GridTopology.Integration.Tests/` `Infrastructure/PostgresContainerFixture.cs`, `TestDatabase.cs`, `RepositoryPaths.cs`, `ModuleServices.cs`, `ReadContext.cs`, `LogCapture.cs`, `StartGate.cs`, and `TopologyHostFactory.cs` (as `<Area>HostFactory.cs`), and `Hosting/ProblemAssertions.cs`, renaming the namespaces. In each copy, keep only what the feature's tests use: `ModuleServices` binds `<Area>`'s required settings and calls `Add<Area>Module`; the host factory supplies every setting the host requires; `ReadContext` keeps the lookups this module's tables need; `ProblemAssertions` forbids `<schema>.`. Pending (X12): stripping `<Area>.` from the body before the leak scan, as GridTopology does, is needed when `<schema>` is `<Area>` in lower case (the scan ignores case), but copying it is a review item: list it under "Additions for review". `TestEndpoints.cs` and `FaultInjection/` are copied when an unexpected-failure test needs them.
