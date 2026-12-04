# Core service orchestration

Starts the engine's core systems as small, self-contained services instead of static singletons wired up
by hand. `Main` starts the core services through the orchestrator. Constructor injection is the normal
way to consume a service or its settings; transitional static callers use `Service<T>` and `Conf<T>`.

## Ideas

- **Services are discovered, not registered.** Every concrete `ICoreService` in the scanned assemblies is a
  service. Its single constructor says what it needs: its settings and the other services it depends on.
- **Configure before starting.** Settings for the selected services are read and validated first, and all errors
  are reported together. A full start also loads every discovered settings type, whether or not a service
  needs it. Missing keys get their defaults, and the INI is written only when everything is valid.
- **Start in dependency order.** Each service is constructed with its settings and its already-started
  dependencies, then initialized.
- **Dispose in reverse.** Shutdown, or a failed startup, disposes what was started, consumers before their
  dependencies.
- **Scripts load on top of core.** Script services (`IScriptService`) are discovered after core starts and
  loaded on top of it, reusing core services and settings. One set is loaded at a time; a new load needs
  `UnloadScripts()` first, which unloads all of it. Core never depends on scripts.

How the orchestrator does this is in [`docs/wip/di-orchestrator.md`](../../docs/wip/di-orchestrator.md).

## A settings class

```csharp
[IniSection("files")]
internal sealed record LoggerConfiguration : ICoreSettings {
	[Description("Path to the log files")]
	public string LogPath { get; init; } = "./logs/";

	[Description("Whether to log console output to a file")]
	public bool LogToFiles { get; init; } = true;

	// Checks the values alone, without needing any other service (simplified here).
	public void Validate() {
		if (LogToFiles && string.IsNullOrWhiteSpace(LogPath))
			throw new InvalidDataException("LogPath is required when file logging is enabled.");
	}
}
```

Property names are the INI keys. A settings class may cover only part of a section.

## A service

```csharp
internal interface IExampleCatalog {
	int EntryCount { get; }
}

internal sealed class ExampleCatalog(ExampleCatalogConfiguration settings, ILogger log) : ICoreService, IExampleCatalog {
	public int EntryCount => settings.EntryCount;

	public void Init() => log.WriteLine($"Example catalog: {EntryCount} entries.");
}
```

`ILogger` is satisfied by `LoggerService`, which implements it. Another service can depend on
`IExampleCatalog` the same way. Consumers must request service interfaces, not implementation classes.
A core service that holds resources also implements `IDisposable`.

## Starting it

```csharp
// The root receives what the caller uses. The host owns and disposes the services, so keep it alive
// for as long as the root is used.
internal sealed record ServerRoot(IExampleCatalog Catalog);
```

```csharp
var store = new SharpConfigStore("steamengine.ini");
var assembly = typeof(LoggerService).Assembly;
using var consoleLogs = new ConsoleLogRelay(AuxiliaryLinkConfiguration.DefaultConsoleLogEntries);
consoleLogs.Start();
using var host = new ServiceOrchestrator(ServiceOrchestrator.DiscoverCore(assembly),
	settingsCandidates: ServiceOrchestrator.DiscoverSettings(assembly),
	externals: [new CoreAssemblies([assembly]), consoleLogs,
		new AuxiliaryLinkEndpoint(Tools.commonPipeName, Path.GetFullPath(".")), new AuxiliaryConsoleHost()]);
switch (host.Start<ServerRoot>(store, allCandidates: true)) {
	case StartupResult<ServerRoot>.Running(var root): /* use root.Catalog */ break;
	case StartupResult<ServerRoot>.DefaultsWritten: /* review the generated INI */ break;
	case StartupResult<ServerRoot>.Failed(var errors): /* already logged; each has a source */ break;
}
```

The console log relay starts before the host and belongs to its caller, so diagnostics emitted before
service activation can be replayed to AuxiliaryServer. The orchestrated auxiliary service owns connection
work, not the relay's lifetime; tests supply a unique pipe endpoint instead of contacting the running shard's peer.

## Loading scripts

```csharp
// A script service reuses a running core service and settings core already loaded.
internal sealed class ExampleScript(IExampleCatalog catalog, ExampleCatalogConfiguration settings, ILogger log) : IScriptService {
	public void Init() => log.WriteLine($"Example script sees {catalog.EntryCount} entries.");

	public void Dispose() => log.WriteLine($"Example script unloaded ({settings.EntryCount} entries).");
}
```

```csharp
// After core is running and the scripts assembly is compiled:
var scripts = ServiceOrchestrator.DiscoverScripts(scriptsAssembly);
if (host.LoadScripts<ScriptsRoot>(scripts, allCandidates: true, new ScriptAssemblies([scriptsAssembly])) is ScriptLoadResult<ScriptsRoot>.Loaded(var root)) {
	// use root
}
// On recompile, unload every loaded script service, then load again.
host.UnloadScripts();
```

## Reaching a service from legacy code

```csharp
var data = Service<IMultiDataCatalog>.I.GetByModel(model);
```

The host publishes services after successful initialization and withdraws them before disposal. The locator
only accepts interfaces. Lifecycle interfaces and interfaces shared by multiple services in the same plan are
not published. Reading `Service<T>.Instance` (or `.I`) while nothing is published throws `SEBugException`.
`Service<T>` is transitional; code built inside the orchestrator must take its dependencies through its constructor instead.
