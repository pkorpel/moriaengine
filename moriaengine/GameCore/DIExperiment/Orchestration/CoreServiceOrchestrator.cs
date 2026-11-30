using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SteamEngine.DIExperiment {
	// Owns startup and shutdown on one host thread. The logger is initialized before any other settings.
	internal sealed class CoreServiceOrchestrator : IDisposable {
		private readonly ServiceGraph graph;
		private readonly LoggerService loggerService;
		private readonly ILogger logger;
		private readonly Dictionary<Type, object> settings = new();
		private readonly Dictionary<Type, ICoreService> built = new();
		private readonly List<ICoreService> constructed = new();
		private bool started;
		private bool disposed;

		internal static IEnumerable<Type> Discover(params Assembly[] assemblies) => ServiceGraph.Discover(assemblies);

		/// <summary>
		/// Records candidate services; a start initializes all of them or only those a requested root needs. An external logger is the
		/// phase-zero logger's output sink; other externals take precedence over candidates and are not owned.
		/// </summary>
		internal CoreServiceOrchestrator(IEnumerable<Type> candidates, params object[] externals) {
			ArgumentNullException.ThrowIfNull(candidates);
			ArgumentNullException.ThrowIfNull(externals);
			externals = (object[]) externals.Clone();
			var sinks = externals.OfType<ILogger>().Take(2).ToList();
			if (sinks.Count > 1) throw new ArgumentException($"At most one external {nameof(ILogger)} can be the log sink.", nameof(externals));
			this.loggerService = new LoggerService(LoggerConfiguration.Emergency, sinks.SingleOrDefault());
			this.logger = this.loggerService;
			this.graph = new ServiceGraph(candidates, logger, externals);
		}

		/// <summary>The services <see cref="Start"/> would start, in activation order. Throws if it can't be planned.</summary>
		internal IReadOnlyList<Type> PlanFor<TRoot>(bool allCandidates) =>
			graph.PlanFor(typeof(TRoot), allCandidates).Services.Select(plan => plan.Type).ToList();

		/// <summary>
		/// Starts the logger, plans <typeparamref name="TRoot"/>'s closure (or, with <paramref name="allCandidates"/>,
		/// every candidate, as the runtime does), reads and validates only the planned settings, then constructs and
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
			if (loggerError != null) return Fail<TRoot>([loggerError]);
			settings[typeof(LoggerConfiguration)] = loggerService.Settings;

			// Phase 1: plan the root's closure, or every candidate; unplanned candidates are never inspected.
			ServiceGraph.ActivationPlan plan;
			try {
				plan = graph.PlanFor(typeof(TRoot), allCandidates);
			} catch (Exception ex) {
				return Fail<TRoot>([Report("plan", ex)]);
			}

			// Phase 2: only the closure's settings, read and validated with the real logger running, then saved.
			var errors = SettingsLoader.Load(store, plan.SettingsTypes, settings, logger);
			if (errors.Count > 0) return Fail<TRoot>(errors);
			// A newly generated configuration is reviewed before the next boot.
			if (!existingConfiguration) {
				Dispose();
				return new StartupResult<TRoot>.DefaultsWritten();
			}

			// Phase 3: construct and Init services in dependency order, then construct the root.
			string source = null;
			try {
				foreach (var service in plan.Services) {
					source = $"{service.Type.Name}.constructor";
					var instance = (ICoreService) Activate(service);
					// Track the instance before Init so it is disposed even if Init fails.
					constructed.Add(instance);
					source = $"{service.Type.Name}.{nameof(ICoreService.Init)}";
					logger.WriteDebug($"Initializing {service.Type.Name}");
					using (logger.Indent()) {
						instance.Init();
					}
					logger.WriteDebug($"{service.Type.Name} init completed");
					built[service.Type] = instance;
				}
				source = $"{typeof(TRoot).Name}.constructor";
				return new StartupResult<TRoot>.Running((TRoot) Activate(plan.Root));
			} catch (Exception ex) {
				return Fail<TRoot>([Report(source, ex)]);
			}
		}

		private object Activate(ServiceGraph.Plan plan) => plan.Constructor.Invoke(plan.Arguments.Select(Value).ToArray());

		// Planning already chose every source, so a lookup here can't fail for a started closure.
		private object Value(Dependency dependency) => dependency switch {
			SettingsDependency s => settings[s.Type],
			InstanceDependency i => i.Value,
			ServiceDependency s => built[s.Type],
			CollectionDependency c => Collection(c),
			_ => throw new InvalidOperationException($"Unknown dependency {dependency}."),
		};

		private Array Collection(CollectionDependency dependency) {
			var items = (dependency.IncludesLogger ? [logger] : Enumerable.Empty<object>())
				.Concat(dependency.Services.Select(type => built[type]))
				.ToArray();
			var array = Array.CreateInstance(dependency.ElementType, items.Length);
			items.CopyTo(array, 0);
			return array;
		}

		private StartupError Report(string source, Exception ex) {
			ex = StartupException.Unwrap(ex);
			logger.WriteError(source, ex);
			return new StartupError(source, ex);
		}

		private StartupResult<TRoot> Fail<TRoot>(IReadOnlyList<StartupError> errors) {
			Dispose();
			return new StartupResult<TRoot>.Failed(errors);
		}

		/// <summary>Disposes constructed services in reverse order, reporting failures before disposing the logger.</summary>
		public void Dispose() {
			if (disposed) return;
			disposed = true;
			// Keep dependencies and the logger available while their consumers are being disposed.
			for (int i = constructed.Count - 1; i >= 0; i--) {
				try {
					constructed[i].Dispose();
				} catch (Exception ex) {
					logger.WriteError($"{constructed[i].GetType().Name}.Dispose", ex);
				}
			}
			constructed.Clear();
			built.Clear();
			// The logger stays alive for all disposal diagnostics and closes last.
			loggerService.Dispose();
		}
	}

	internal static class StartupException {
		internal static Exception Unwrap(Exception ex) =>
			ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
	}
}
