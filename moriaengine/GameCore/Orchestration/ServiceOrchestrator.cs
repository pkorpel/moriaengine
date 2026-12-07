using System;
using SteamEngine.Common;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace SteamEngine.Orchestration {
	// Owns startup, script loading and shutdown on one host thread. The logger is initialized before any other settings.
	internal sealed class ServiceOrchestrator : IDisposable {
		private readonly ServiceGraph graph;
		private readonly object[] externals;
		private readonly IReadOnlyList<Type> settingsCandidates;
		private readonly LoggerService loggerService;
		private readonly ILogger logger;
		private readonly IOrchestrationObserver observer;
		private readonly Dictionary<Type, object> settings = new();
		private readonly Dictionary<Type, object> built = new();
		private readonly List<object> constructed = new();
		private readonly List<KeyValuePair<Type, object>> registeredSettings = new();
		private readonly Dictionary<object, List<Type>> publications = new(ReferenceEqualityComparer.Instance);
		// The loaded script services in construction order, or null when no scripts are loaded.
		private List<object> scripts;
		private bool started;
		private bool running;
		private bool disposed;

		internal static IReadOnlyList<Type> DiscoverCore(params Assembly[] assemblies) => ServiceGraph.DiscoverCore(assemblies);

		internal static IReadOnlyList<Type> DiscoverScripts(params Assembly[] assemblies) => ServiceGraph.DiscoverScripts(assemblies);

		internal static IReadOnlyList<Type> DiscoverSettings(params Assembly[] assemblies) => ServiceGraph.DiscoverSettings(assemblies);

		/// <summary>
		/// Records candidate services; a start initializes all of them or only those a requested root needs. An external logger is the
		/// phase-zero logger's output sink, and an external <see cref="IOrchestrationObserver"/> is told about each phase and
		/// service step; other externals take precedence over candidates and are not owned.
		/// </summary>
		internal ServiceOrchestrator(IEnumerable<Type> candidates, params object[] externals)
			: this(candidates, Type.EmptyTypes, externals) {
		}

		/// <summary>
		/// Records candidate services and settings. A start with all candidates also loads, validates and publishes every
		/// settings candidate, whether or not a service needs it; a start for one root ignores them. Callers name the
		/// <paramref name="settingsCandidates"/> argument: an unnamed type array binds to the other overload's externals.
		/// </summary>
		internal ServiceOrchestrator(IEnumerable<Type> candidates, IEnumerable<Type> settingsCandidates, params object[] externals) {
			ArgumentNullException.ThrowIfNull(candidates);
			ArgumentNullException.ThrowIfNull(externals);
			this.settingsCandidates = ServiceGraph.CheckSettingsCandidates(settingsCandidates);
			this.externals = externals = (object[]) externals.Clone();
			var sinks = externals.OfType<ILogger>().Take(2).ToList();
			if (sinks.Count > 1) throw new ArgumentException($"At most one external {nameof(ILogger)} can be the log sink.", nameof(externals));
			var observers = externals.OfType<IOrchestrationObserver>().Take(2).ToList();
			if (observers.Count > 1) throw new ArgumentException($"At most one external {nameof(IOrchestrationObserver)} can observe the host.", nameof(externals));
			this.observer = observers.SingleOrDefault();
			this.loggerService = new LoggerService(sinks.SingleOrDefault());
			this.logger = this.loggerService;
			this.graph = new ServiceGraph(candidates, logger, externals);
		}

		/// <summary>The services <see cref="Start"/> would start, in activation order. Throws if it can't be planned.</summary>
		internal IReadOnlyList<Type> PlanFor<TRoot>(bool allCandidates) =>
			graph.PlanFor(typeof(TRoot), allCandidates).Services.Select(plan => plan.Type).ToList();

		/// <summary>
		/// Starts the logger, plans <typeparamref name="TRoot"/>'s closure (or, with <paramref name="allCandidates"/>,
		/// every candidate and settings candidate, as the runtime does), reads and validates those settings, then constructs and
		/// initializes the planned services in dependency order and finally constructs the root.
		/// Failures are logged and returned, and constructed services are disposed before returning.
		/// The root itself is not owned or disposed by the host.
		/// </summary>
		internal StartupResult<TRoot> Start<TRoot>(IConfigStore store, bool allCandidates) {
			ArgumentNullException.ThrowIfNull(store);
			ObjectDisposedException.ThrowIf(disposed, this);
			if (started) throw new InvalidOperationException("The orchestrator has already started.");
			started = true;

			// Phase 0: logger settings first, then the logger itself. From here on everything logs through it.
			var loggerError = LoggerBootstrap.Initialize(store, loggerService, out bool existingConfiguration);
			if (loggerError == null) {
				// Phase zero owns the logger's contracts; later service plans leave them alone.
				try {
					var loggerType = typeof(LoggerService);
					Publish(loggerService, UniqueContracts([loggerType], [])[loggerType]);
				} catch (Exception ex) {
					loggerError = Report("LoggerService publication", ex);
				}
			}
			// The observer can report diagnostics even if only the bootstrap console logger is available.
			Notify(o => o.LoggerReady(logger));
			if (loggerError != null) return Fail<TRoot>([loggerError]);
			settings[typeof(LoggerConfiguration)] = loggerService.Settings;

			// Phase 1: plan the root's closure, or every candidate; unplanned candidates are never inspected.
			ServiceGraph.ActivationPlan plan;
			long phaseStart = BeginPhase(OrchestrationPhase.Planning);
			try {
				plan = graph.PlanFor(typeof(TRoot), allCandidates);
			} catch (Exception ex) {
				var planError = Report("plan", ex);
				EndPhase(OrchestrationPhase.Planning, phaseStart, false);
				return Fail<TRoot>([planError]);
			}
			EndPhase(OrchestrationPhase.Planning, phaseStart, true);

			// Phase 2: the closure's settings, plus every settings candidate for a full start, read and validated with the
			// real logger running, then saved. Logger settings were already loaded in phase 0.
			phaseStart = BeginPhase(OrchestrationPhase.Settings);
			var settingsTypes = allCandidates
				? plan.SettingsTypes.Concat(settingsCandidates).Where(type => type != typeof(LoggerConfiguration)).Distinct()
				: plan.SettingsTypes;
			var errors = SettingsLoader.Load(store, settingsTypes, settings, logger);
			if (errors.Count > 0) {
				EndPhase(OrchestrationPhase.Settings, phaseStart, false);
				return Fail<TRoot>(errors);
			}
			// A newly generated configuration is reviewed before the next boot.
			if (!existingConfiguration) {
				EndPhase(OrchestrationPhase.Settings, phaseStart, true);
				Dispose();
				return new StartupResult<TRoot>.DefaultsWritten();
			}

			try {
				foreach (var pair in settings) {
					ConfigurationRegistry.Register(pair.Key, pair.Value);
					registeredSettings.Add(pair);
				}
			} catch (Exception ex) {
				var registrationError = Report("settings registration", ex);
				EndPhase(OrchestrationPhase.Settings, phaseStart, false);
				return Fail<TRoot>([registrationError]);
			}
			EndPhase(OrchestrationPhase.Settings, phaseStart, true);

			// Phase 3: construct and Init services in dependency order, then construct the root.
			string source = null;
			phaseStart = BeginPhase(OrchestrationPhase.Services);
			try {
				var contracts = UniqueContracts(plan.Services.Select(service => service.Type), [typeof(LoggerService)]);
				var root = (TRoot) StartServices(plan, contracts, built, constructed, ref source);
				running = true;
				EndPhase(OrchestrationPhase.Services, phaseStart, true);
				return new StartupResult<TRoot>.Running(root);
			} catch (Exception ex) {
				var serviceError = Report(source, ex);
				EndPhase(OrchestrationPhase.Services, phaseStart, false);
				return Fail<TRoot>([serviceError]);
			}
		}

		/// <summary>
		/// Loads scripts on top of the running core: plans <typeparamref name="TRoot"/>'s closure among
		/// <paramref name="candidates"/> (or, with <paramref name="allCandidates"/>, every candidate, as the runtime does),
		/// constructs and initializes those script services in dependency order, then constructs the root. Script services
		/// reuse running core services and the settings core startup loaded; the config store is not read. Only one set of
		/// scripts is loaded at a time. A failed load disposes what it constructed and leaves core running.
		/// <paramref name="loadExternals"/> are instances of this load only, such as the newly compiled script assemblies;
		/// they resolve like the host's externals and are not owned.
		/// </summary>
		internal ScriptLoadResult<TRoot> LoadScripts<TRoot>(IEnumerable<Type> candidates, bool allCandidates,
				params object[] loadExternals) {
			ArgumentNullException.ThrowIfNull(candidates);
			ArgumentNullException.ThrowIfNull(loadExternals);
			ObjectDisposedException.ThrowIf(disposed, this);
			if (!running) throw new InvalidOperationException("Scripts load only on top of running core services.");
			if (scripts != null) {
				return new ScriptLoadResult<TRoot>.Failed([Report("load",
					new InvalidOperationException("Scripts are already loaded; unload them first."))]);
			}

			// Plan against the running core: its services and loaded settings are instances, not candidates.
			long phaseStart = BeginPhase(OrchestrationPhase.ScriptLoad);
			ServiceGraph.ActivationPlan plan;
			try {
				plan = ServiceGraph.ForScripts(candidates, logger, [.. externals, .. loadExternals], settings, constructed).PlanFor(typeof(TRoot), allCandidates);
			} catch (Exception ex) {
				var planError = Report("plan", ex);
				EndPhase(OrchestrationPhase.ScriptLoad, phaseStart, false);
				return new ScriptLoadResult<TRoot>.Failed([planError]);
			}

			var owned = new List<object>();
			string source = null;
			try {
				var coreTypes = constructed.Select(instance => instance.GetType()).Prepend(typeof(LoggerService));
				var contracts = UniqueContracts(plan.Services.Select(service => service.Type), coreTypes);
				var root = (TRoot) StartServices(plan, contracts, new Dictionary<Type, object>(), owned, ref source);
				scripts = owned;
				EndPhase(OrchestrationPhase.ScriptLoad, phaseStart, true);
				return new ScriptLoadResult<TRoot>.Loaded(root);
			} catch (Exception ex) {
				var error = Report(source, ex);
				// The failed load's cleanup is part of the load.
				DisposeAll(owned);
				EndPhase(OrchestrationPhase.ScriptLoad, phaseStart, false);
				return new ScriptLoadResult<TRoot>.Failed([error]);
			}
		}

		/// <summary>Disposes every loaded script service in reverse order; core services keep running. Does nothing when no scripts are loaded.</summary>
		internal void UnloadScripts() {
			if (scripts == null) return;
			var loaded = scripts;
			scripts = null;
			long phaseStart = BeginPhase(OrchestrationPhase.ScriptUnload);
			bool succeeded = DisposeAll(loaded);
			EndPhase(OrchestrationPhase.ScriptUnload, phaseStart, succeeded);
		}

		/// <summary>Constructs, initializes and publishes the planned services in order, then constructs the root.</summary>
		/// <remarks>
		/// Each instance is tracked in <paramref name="owned"/> before its Init, so it is disposed even if Init fails.
		/// On an exception, <paramref name="source"/> names the failing step.
		/// </remarks>
		private object StartServices(ServiceGraph.ActivationPlan plan, ILookup<Type, Type> contracts, Dictionary<Type, object> services,
				List<object> owned, ref string source) {
			foreach (var service in plan.Services) {
				source = $"{service.Type.Name}.constructor";
				object instance = null;
				Observe(service.Type, ServiceStep.Construct, () => instance = Activate(service, services));
				owned.Add(instance);
				source = $"{service.Type.Name}.Init";
				Observe(service.Type, ServiceStep.Init, () => {
					switch (instance) {
						case ICoreService core: core.Init(); break;
						case IScriptService script: script.Init(); break;
					}
				});
				source = $"{service.Type.Name} publication";
				Publish(instance, contracts[service.Type]);
				services[service.Type] = instance;
			}
			source = $"{plan.Root.Type.Name}.constructor";
			return Activate(plan.Root, services);
		}

		/// <summary>Maps each starting type to its unique non-lifecycle interfaces, leaving running core contracts alone.</summary>
		private static ILookup<Type, Type> UniqueContracts(IEnumerable<Type> starting, IEnumerable<Type> running) {
			var reserved = running.SelectMany(type => type.GetInterfaces()).ToHashSet();
			// Count the whole plan before initializing a service, so an ambiguous contract is never visible.
			return starting.SelectMany(type => type.GetInterfaces().Select(contract => (Type: type, Contract: contract)))
				.Where(pair => pair.Contract != typeof(ICoreService) && pair.Contract != typeof(IScriptService)
					&& pair.Contract != typeof(IDisposable) && !reserved.Contains(pair.Contract))
				.GroupBy(pair => pair.Contract)
				.Where(group => group.Count() == 1)
				.Select(group => group.Single())
				.ToLookup(pair => pair.Type, pair => pair.Contract);
		}

		/// <summary>Publishes the instance and records only successful registrations for shutdown or rollback.</summary>
		private void Publish(object instance, IEnumerable<Type> contracts) {
			var registered = new List<Type>();
			publications.Add(instance, registered);
			// Record each slot separately so a failure in a later slot can still roll back this one.
			foreach (var contract in contracts) {
				ServiceRegistration.Register(contract, instance);
				registered.Add(contract);
			}
		}

		/// <summary>Withdraws the slots this instance published. An instance that failed Init has none.</summary>
		private void Withdraw(object instance) {
			if (!publications.Remove(instance, out var registered)) return;
			foreach (var contract in registered) {
				ServiceRegistration.Unregister(contract, instance);
			}
		}

		private object Activate(ServiceGraph.Plan plan, Dictionary<Type, object> services) =>
			plan.Constructor.Invoke(plan.Arguments.Select(argument => Value(argument, services)).ToArray());

		// Planning already chose every source, so a lookup here can't fail for a started closure.
		private object Value(Dependency dependency, Dictionary<Type, object> services) => dependency switch {
			SettingsDependency s => settings[s.Type],
			InstanceDependency i => i.Value,
			ServiceDependency s => services[s.Type],
			CollectionDependency c => Collection(c, services),
			_ => throw new InvalidOperationException($"Unknown dependency {dependency}."),
		};

		private static Array Collection(CollectionDependency dependency, Dictionary<Type, object> services) {
			var items = dependency.Instances.Concat(dependency.Services.Select(type => services[type])).ToArray();
			var array = Array.CreateInstance(dependency.ElementType, items.Length);
			items.CopyTo(array, 0);
			return array;
		}

		private StartupError Report(string source, Exception ex) {
			ex = StartupException.Unwrap(ex);
			logger.WriteError(source, ex);
			return new StartupError(source, ex);
		}

		/// <summary>Reports <paramref name="step"/> on <paramref name="type"/> around <paramref name="action"/>, which may throw.</summary>
		private void Observe(Type type, ServiceStep step, Action action) {
			Notify(o => o.StepStarting(type, step));
			long start = Stopwatch.GetTimestamp();
			bool succeeded = false;
			try {
				action();
				succeeded = true;
			} finally {
				var elapsed = Stopwatch.GetElapsedTime(start);
				Notify(o => o.StepFinished(type, step, elapsed, succeeded));
			}
		}

		private long BeginPhase(OrchestrationPhase phase) {
			Notify(o => o.PhaseStarting(phase));
			return Stopwatch.GetTimestamp();
		}

		private void EndPhase(OrchestrationPhase phase, long start, bool succeeded) {
			var elapsed = Stopwatch.GetElapsedTime(start);
			Notify(o => o.PhaseFinished(phase, elapsed, succeeded));
		}

		// The observer only watches: its failure is logged and never changes the lifecycle.
		private void Notify(Action<IOrchestrationObserver> call) {
			if (observer == null) return;
			try {
				call(observer);
			} catch (Exception ex) {
				logger.WriteError(nameof(IOrchestrationObserver), ex);
			}
		}

		private StartupResult<TRoot> Fail<TRoot>(IReadOnlyList<StartupError> errors) {
			Dispose();
			return new StartupResult<TRoot>.Failed(errors);
		}

		/// <summary>
		/// Unloads the scripts, then disposes constructed core services in reverse order, reporting
		/// failures before disposing the logger.
		/// </summary>
		public void Dispose() {
			if (disposed) return;
			disposed = true;
			// Scripts depend on core, so they go first.
			UnloadScripts();
			// A host that never started has no logger running, so there is nothing to report.
			long phaseStart = started ? BeginPhase(OrchestrationPhase.Shutdown) : 0;
			bool succeeded = DisposeAll(constructed);
			built.Clear();
			foreach (var (type, value) in registeredSettings) {
				ConfigurationRegistry.Unregister(type, value);
			}
			registeredSettings.Clear();
			if (started) EndPhase(OrchestrationPhase.Shutdown, phaseStart, succeeded);
			// The logger stays alive for all disposal diagnostics and closes last.
			Withdraw(loggerService);
			loggerService.Dispose();
		}

		/// <summary>
		/// Disposes <paramref name="owned"/> in reverse order, so dependencies and the logger stay available while their
		/// consumers are disposed. Each failure is logged and the rest are still disposed. Returns false if any failed.
		/// </summary>
		private bool DisposeAll(List<object> owned) {
			bool succeeded = true;
			for (int i = owned.Count - 1; i >= 0; i--) {
				Withdraw(owned[i]);
				if (owned[i] is not IDisposable disposable) continue;
				try {
					Observe(owned[i].GetType(), ServiceStep.Dispose, disposable.Dispose);
				} catch (Exception ex) {
					logger.WriteError($"{owned[i].GetType().Name}.Dispose", ex);
					succeeded = false;
				}
			}
			owned.Clear();
			return succeeded;
		}
	}

	internal static class StartupException {
		internal static Exception Unwrap(Exception ex) =>
			ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
	}
}
