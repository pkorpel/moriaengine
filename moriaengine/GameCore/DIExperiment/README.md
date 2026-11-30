# Core service lifecycle (prototype)

An experiment in starting the engine's core systems as small, self-contained services instead of
static singletons wired up by hand. Production startup does not use it yet.

## Ideas

- **Services are discovered, not registered.** Every concrete `ICoreService` in the scanned assemblies is a
  service. Its single constructor says what it needs: its settings and the other services it depends on.
- **Configure before starting.** Settings for the selected services are read and validated first, and all errors
  are reported together. Missing keys get their defaults, and the INI is written only when everything is valid.
- **Start in dependency order.** Each service is constructed with its settings and its already-started
  dependencies, then initialized.
- **Dispose in reverse.** Shutdown, or a failed startup, disposes what was started, consumers before their
  dependencies.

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
internal sealed class ExampleCatalog(ExampleCatalogConfiguration settings, ILogger log) : ICoreService {
	internal int EntryCount => settings.EntryCount;

	public void Init() => log.WriteLine($"Example catalog: {EntryCount} entries.");

	public void Dispose() { }
}
```

`ILogger` is satisfied by `LoggerService`, which implements it. Another service can depend on
`ExampleCatalog` the same way.

## Starting it

```csharp
// The root receives what the caller uses. The host owns and disposes the services, so keep it alive
// for as long as the root is used.
internal sealed record ServerRoot(ExampleCatalog Catalog);
```

```csharp
var store = new SharpConfigStore("steamengine.ini");
using var host = new CoreServiceOrchestrator(CoreServiceOrchestrator.Discover(typeof(LoggerService).Assembly));
switch (host.Start<ServerRoot>(store, allCandidates: true)) {
	case StartupResult<ServerRoot>.Running(var root): /* use root.Catalog */ break;
	case StartupResult<ServerRoot>.DefaultsWritten: /* review the generated INI */ break;
	case StartupResult<ServerRoot>.Failed(var errors): /* already logged; each has a source */ break;
}
```

More examples, and a demonstrator test that starts them from a real INI, are in `Tests/DIExperiment/Examples/`.
