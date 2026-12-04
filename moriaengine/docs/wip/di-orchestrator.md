# Service orchestration: how the orchestrator works

A draft. It describes the orchestrator in [`GameCore/Orchestration/`](../../GameCore/Orchestration/README.md),
which `Main` uses to start the core services. The broad ideas are in that README; this page covers the details.

## Parts

| Type | Job |
|---|---|
| `ServiceOrchestrator` | The host. It runs the startup phases once, loads and unloads scripts, owns the started services and disposes them. |
| `LoggerBootstrap` | Phase 0: reads the logger's settings and starts the logger service. |
| `ServiceGraph` | Phase 1: decides which services start, in what order, and where each constructor argument comes from. |
| `SettingsLoader` | Phase 2: reads or reuses the planned settings, validates them, then calls the store's `Save()` once. |
| `IConfigStore` | Where settings come from: `SharpConfigStore` (INI) at runtime, `InMemoryConfigStore` in tests. |
| `StartupResult<TRoot>` | The outcome of a start: `Running(root)`, `DefaultsWritten` or `Failed(errors)`. |
| `ScriptLoadResult<TRoot>` | The outcome of a script load: `Loaded(root)` or `Failed(errors)`. |

## Inputs

```csharp
var candidates = ServiceOrchestrator.DiscoverCore(typeof(LoggerService).Assembly);
var settings = ServiceOrchestrator.DiscoverSettings(typeof(LoggerService).Assembly);
using var host = new ServiceOrchestrator(candidates, settingsCandidates: settings, externals);
var result = host.Start<ServerRoot>(store, allCandidates: true);
```

- **Candidates** are the service types that may be started. `DiscoverCore` scans the given assemblies for
  concrete, non-generic `ICoreService` classes and ignores script services in them. A test passes an
  explicit list instead.
- **Settings candidates** are the settings types a full start loads even when no service needs them.
  `DiscoverSettings` scans the given assemblies for concrete, non-generic `ICoreSettings` classes. Anything
  else in the list is an `ArgumentException`. The argument should be named: an unnamed type array binds to
  the externals of the constructor without settings candidates.
- **Externals** are ready-made objects, typically test doubles. An external satisfies a dependency in place
  of a candidate: it is used as is, nothing behind it is planned, and the host never disposes it. An
  external `ILogger` is different: it becomes the output sink of the host's own `LoggerService`. More than
  one external logger is an `ArgumentException`.
- **Observer (optional):** One external `IOrchestrationObserver` can receive logger readiness and lifecycle
  notifications, with elapsed times and outcomes. `Main` uses it for progress logging; tests use it to record
  lifecycle order. Observer exceptions are logged without interrupting orchestration.
- **The root** (`TRoot`) is a plain class or record whose constructor names what the caller needs. It must
  not itself be a service, and the host doesn't own it.
- **`allCandidates`** has no default. `Main` passes `true` and starts every
  candidate, in the listed order where dependencies allow, and loads every settings candidate. A test passes
  `false` and starts only what the root needs, directly or indirectly; other candidates and the settings
  candidates are never inspected, so a broken one doesn't affect the test.

## Phase 0: the logger

The static `Logger` installs itself on first use and writes to the console. `LoggerService` is
always available to the orchestrator and is never planned as a candidate. `LoggerBootstrap`:

1. loads the store, noting whether a configuration already existed;
2. reads `LoggerConfiguration` and, if file logging is enabled, checks that the log destination is writable;
3. initializes the logger service, opening `CoreLogger`'s dated log file if enabled.

A settings or file-startup failure is reported through the static logger's console output and startup returns
`Failed`; no separate emergency configuration or retry path is used. From here on, everything reports through
the logger. Disposing the service stops file logging without changing console output.

## Phase 1: planning

`ServiceGraph.PlanFor` builds an `ActivationPlan`: the services in dependency order, and the root.
It walks constructors depth first, so every dependency comes before its consumer. With `allCandidates`, it
visits every candidate before the root.

Every type needs exactly one constructor (a record's generated copy constructor doesn't count). Each
constructor parameter is resolved by the first rule that matches:

| Parameter | Source |
|---|---|
| an `ICoreSettings` type | its settings object, shared by every consumer; logger settings are read in phase 0, the rest in phase 2 |
| any type the logger implements | the logger |
| a type one external matches | that external |
| `IEnumerable<T>` | the logger if it is a `T`, then every candidate that is a `T` |
| anything else | the one candidate that implements it |

Planning throws, and startup returns `Failed` without reading any service settings, when:

- a dependency has no source, including an `IEnumerable<T>` that would be empty;
- two externals or two candidates match a single dependency;
- there is a dependency cycle, including one through a collection;
- a type has more than one constructor, or the root is abstract or a service;
- a core service or the root needs an `IScriptService` type: core outlives every script load.

A single external is never added to a collection. To replace a whole collection, supply an external of the
`IEnumerable<T>` type itself. `PlanFor<TRoot>(allCandidates)` on the host returns the planned service types,
so a test can check what a root would start.

## Phase 2: settings

`SettingsLoader` reads the settings in the plan, and with `allCandidates` every settings candidate after them,
and calls `Validate()` on each. If the plan requests
`LoggerConfiguration`, it reuses the instance from phase 0. Its log path is validated only when file
logging is enabled. Other settings validate paths only when their features use those paths; reading an
unavailable resolved path throws. Validation continues after an error so all invalid settings in this
phase are reported together. Missing keys are staged with the class's property defaults.

- Any error: nothing is saved, and startup returns `Failed` with every error.
- No errors: `Save()` is called once; the INI store writes only if changes are staged. A failed save is also `Failed`.
- If there was no configuration before this start, the newly written defaults are for review: startup
  returns `DefaultsWritten` and no service is constructed. If the configuration existed and only gained new
  sections, startup continues.

The store is the only writer of `steamengine.ini`. `LegacyIniCompatibility` handles the old file
format: it keeps literal quotes and semicolons in values without adding quotes, as the `IniFile`
reader in AuxiliaryServer does, accepts legacy numeric and Boolean values, and normalizes
whitespace-separated assignments and `//` comments to `=` and `#` respectively. Core settings are
loaded at process startup; recompiling scripts doesn't reread the file or apply new settings. A new
INI uses `../uo-files` as its `mulPath` default; existing values are preserved.

Settings types belong to consumers, not to sections: the log, UO data, item drop, and world save
settings all contribute distinct keys to `[files]`. After loading and validating settings, the
orchestrator publishes them through `Conf<T>` before constructing services and removes them after
disposing those services. `Main` passes every settings type in GameCore as a settings candidate, so static
callers can read any of them through `Conf<T>`. The transitional `ProcessSettingsBootstrap` service seeds
the NPC activity and performance counters from their settings. Account auto-creation can change
in memory without modifying the INI. Clearing the world doesn't reapply the activity and performance
settings.

`Globals` keeps facade properties for the server name, privilege levels, autosave interval, and
account auto-creation because scripts and GM-facing code use them. It does not read the INI directly;
other static or legacy callers use `Conf<T>`, while new service consumers should use constructor
injection.

## Phase 3: activation

For each planned service in order, the host:

1. constructs it with its settings, the logger, externals, collections and already-started services;
2. records it as owned, before calling `Init`, so it is disposed even if `Init` fails (if it implements
   `IDisposable`);
3. calls `Init()`.

Last, it constructs the root and returns `Running(root)`. Each service is constructed once: every consumer,
and every interface or collection it is reached through, gets the same instance.

If a constructor or `Init` throws, the error is logged with its source (`Type.constructor` or `Type.Init`),
everything constructed so far is disposed, and startup returns `Failed`.

## Core and script services

A core service (`ICoreService`) lives as long as the host. Disposing it is optional: the host disposes a
core service only if it also implements `IDisposable`. A script service (`IScriptService`) lives until the
scripts are unloaded and is always `IDisposable`, because unloading disposes it. A type that
implements both markers is an error, in discovery and as a candidate.

Discovery is staged. Core services are discovered and started first. The scripts assembly is compiled
later, and `DiscoverScripts` then finds the concrete, non-generic `IScriptService` classes in the given
assemblies, ignoring core services there. Script services may also live in a core assembly.

## Loading and unloading scripts

```csharp
var scripts = ServiceOrchestrator.DiscoverScripts(scriptsAssembly);
switch (host.LoadScripts<ScriptsRoot>(scripts, allCandidates: true, new ScriptAssemblies([scriptsAssembly]))) {
	case ScriptLoadResult<ScriptsRoot>.Loaded(var root): /* use root */ break;
	case ScriptLoadResult<ScriptsRoot>.Failed(var errors): /* already logged; core keeps running */ break;
}
// On recompile:
host.UnloadScripts();
```

`LoadScripts` works only after `Start` returned `Running`; before that, it throws. Its trailing arguments are
load externals: instances of this load only, such as the newly compiled assembly. They resolve like the
host's externals and are not owned. It plans the script
root's closure (or, with `allCandidates`, every script candidate, as the runtime does) with the same rules
as phase 1, except:

- the candidates must be `IScriptService` types;
- a running core service satisfies a dependency like a candidate does, and two matches among the running
  core services and the script candidates are ambiguous. A collection holds the logger, then the matching
  running core services, then the matching script services;
- a settings parameter is allowed only for a settings type core startup already loaded, and gets that same
  object. Scripts never read the store, so any other settings type is a planning error.

Script services are then constructed and initialized as in phase 3, and the root is constructed. A failure
in planning, a constructor or `Init` is logged, the script services constructed so far are disposed, and
the load returns `Failed`; core keeps running and a later load can try again.

Only one set of scripts is loaded at a time. A load while scripts are loaded returns `Failed` and leaves
them alone. `UnloadScripts()` on the host is the only way to unload: it disposes every loaded script service
in reverse order, with failures logged, not just what the root reaches. It does nothing when no scripts
are loaded. The root is not owned, and must not be used after unloading.

Unloading disposes services; it does not unload the assembly.

## Shutdown

Disposing the host first unloads the scripts, then disposes the owned core services in
reverse construction order, so every consumer goes
before its dependencies. A service that throws from `Dispose` is logged and the rest are still disposed. The
logger service is disposed last, so it can report those failures and then stop file logging. The static
logger continues writing to the console. Externals and the root are not disposed. A host
can be started only once; disposing it twice does nothing the second time.

## Errors: results versus exceptions

Configuration problems come back as `StartupResult` and `ScriptLoadResult` values rather than exceptions. A `DefaultsWritten` stop
is normal, validation reports several errors at once, and by the time a result comes back every error has
been logged and everything started has been disposed. Each `StartupError` names its source.

A second `LoadScripts` while scripts are loaded is also a `Failed` result. Calling the host wrongly throws
instead: a second `Start`, `LoadScripts` before `Start` returned `Running`, using it after `Dispose`, or two
external loggers or observers. `PlanFor` on the host also throws, because it is a direct question about the plan;
`Start` and `LoadScripts` turn the same planning errors into `Failed`.

## Tests

- **Components** are tested directly, for example in `ServiceGraphTests` (planning rules),
  `SettingsLoaderTests` (settings validation), and `MapDataCatalogTests` (lazy sector loading).
- **`ServiceOrchestratorTests`** cover what only the host does: phase order, startup results,
  ownership, rollback on failure and disposal.
- **`ScriptLoadingTests`** cover script loading: reuse of core services and settings, one load at a time,
  idempotent unloading, cleanup of a failed load, disposal order, and the core/script planning boundaries.

## Migrated systems

| Catalog | Owns |
|---|---|
| [`TileDataCatalog`](../../GameCore/UoData/TileDataCatalog.cs) | Land flags and item display records |
| [`MultiDataCatalog`](../../GameCore/UoData/MultiDataCatalog.cs) | Multi descriptions |
| [`CharDataCatalog`](../../GameCore/UoData/CharDataCatalog.cs) | Body models from `Bodyconv.def` |
| [`MapDataCatalog`](../../GameCore/UoData/MapDataCatalog.cs) | Cached facet sectors and mapped map/statics files |

Catalogs own their loading lifecycle. The tile, multi and body-model catalogs load their files in `Init`;
the map catalog opens files on first sector access. `Dispose` releases their data and file mappings.
`Main` starts them through the orchestrator after the settings have been loaded and published through
`Conf<T>`. The script- and GM-facing `Globals` properties delegate to their corresponding settings.

Transitional callers use `Service<T>.Instance` or `.I` for interface lookups, for example
`Service<ITileDataCatalog>.I.GetTileFlags`. The orchestrator publishes a service after successful `Init`
and withdraws it before disposal, including during rollback. The bootstrap logger is published in phase
zero before planning. The host excludes `ICoreService`, `IScriptService`, `IDisposable` and any interface
shared by multiple services in the same plan. Later plans do not publish interfaces implemented by an
already-running service. Concrete type arguments, unpopulated slots
and duplicate active registrations throw `SEBugException`. Constructor dependencies on service classes
are rejected during planning; new consumers must inject service interfaces rather than use the locator.
