using System;
using System.Collections.Generic;
using SteamEngine.Common;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// Writes the startup banner, shard name, and timed progress. Debug brackets service initialization and indents
	/// its output; Release writes one timed result per initialization. Planning, construction, and disposal steps
	/// are not shown individually; their failures are already logged by the host.
	/// </summary>
	internal sealed class ProgressLogObserver : IOrchestrationObserver {
		private readonly Stack<IDisposable> indents = new();
		private ILogger logger;

		public void LoggerReady(ILogger logger) {
			this.logger = logger;
			logger.WriteLine($"Starting SteamEngine ({typeof(MainClass).Assembly.GetName().Version}, {Build.Type} build, PID {Environment.ProcessId})");
			logger.WriteLine("https://github.com/pkorpel/moriaengine/");
			logger.WriteLine($"Running under {Environment.OSVersion}, Framework version: {Environment.Version}.");
		}

		public void PhaseStarting(OrchestrationPhase phase) {
			if (phase == OrchestrationPhase.Services) logger.WriteLine($"Shard: {Globals.ServerName}");
			if (Title(phase) is { } title) Open(title + "...");
		}

		public void PhaseFinished(OrchestrationPhase phase, TimeSpan elapsed, bool succeeded) {
			if (Title(phase) != null) Close(succeeded ? $"...took {elapsed}" : $"...failed after {elapsed}");
		}

		public void StepStarting(Type service, ServiceStep step) {
			if (step == ServiceStep.Init && Build.Type == BuildType.Debug) Open($"Initializing {Name(service)}...");
		}

		public void StepFinished(Type service, ServiceStep step, TimeSpan elapsed, bool succeeded) {
			if (step != ServiceStep.Init) return;
			if (Build.Type == BuildType.Debug) {
				Close(succeeded ? $"...took {elapsed}" : $"...{Name(service)} failed after {elapsed}");
			} else {
				string outcome = succeeded ? "initialized successfully" : "initialization failed";
				logger.WriteLine($"{Name(service)} {outcome} in {elapsed}");
			}
		}

		// Writes the opening line, then indents everything until the matching Close. The indent is pushed even if the
		// write fails, so every Close still pops its own Open.
		private void Open(string line) {
			if (logger == null) return;
			try {
				logger.WriteLine(line);
			} finally {
				indents.Push(logger.Indent());
			}
		}

		private void Close(string line) {
			if (logger == null || indents.Count == 0) return;
			indents.Pop().Dispose();
			logger.WriteLine(line);
		}

		private static string Title(OrchestrationPhase phase) => phase switch {
			OrchestrationPhase.Settings => "Loading settings",
			OrchestrationPhase.Services => "Starting core services",
			OrchestrationPhase.ScriptLoad => "Loading script services",
			OrchestrationPhase.ScriptUnload => "Unloading script services",
			OrchestrationPhase.Shutdown => "Stopping core services",
			_ => null,
		};

		// A generic service's name without its arity suffix: TrackedDependency`1 becomes TrackedDependency.
		private static string Name(Type type) {
			int tick = type.Name.IndexOf('`');
			return tick < 0 ? type.Name : type.Name[..tick];
		}
	}
}
