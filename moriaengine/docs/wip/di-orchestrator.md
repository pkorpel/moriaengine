# DI experiment: how the orchestrator works

A draft. It describes the prototype in [`GameCore/DIExperiment/`](../../GameCore/DIExperiment/README.md),
which production startup doesn't use yet. The broad ideas are in that README; this page covers the details.
Example settings classes and services, and a runtime-style demonstrator test, are in
[`Tests/DIExperiment/Examples/`](../../Tests/DIExperiment/Examples/).

## Parts

| Type | Job |
|---|---|
| `CoreServiceOrchestrator` | The host. It runs the startup phases once, owns the started services and disposes them. |
| `LoggerBootstrap` | Phase 0: reads the logger's settings and starts the logger. |
| `ServiceGraph` | Phase 1: decides which services start, in what order, and where each constructor argument comes from. |
| `SettingsLoader` | Phase 2: reads and validates the planned settings, then saves the configuration once. |
| `IConfigStore` | Where settings come from: `SharpConfigStore` (INI) at runtime, `InMemoryConfigStore` in tests. |
| `StartupResult<TRoot>` | The outcome: `Running(root)`, `DefaultsWritten` or `Failed(errors)`. |

## Inputs

```csharp
var candidates = CoreServiceOrchestrator.Discover(typeof(LoggerService).Assembly);
using var host = new CoreServiceOrchestrator(candidates, externals);
var result = host.Start<ServerRoot>(store, allCandidates: true);
```

- **Candidates** are the service types that may be started. `Discover` scans the given assemblies for
  concrete, non-generic `ICoreService` classes. A test passes an explicit list instead.
- **Externals** are ready-made objects, typically test doubles. An external satisfies a dependency in place
  of a candidate: it is used as is, nothing behind it is planned, and the host never disposes it. An
  external `ILogger` is different: it becomes the output sink of the host's own `LoggerService`. More than
  one external logger is an `ArgumentException`.
- **The root** (`TRoot`) is a plain class or record whose constructor names what the caller needs. It must
  not itself be a service, and the host doesn't own it.
- **`allCandidates`** has no default. The runtime-style demonstrator passes `true` and starts every candidate.
  Production startup does not use this prototype yet. A test passes
  `false` and starts only what the root needs, directly or indirectly; other candidates are never inspected,
  so a broken one doesn't affect the test.

## Phase 0: the logger

`LoggerService` is always there and is never planned as a candidate. It is constructed with emergency
settings (console only, no file) before anything is read. `LoggerBootstrap` then:

1. loads the store, noting whether a configuration already existed;
2. reads and validates `LoggerConfiguration`;
3. starts the logger with those settings, or with the emergency settings if any of the above failed or the
   configured logger can't start (for example, an unwritable log directory).

A failure here is logged through the running logger and startup returns `Failed`. From here on, everything
reports through the logger.

## Phase 1: planning

`ServiceGraph.PlanFor` builds an `ActivationPlan`: the services in dependency order, and the root.
It walks constructors depth first, so every dependency comes before its consumer. With `allCandidates`, it
visits every candidate before the root.

Every type needs exactly one constructor (a record's generated copy constructor doesn't count). Each
constructor parameter is resolved by the first rule that matches:

| Parameter | Source |
|---|---|
| an `ICoreSettings` type | its settings object, read in phase 2 and shared by every consumer |
| any type the logger implements | the logger |
| a type one external matches | that external |
| `IEnumerable<T>` | the logger if it is a `T`, then every candidate that is a `T` |
| anything else | the one candidate that implements it |

Planning throws, and startup returns `Failed` without reading any service settings, when:

- a dependency has no source, including an `IEnumerable<T>` that would be empty;
- two externals or two candidates match a single dependency;
- there is a dependency cycle, including one through a collection;
- a type has more than one constructor, or the root is abstract or a service.

A single external is never added to a collection. To replace a whole collection, supply an external of the
`IEnumerable<T>` type itself. `PlanFor<TRoot>(allCandidates)` on the host returns the planned service types,
so a test can check what a root would start.

## Phase 2: settings

`SettingsLoader` reads every settings type in the plan from the store and calls `Validate()` on each. It
keeps going after an error, so all bad sections are reported in one pass. Missing keys are staged with the
class's property defaults.

- Any error: nothing is saved, and startup returns `Failed` with every error.
- No errors: the store is saved once. A failed save is also `Failed`.
- If there was no configuration before this start, the newly written defaults are for review: startup
  returns `DefaultsWritten` and no service is constructed. If the configuration existed and only gained new
  sections, startup continues.

## Phase 3: activation

For each planned service in order, the host:

1. constructs it with its settings, the logger, externals, collections and already-started services;
2. records it as owned, before calling `Init`, so it gets disposed even if `Init` fails;
3. calls `Init()`.

Last, it constructs the root and returns `Running(root)`. Each service is constructed once: every consumer,
and every interface or collection it is reached through, gets the same instance.

If a constructor or `Init` throws, the error is logged with its source (`Type.constructor` or `Type.Init`),
everything constructed so far is disposed, and startup returns `Failed`.

## Shutdown

Disposing the host disposes the owned services in reverse construction order, so every consumer goes
before its dependencies. A service that throws from `Dispose` is logged and the rest are still disposed. The
logger is disposed last, so it can report those failures. Externals and the root are not disposed. A host
can be started only once; disposing it twice does nothing the second time.

## Errors: results versus exceptions

Configuration problems come back as `StartupResult` values rather than exceptions. A `DefaultsWritten` stop
is normal, validation reports several errors at once, and by the time a result comes back every error has
been logged and everything started has been disposed. Each `StartupError` names its source.

Calling the host wrongly throws instead: a second `Start`, using it after `Dispose`, or two external
loggers. `PlanFor` on the host also throws, because it is a direct question about the plan; `Start` turns
the same planning errors into `Failed`.

## Tests

- **Components** are tested directly: `ServiceGraphTests` (planning rules), `SettingsLoaderTests`,
  `LoggerBootstrapTests`, `SharpConfigStoreTests` (file behaviour only), `LoggerServiceTests`,
  `MultiDataServiceTests`.
- **`CoreServiceOrchestratorTests`** cover what only the host does: phase order, startup results,
  ownership, rollback on failure and disposal.
- **`ServiceCompositionTests`** is the demonstrator, shaped like a future `Main`: real discovery, a real INI
  in a temporary directory and `allCandidates: true`.

## Migrated systems

`UoData/MultiDataService` is the first real system: a service with typed settings and an injected logger
that calls `MultiData.Init` and `MultiData.Clear`. `MultiData` still loads and holds the data, and the rest
of the engine keeps using `MultiData.GetByModel`.
