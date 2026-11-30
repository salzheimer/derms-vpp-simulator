---
name: csharp-module-scaffolder
description: Scaffold a backend module (Rva.Modules.<Area> and Rva.Modules.<Area>.Contracts) in src/Rva.Backend with the infrastructure GridTopology has - options, error codes, DbContext, UnitOfWork and change context, error classifier, readiness check, outbox, HTTP mapping - its schema and outbox table, both test projects, and the host, solution, and architecture-test wiring. Also fills in an existing skeleton module (Simulation, Telemetry). Adds no features.
---

# C# Module Scaffolder

Creates a module that builds, passes the architecture tests, and starts in the host, with no features yet. Features are added one at a time afterwards, with `add-feature-slice` (`.agents/skills/add-feature-slice/SKILL.md`). The layout is `.ai/rules/csharp-monolith.md` section 4, and how each piece works is `.ai/rules/module-conventions.md`; this skill applies both and does not repeat them. GridTopology (`src/Rva.Backend/Modules/Rva.Modules.GridTopology`) is the reference: where a step says "copy", copy that file and make only the changes listed.

## Names

Decide these first and use them everywhere:

| Placeholder | Form | Example |
|---|---|---|
| `<Area>` | PascalCase, one word | `Dispatch` |
| `<schema>` | the module's PostgreSQL schema, lowercase | `dispatch` |
| `<route>` | the URL segment under `/api/` | `dispatch` |
| `<n>` | the module's system actor number: one more than the highest in use (`grep -rn '019a3c00-0000-7000-8000-' src/`) | `000000000002` |

In a copied file, replace `GridTopology` with `<Area>` and `topology` with `<schema>` only where these steps say.

## 1. Existing projects

Check whether `src/Rva.Backend/Modules/Rva.Modules.<Area>` already exists. The Simulation and Telemetry skeletons do: each has a csproj and an empty `<Area>Module.cs`, and both are already referenced by `Rva.Host.csproj`, `VppAggregator.slnx`, and `Rva.ArchitectureTests.csproj`. For an existing module, every step below that adds a file or a reference first checks it is not already there; replace the empty `<Area>Module.cs` with step 4's version.

## 2. Schema and outbox table (DDL)

Follow the `schema-change` skill (`.agents/skills/schema-change/SKILL.md`). Skip this step if `<schema>` already exists in `infrastructure/postgres/core/rva_core_init.sql` with an `outbox_messages` table (Simulation has one).

* Add `CREATE SCHEMA IF NOT EXISTS <schema>;` after the other `CREATE SCHEMA` lines.
* Add a `<schema>` section after the last module's section and before the self-check (search `-- self-check:`), headed like the others (`-- <schema>: outbox for integration events` between two `-- ====` lines), with `<schema>.outbox_messages`: copy the `CREATE TABLE IF NOT EXISTS simulation.outbox_messages` block, its comments, and its index, replacing `simulation` with `<schema>` (the index becomes `ix_<schema>_outbox_unpublished`, and the `event_type` comment's example becomes an event of this module or `ex. <Area>Changed`).
* In the self-check (search `-- self-check:`), add `'<schema>'` to both `n.nspname IN ('topology', 'simulation')` lists, so its comments are enforced.
* In `docs/architecture/data-model.md`, add a `## \`<schema>\` schema (<Area> module)` section just before `## References between modules`, holding a `mermaid` `erDiagram` block with the `outbox_messages` entity copied from the `simulation` section (its `event_type` example becomes this module's).
* The outbox table has no pgTAP scenario of its own (neither has Simulation's); the lint and the self-check cover it. Run `infrastructure/postgres/tests/run_tests.sh` (Docker).

The readiness check (step 4) reads this table, so the schema must exist before the module is registered in the host.

## 3. Contracts project

`src/Rva.Backend/Modules/Rva.Modules.<Area>.Contracts/`:

* `Rva.Modules.<Area>.Contracts.csproj`: copy `Rva.Modules.GridTopology.Contracts.csproj` and change the comment's module name.
* `<Area>Errors.cs`: only the two codes the scaffold uses (step 4's `UnitOfWork` and classifier):

  ```csharp
  namespace Rva.Modules.<Area>.Contracts;

  /// <summary>
  /// Error codes the <Area> module returns in <c>Error.Code</c> and in the <c>code</c> member of its problem+json
  /// responses. Stable: callers match on them.
  /// </summary>
  public static class <Area>Errors
  {
      /// <summary>Conflict: the row changed since it was read (optimistic concurrency); re-read and retry.</summary>
      public const string ConcurrentChange = "<Area>.ConcurrentChange";

      /// <summary>Validation: a change needs a reason of 1 to 255 characters for the history and event tables.</summary>
      public const string ChangeReasonInvalid = "<Area>.ChangeReasonInvalid";
  }
  ```

Do not add `I<Area>Queries`, snapshots, or events here: they are public surface, added with the first feature that the plan names (`agent-workflow.md`, "Review items"; in a test spec step, the test author stubs them). The two error codes above are public surface too: the pull request names `<Area>Errors.cs` under "Review items", which the contract change check requires for every changed `.Contracts` file.

## 4. Module project

`src/Rva.Backend/Modules/Rva.Modules.<Area>/`. Everything is `internal` except `<Area>Module`.

* **`Rva.Modules.<Area>.csproj`:** copy `Rva.Modules.GridTopology.csproj`. Change the comments' module name; remove the `Npgsql.EntityFrameworkCore.PostgreSQL.NetTopologySuite` package and its comment's plan reference; change both `InternalsVisibleTo` names and the `.Contracts` reference to `<Area>`. Add a `.Contracts` reference for each other module the plan says this one calls.
* **`<Area>Options.cs`:** a section with no settings yet, and its validator. Add a setting only with a default; a required setting fails every host started without it, including other modules' tests.

  ```csharp
  using Microsoft.Extensions.Options;

  namespace Rva.Modules.<Area>;

  /// <summary>The <c><Area></c> configuration section.</summary>
  internal sealed class <Area>Options
  {
      public const string SectionName = "<Area>";
  }

  /// <summary>Fails startup, naming the key, when a setting is invalid.</summary>
  internal sealed class <Area>OptionsValidator : IValidateOptions<<Area>Options>
  {
      public ValidateOptionsResult Validate(string? name, <Area>Options options) => ValidateOptionsResult.Success;
  }
  ```

* **`Persistence/<Area>DbContext.cs`:** copy `GridTopologyDbContext.cs`, then: rename the class; in its doc comment, change the module and schema names and delete "(D6)" (a GridTopology plan decision); set `Schema` to `"<schema>"`; keep only the `OutboxMessages` `DbSet`; in `Configure`, call `.UseNpgsql(connectionString)` without the NetTopologySuite argument; delete the whole `ConfigureConventions` method; in `EnsureSaveAllowed`, change the message's module name. Keep the usings the remaining code needs (`Microsoft.EntityFrameworkCore`, `Microsoft.EntityFrameworkCore.Diagnostics`, `Microsoft.Extensions.Logging`, the `Outbox` namespace).
* **`Persistence/UnitOfWork.cs`:** copy, and change the namespace, the `.Contracts` `using`, `GridTopologyDbContext`, `GridTopologyErrors`, the module name in the class doc comment ("The only way GridTopology saves changes") and in the two log messages, and delete ", D17" from the class doc comment.
* **`Persistence/ChangeContext.cs`:** copy, and change the namespace, the doc comment's module name ("identifies the GridTopology module"), and `SystemActor.Id` to `019a3c00-0000-7000-8000-<n>`; delete the GridTopology plan references " (D17, risk R1)" and " (D17)" from the doc comments.
* **`Persistence/ChangeContextInterceptor.cs`:** copy, and change the namespace.
* **`Persistence/DatabaseErrorClassifier.cs`:** copy, then change the namespace; remove the two constraint constants (with the first one's doc comment) and both constraint arms of the switch, keeping `_ => null`; in the class doc comment, make the expected races "a concurrent change" only, deleting "two registrations of one code, and the database clock disagreeing with the app clock (Q2)"; change `GridTopologyErrors` and its `using` to `<Area>Errors`. A module adds an arm only for a race the domain cannot rule out (`module-conventions.md` section 4).
* **`Persistence/Outbox/OutboxMessage.cs`:** copy, and change the namespace, the doc comment's table to `<schema>.outbox_messages`, and remove its sentence about `p1-s01e` and `p1-s01f`. In `EventType`'s doc comment, change the example to `<Area>Changed.v1` and delete " (D19)".
* **`Persistence/Configurations/OutboxMessageConfiguration.cs`:** the `OutboxMessageConfiguration` class from GridTopology's `Persistence/Configurations/EventConfigurations.cs`, alone in its file, with the usings `Microsoft.EntityFrameworkCore`, `Microsoft.EntityFrameworkCore.Metadata.Builders`, and this module's `Persistence.Outbox`, and the namespace `Rva.Modules.<Area>.Persistence.Configurations`.
* **`Persistence/Configurations/MappingExtensions.cs`:** copy (the outbox configuration uses its `SetByDatabase`), then change the namespace; delete `IsSystemVersioned` with its doc comment, the `CreatedAt` and `SysPeriod` constants, and `using NpgsqlTypes;`; and delete the sentence "Covers created_at, sys_period, grid_node_id, recorded_at." Keep `SetByDatabase` and `HasRowVersion`.
* **`Persistence/ReadinessCheck.cs`:** the database is reachable and the module's outbox table exists.

  ```csharp
  using Microsoft.EntityFrameworkCore;
  using Microsoft.Extensions.Diagnostics.HealthChecks;
  using Microsoft.Extensions.DependencyInjection;

  namespace Rva.Modules.<Area>.Persistence;

  /// <summary>
  /// Readiness (tag "ready"): rva_core is reachable and the <schema> schema has its outbox table. Reads the database on
  /// every check. The description never carries exception text, which can hold connection details.
  /// </summary>
  internal sealed class ReadinessCheck(IServiceScopeFactory scopeFactory) : IHealthCheck
  {
      public const string Name = "<schema>";

      public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
      {
          try
          {
              await using var scope = scopeFactory.CreateAsyncScope();
              var db = scope.ServiceProvider.GetRequiredService<<Area>DbContext>();
              await db.OutboxMessages.AsNoTracking().AnyAsync(cancellationToken);
          }
          catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
          {
              return new HealthCheckResult(context.Registration.FailureStatus, "rva_core is unreachable, or the <schema> schema is missing.", ex);
          }

          return HealthCheckResult.Healthy("rva_core is reachable and the <schema> schema is present.");
      }
  }
  ```

  A module with lookup tables also checks their codes, as GridTopology's `ReadinessCheck` does with its `LookupCatalog`.
* **`Http/ResultHttpMapping.cs`:** copy, then change the namespace; delete the `StatusCodeOf(Error error)` overload and its doc comment; in `ToProblem`, use `StatusCodeOf(error.Kind)`; remove the `using` of the `.Contracts` namespace if nothing else uses it.
* **`<Area>Module.cs`:**

  ```csharp
  using Microsoft.AspNetCore.Builder;
  using Microsoft.AspNetCore.Routing;
  using Microsoft.Extensions.Configuration;
  using Microsoft.Extensions.DependencyInjection;
  using Microsoft.Extensions.DependencyInjection.Extensions;
  using Microsoft.Extensions.Options;
  using Rva.Modules.<Area>.Persistence;

  namespace Rva.Modules.<Area>;

  /// <summary>
  /// The <Area> module's only public type: Rva.Host calls these to register the module's services and endpoints.
  /// </summary>
  public static class <Area>Module
  {
      /// <summary>
      /// Registers the module. Nothing here opens a database connection, so the host starts without one; the readiness
      /// check reports it instead.
      /// </summary>
      public static IServiceCollection Add<Area>Module(this IServiceCollection services, IConfiguration configuration)
      {
          services.AddOptions<<Area>Options>().Bind(configuration.GetSection(<Area>Options.SectionName)).ValidateOnStart();
          services.AddSingleton<IValidateOptions<<Area>Options>, <Area>OptionsValidator>();
          services.AddScoped<ChangeContextAccessor>();
          services.AddScoped<ChangeContextInterceptor>();
          // The connection string is read when a context is created, after the host has validated it.
          services.AddDbContext<<Area>DbContext>((provider, options) =>
              <Area>DbContext.Configure(options, configuration.GetConnectionString("Core") ?? "")
                  .AddInterceptors(provider.GetRequiredService<ChangeContextInterceptor>()));
          services.AddScoped<UnitOfWork>();
          services.TryAddSingleton(TimeProvider.System);
          services.AddHealthChecks().AddCheck<ReadinessCheck>(ReadinessCheck.Name, tags: [ReadinessTag], timeout: TimeSpan.FromSeconds(5));
          return services;
      }

      /// <summary>Maps the module's routes under <c>/api/<route></c>. External callers name things by natural code.</summary>
      public static IEndpointRouteBuilder Map<Area>Endpoints(this IEndpointRouteBuilder endpoints)
      {
          endpoints.MapGroup("/api/<route>");
          return endpoints;
      }

      /// <summary>Health check tag the host serves at /health/ready.</summary>
      private const string ReadinessTag = "ready";
  }
  ```

`Features/` and `Domain/` start empty (git keeps no empty folder); the first feature creates them.

## 5. Host, solution, and architecture tests

Add each item that is not already there:

* `src/Rva.Backend/Rva.Host/Rva.Host.csproj`: `ProjectReference`s to `..\Modules\Rva.Modules.<Area>.Contracts\Rva.Modules.<Area>.Contracts.csproj` and `..\Modules\Rva.Modules.<Area>\Rva.Modules.<Area>.csproj`, and `<InternalsVisibleTo Include="Rva.Modules.<Area>.Integration.Tests" />` (its endpoint tests start the host through `Program`).
* `src/Rva.Backend/Rva.Host/Program.cs`: `using Rva.Modules.<Area>;`, `.Add<Area>Module(builder.Configuration)` in the module chain, and `app.Map<Area>Endpoints();` after the other `Map…Endpoints` calls.
* `tests/Rva.ArchitectureTests/Rva.ArchitectureTests.csproj`: in the "Every backend project" item group, exactly
  `<ProjectReference Include="..\..\src\Rva.Backend\Modules\Rva.Modules.<Area>\Rva.Modules.<Area>.csproj" />` and
  `<ProjectReference Include="..\..\src\Rva.Backend\Modules\Rva.Modules.<Area>.Contracts\Rva.Modules.<Area>.Contracts.csproj" />`.
  `Architecture_tests_reference_every_backend_project` fails without them.
* `VppAggregator.slnx`: both module projects in the `/src/Rva.Backend/Modules/` folder and both test projects (step 6) in `/tests/`. `Solution_includes_every_project` fails without them.

## 6. Test projects

Two per module (`.ai/rules/testing.md`; GridTopology plan, D3). Each needs at least one test: an assembly that runs none fails the run (`.agents/skills/verify/SKILL.md`).

* **`tests/Rva.Modules.<Area>.Tests/`** (unit, no Docker): copy `tests/Rva.Modules.GridTopology.Tests/Rva.Modules.GridTopology.Tests.csproj` as `Rva.Modules.<Area>.Tests.csproj`, changing the module reference and the comment's module name. Add `Http/ResultHttpMappingTests.cs`:

  ```csharp
  using Microsoft.AspNetCore.Http;
  using Rva.Modules.<Area>.Http;
  using Rva.SharedKernel.Results;

  namespace Rva.Modules.<Area>.Tests.Http;

  public class ResultHttpMappingTests
  {
      [Theory]
      [InlineData(ErrorKind.Validation, StatusCodes.Status400BadRequest)]
      [InlineData(ErrorKind.NotFound, StatusCodes.Status404NotFound)]
      [InlineData(ErrorKind.Conflict, StatusCodes.Status409Conflict)]
      [InlineData(ErrorKind.Rule, StatusCodes.Status422UnprocessableEntity)]
      public void Each_error_kind_maps_to_its_status(ErrorKind kind, int status) =>
          Assert.Equal(status, ResultHttpMapping.StatusCodeOf(kind));
  }
  ```

  The ASP.NET Core types come through the module reference, as in GridTopology's unit tests.
* **`tests/Rva.Modules.<Area>.Integration.Tests/`** (real PostgreSQL, the host in memory): copy `tests/Rva.Modules.GridTopology.Integration.Tests/Rva.Modules.GridTopology.Integration.Tests.csproj` as `Rva.Modules.<Area>.Integration.Tests.csproj`, changing the module reference and the comment's module name. Add `Persistence/ReadinessCheckTests.cs`, which needs no Docker:

  ```csharp
  using Microsoft.Extensions.Configuration;
  using Microsoft.Extensions.DependencyInjection;
  using Microsoft.Extensions.Diagnostics.HealthChecks;
  using Rva.Modules.<Area>.Persistence;

  namespace Rva.Modules.<Area>.Integration.Tests.Persistence;

  public class ReadinessCheckTests
  {
      [Fact]
      public async Task Readiness_is_unhealthy_without_a_database_and_names_no_internals()
      {
          var configuration = new ConfigurationBuilder()
              .AddInMemoryCollection(new Dictionary<string, string?>
              {
                  ["ConnectionStrings:Core"] = "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=1",
              })
              .Build();
          var services = new ServiceCollection().AddLogging().Add<Area>Module(configuration).BuildServiceProvider();
          var check = new ReadinessCheck(services.GetRequiredService<IServiceScopeFactory>());
          var registration = new HealthCheckRegistration(ReadinessCheck.Name, check, HealthStatus.Unhealthy, ["ready"]);

          var result = await check.CheckHealthAsync(new HealthCheckContext { Registration = registration }, TestContext.Current.CancellationToken);

          Assert.Equal(HealthStatus.Unhealthy, result.Status);
          Assert.DoesNotContain("Password", result.Description, StringComparison.OrdinalIgnoreCase);
      }
  }
  ```

  Tests against a real database copy GridTopology's `Infrastructure/` harness when the first feature needs them.

Both projects use only the approved test packages (`testing.md`); the architecture tests check it.

## 7. Verify

Run the commands in `.agents/skills/verify/SKILL.md` (in a Claude Code sandbox, the build needs `-m:1 -p:UseSharedCompilation=false`, or the sandbox disabled):

* `dotnet build VppAggregator.slnx` with no warnings;
* the architecture tests, `Rva.Host.Tests`, and both new test projects;
* `infrastructure/postgres/tests/run_tests.sh` when step 2 changed the DDL, and the GridTopology integration tests, since a new readiness check is part of every host's `/health/ready`.

The pull request lists the new `.Contracts` files under "Review items" (step 3).
