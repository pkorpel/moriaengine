using System;
using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;

namespace SteamEngine.Tests.Orchestration {
	// These closed test types are selected explicitly; their open definitions are not assembly-discovered.
	internal static class OrchestratorTestServices {
		internal enum Failure { None, Validation, Constructor, Init, Dispose }

		// The trace records what the host actually did, including cleanup after exceptions.
		internal sealed class StartupTrace {
			internal List<string> Events { get; } = new();
			internal Failure Failure { get; set; }
		}

		internal sealed class TrackingStore(InMemoryConfigStore inner, StartupTrace trace) : IConfigStore {
			internal Action<Type> BeforeRead { get; set; }

			/// <summary>Records when the store is loaded relative to the service settings.</summary>
			public bool Load() {
				trace.Events.Add("store.load");
				return inner.Load();
			}

			/// <summary>Records each requested type and lets a test probe logger readiness during the read.</summary>
			public object Read(Type type) {
				trace.Events.Add($"store.read {type.Name}");
				BeforeRead?.Invoke(type);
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

		internal sealed class TrackedDependency<T> : ICoreService, IDisposable {
			private readonly StartupTrace trace;
			internal TrackedSettings Settings { get; }
			internal bool Initialized { get; private set; }

			/// <summary>Records construction and retains the settings for identity assertions.</summary>
			public TrackedDependency(TrackedSettings settings, StartupTrace trace) {
				if (!ReferenceEquals(settings, Conf<TrackedSettings>.Instance)) {
					throw new InvalidOperationException("The settings locator must be populated before service construction.");
				}
				this.trace = trace;
				Settings = settings;
				trace.Events.Add("dependency.construct");
			}

			/// <summary>Marks the dependency ready so a consumer can verify startup order.</summary>
			public void Init() {
				trace.Events.Add("dependency.init");
				Initialized = true;
			}

			public void Dispose() => trace.Events.Add("dependency.dispose");
		}

		internal sealed class TrackedDependent<T> : ICoreService, IDisposable {
			private readonly StartupTrace trace;
			internal TrackedSettings Settings { get; }
			internal ILogger Logger { get; }

			/// <summary>Requires an initialized dependency and can simulate a constructor failure.</summary>
			public TrackedDependent(TrackedDependency<T> dependency, TrackedSettings settings, StartupTrace trace, ILogger logger) {
				// Checking readiness here catches ordering errors before the consumer can initialize.
				if (!dependency.Initialized) throw new InvalidOperationException("Dependency not initialized.");
				this.trace = trace;
				Settings = settings;
				Logger = logger;
				trace.Events.Add("dependent.construct");
				if (trace.Failure == Failure.Constructor) throw new InvalidOperationException("constructor failure");
			}

			/// <summary>Can fail after construction, when the instance must still be disposed.</summary>
			public void Init() {
				trace.Events.Add("dependent.init");
				if (trace.Failure == Failure.Init) throw new InvalidOperationException("init failure");
				Logger.WriteLine("Dependent initialized.");
			}

			/// <summary>Can fail while the host still needs to dispose its dependencies.</summary>
			public void Dispose() {
				trace.Events.Add("dependent.dispose");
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
			public Unrelated(UnrelatedSettings settings, StartupTrace trace) => trace.Events.Add("unrelated.construct");
			public void Init() { }
		}

		internal sealed class Downstream<T> : ICoreService {
			public Downstream(TrackedDependent<T> dependency, StartupTrace trace) => trace.Events.Add("downstream.construct");
			public void Init() { }
		}

		internal interface IFirstRole { }
		internal interface ISecondRole { }

		internal sealed class MultiRoleService<T> : ICoreService, IDisposable, IFirstRole, ISecondRole {
			private readonly StartupTrace trace;
			/// <summary>Records construction so both interface resolutions can be checked for duplicate activation.</summary>
			public MultiRoleService(StartupTrace trace) {
				this.trace = trace;
				trace.Events.Add("roles.construct");
			}
			public void Init() => trace.Events.Add("roles.init");
			public void Dispose() => trace.Events.Add("roles.dispose");
		}

		internal sealed class UsesBothRoles<T> : ICoreService {
			internal IFirstRole First { get; }
			internal ISecondRole Second { get; }

			/// <summary>Retains both interfaces so the test can check they refer to one instance.</summary>
			public UsesBothRoles(IFirstRole first, ISecondRole second) {
				First = first;
				Second = second;
			}

			public void Init() { }
		}

		// Script services; generic so assembly discovery never finds them.
		internal sealed class ScriptHelper<T> : IScriptService, GraphTestServices.IBackend {
			private readonly StartupTrace trace;
			internal TrackedDependency<T> Core { get; }
			public bool Initialized { get; private set; }

			public ScriptHelper(TrackedDependency<T> core, StartupTrace trace) {
				this.trace = trace;
				Core = core;
				trace.Events.Add("script.helper.construct");
			}

			public void Init() {
				trace.Events.Add("script.helper.init");
				Initialized = true;
			}

			public void Dispose() => trace.Events.Add("script.helper.dispose");
		}

		internal sealed class ScriptConsumer<T> : IScriptService {
			private readonly StartupTrace trace;
			internal ScriptHelper<T> Helper { get; }
			internal TrackedDependency<T> Core { get; }
			internal TrackedSettings Settings { get; }

			/// <summary>Takes another script service, a running core service and core-loaded settings.</summary>
			public ScriptConsumer(ScriptHelper<T> helper, TrackedDependency<T> core, TrackedSettings settings, StartupTrace trace) {
				if (!helper.Initialized) throw new InvalidOperationException("Helper not initialized.");
				this.trace = trace;
				Helper = helper;
				Core = core;
				Settings = settings;
				trace.Events.Add("script.consumer.construct");
			}

			/// <summary>Can fail after construction, when the loaded script services must still be disposed.</summary>
			public void Init() {
				trace.Events.Add("script.consumer.init");
				if (trace.Failure == Failure.Init) throw new InvalidOperationException("script init failure");
			}

			public void Dispose() => trace.Events.Add("script.consumer.dispose");
		}

		internal sealed class ScriptNeedsSettings<T> : IScriptService {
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
