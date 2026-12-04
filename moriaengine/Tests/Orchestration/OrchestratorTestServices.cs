using System;
using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;

namespace SteamEngine.Tests.Orchestration {
	// These closed test types are selected explicitly; their open definitions are not assembly-discovered.
	internal static class OrchestratorTestServices {
		internal enum Failure { None, Validation, Constructor, Init, Dispose }

		// One ordered list for what the host did (from RecordingObserver), what the store saw and which settings validated.
		internal sealed class StartupTrace {
			internal List<string> Events { get; } = new();
			internal Failure Failure { get; set; }
		}

		/// <summary>
		/// Records the host's lifecycle into the trace: "logger.ready", each finished service step as "Name.step" (with
		/// " failed" when it threw), and with <paramref name="phases"/> each phase start and finish.
		/// </summary>
		internal sealed class RecordingObserver(StartupTrace trace, bool phases = false) : IOrchestrationObserver {
			public void LoggerReady(ILogger logger) => trace.Events.Add("logger.ready");

			public void PhaseStarting(OrchestrationPhase phase) {
				if (phases) trace.Events.Add($"{phase} starting");
			}

			public void PhaseFinished(OrchestrationPhase phase, TimeSpan elapsed, bool succeeded) {
				if (phases) trace.Events.Add($"{phase} {(succeeded ? "done" : "failed")}");
			}

			public void StepFinished(Type service, ServiceStep step, TimeSpan elapsed, bool succeeded) {
				string name = service.Name.Split('`')[0];
				trace.Events.Add($"{name}.{step.ToString().ToLowerInvariant()}{(succeeded ? "" : " failed")}");
			}
		}

		internal sealed class TrackingStore(InMemoryConfigStore inner, StartupTrace trace) : IConfigStore {
			/// <summary>Records when the store is loaded relative to the service settings.</summary>
			public bool Load() {
				trace.Events.Add("store.load");
				return inner.Load();
			}

			/// <summary>Records each requested type.</summary>
			public object Read(Type type) {
				trace.Events.Add($"store.read {type.Name}");
				return inner.Read(type);
			}

			/// <summary>Records the single save after all settings were validated.</summary>
			public void Save() {
				trace.Events.Add("store.save");
				inner.Save();
			}
		}

		internal sealed class TrackedSettings(StartupTrace trace) : ICoreSettings {
			/// <summary>Records validation and can fail before any service is constructed.</summary>
			public void Validate() {
				trace.Events.Add("settings.validate");
				if (trace.Failure == Failure.Validation) throw new SEException("invalid settings");
			}
		}

		internal interface ITrackedDependency<T> {
			TrackedSettings Settings { get; }
			bool Initialized { get; }
		}

		internal sealed class TrackedDependency<T> : ICoreService, IDisposable, ITrackedDependency<T> {
			public TrackedSettings Settings { get; }
			public bool Initialized { get; private set; }

			/// <summary>Retains the settings for identity assertions; they must already be published.</summary>
			public TrackedDependency(TrackedSettings settings) {
				if (!ReferenceEquals(settings, Conf<TrackedSettings>.Instance)) {
					throw new InvalidOperationException("The settings locator must be populated before service construction.");
				}
				Settings = settings;
			}

			/// <summary>Marks the dependency ready so a consumer can verify startup order.</summary>
			public void Init() => Initialized = true;

			public void Dispose() { }
		}

		internal interface ITrackedDependent<T> {
			TrackedSettings Settings { get; }
			ILogger Logger { get; }
		}

		internal sealed class TrackedDependent<T> : ICoreService, IDisposable, ITrackedDependent<T> {
			private readonly StartupTrace trace;
			public TrackedSettings Settings { get; }
			public ILogger Logger { get; }

			/// <summary>Requires an initialized dependency and can simulate a constructor failure.</summary>
			public TrackedDependent(ITrackedDependency<T> dependency, TrackedSettings settings, StartupTrace trace, ILogger logger) {
				// Checking readiness here catches ordering errors before the consumer can initialize.
				if (!dependency.Initialized) throw new InvalidOperationException("Dependency not initialized.");
				this.trace = trace;
				Settings = settings;
				Logger = logger;
				if (trace.Failure == Failure.Constructor) throw new InvalidOperationException("constructor failure");
			}

			/// <summary>Can fail after construction, when the instance must still be disposed.</summary>
			public void Init() {
				if (trace.Failure == Failure.Init) throw new InvalidOperationException("init failure");
				Logger.WriteLine("Dependent initialized.");
			}

			/// <summary>Can fail while the host still needs to dispose its dependencies.</summary>
			public void Dispose() {
				if (trace.Failure == Failure.Dispose) throw new InvalidOperationException("dispose failure");
			}
		}

		// Roots are what a test requests; they receive services but are not services themselves.
		internal sealed record Root<T>(T Service);
		internal sealed record Root<T1, T2>(T1 First, T2 Second);

		internal sealed class UnrelatedSettings(StartupTrace trace) : ICoreSettings {
			public void Validate() => trace.Events.Add("unrelated.validate");
		}

		// A settings candidate no service needs; only a start with all candidates loads it.
		internal sealed class StandaloneSettings(StartupTrace trace) : ICoreSettings {
			public void Validate() => trace.Events.Add("standalone.validate");
		}

		// A candidate outside the requested closure: neither it nor its settings may be touched.
		internal sealed class Unrelated<T> : ICoreService {
			public Unrelated(UnrelatedSettings settings) { }
			public void Init() { }
		}

		internal interface IDownstream<T> { }

		internal sealed class Downstream<T> : ICoreService, IDownstream<T> {
			public Downstream(ITrackedDependent<T> dependency) { }
			public void Init() { }
		}

		internal interface IFirstRole { }
		internal interface ISecondRole { }

		internal sealed class MultiRoleService<T> : ICoreService, IDisposable, IFirstRole, ISecondRole {
			internal bool UnpublishedInInit { get; private set; }
			internal bool UnpublishedInDispose { get; private set; }

			public void Init() => UnpublishedInInit = IsUnpublished();
			public void Dispose() => UnpublishedInDispose = IsUnpublished();

			/// <summary>Checks whether the instance's first role is unavailable at this lifecycle step.</summary>
			private static bool IsUnpublished() {
				try {
					_ = Service<IFirstRole>.I;
					return false;
				} catch (SEBugException) {
					return true;
				}
			}
		}

		internal interface IUsesBothRoles {
			IFirstRole First { get; }
			ISecondRole Second { get; }
		}

		internal sealed class UsesBothRoles<T> : ICoreService, IUsesBothRoles {
			public IFirstRole First { get; }
			public ISecondRole Second { get; }

			/// <summary>Retains both interfaces so the test can check they refer to one instance.</summary>
			public UsesBothRoles(IFirstRole first, ISecondRole second) {
				First = first;
				Second = second;
			}

			public void Init() { }
		}

		// Script services; generic so assembly discovery never finds them.
		internal interface IScriptHelper<T> : IScriptService, GraphTestServices.IBackend { }

		internal sealed class ScriptHelper<T>(ITrackedDependency<T> core) : IScriptHelper<T> {
			internal ITrackedDependency<T> Core { get; } = core;
			public bool Initialized { get; private set; }

			public void Init() => Initialized = true;

			public void Dispose() { }
		}

		internal interface IScriptConsumer<T> {
			IScriptHelper<T> Helper { get; }
			ITrackedDependency<T> Core { get; }
			TrackedSettings Settings { get; }
		}

		internal sealed class ScriptConsumer<T> : IScriptService, IScriptConsumer<T> {
			private readonly StartupTrace trace;
			public IScriptHelper<T> Helper { get; }
			public ITrackedDependency<T> Core { get; }
			public TrackedSettings Settings { get; }

			/// <summary>Takes another script service, a running core service and core-loaded settings.</summary>
			public ScriptConsumer(IScriptHelper<T> helper, ITrackedDependency<T> core, TrackedSettings settings, StartupTrace trace) {
				if (!helper.Initialized) throw new InvalidOperationException("Helper not initialized.");
				this.trace = trace;
				Helper = helper;
				Core = core;
				Settings = settings;
			}

			/// <summary>Can fail after construction, when the loaded script services must still be disposed.</summary>
			public void Init() {
				if (trace.Failure == Failure.Init) throw new InvalidOperationException("script init failure");
			}

			public void Dispose() { }
		}

		internal interface IScriptNeedsSettings<T> { }

		internal sealed class ScriptNeedsSettings<T> : IScriptService, IScriptNeedsSettings<T> {
			public ScriptNeedsSettings(UnrelatedSettings settings) { }
			public void Init() { }
			public void Dispose() { }
		}

		internal sealed class DualMarker<T> : ICoreService, IScriptService {
			public void Init() { }
			public void Dispose() { }
		}
	}
}
