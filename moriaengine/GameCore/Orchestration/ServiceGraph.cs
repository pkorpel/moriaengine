using System;
using SteamEngine.Common;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SteamEngine.Orchestration {
	// How planning decided to satisfy one constructor parameter; activation only looks the value up.
	internal abstract record Dependency;
	internal sealed record SettingsDependency(Type Type) : Dependency;
	internal sealed record InstanceDependency(object Value) : Dependency;
	internal sealed record ServiceDependency(Type Type) : Dependency;
	// Instances are already running (the logger, and core services for a script consumer); services start in this plan.
	internal sealed record CollectionDependency(Type ElementType, IReadOnlyList<object> Instances, IReadOnlyList<Type> Services) : Dependency;

	// Candidates are only what may be started; a requested root decides what actually is.
	internal sealed class ServiceGraph {
		internal sealed record Plan(Type Type, ConstructorInfo Constructor, IReadOnlyList<Dependency> Arguments);

		internal sealed record ActivationPlan(IReadOnlyList<Plan> Services, Plan Root) {
			// Logger settings belong to phase zero; each remaining settings type is loaded only once.
			internal IEnumerable<Type> SettingsTypes => Services.Append(Root)
				.SelectMany(plan => plan.Arguments).OfType<SettingsDependency>()
				.Select(dependency => dependency.Type)
				.Where(type => type != typeof(LoggerConfiguration))
				.Distinct();
		}

		private readonly Type marker;
		private readonly ILogger logger;
		private readonly object[] externals;
		private readonly List<Type> candidates;
		// Script graphs only: the settings core startup loaded, and its running services, in start order.
		private readonly IReadOnlyDictionary<Type, object> coreSettings;
		private readonly IReadOnlyList<object> coreServices;

		/// <summary>Finds concrete core services in the supplied assemblies; script services there are left for script discovery.</summary>
		internal static IReadOnlyList<Type> DiscoverCore(params Assembly[] assemblies) => Discover(typeof(ICoreService), assemblies);

		/// <summary>Finds concrete script services in the supplied assemblies; core services there are ignored.</summary>
		internal static IReadOnlyList<Type> DiscoverScripts(params Assembly[] assemblies) => Discover(typeof(IScriptService), assemblies);

		/// <summary>Finds concrete settings types in the supplied assemblies.</summary>
		internal static IReadOnlyList<Type> DiscoverSettings(params Assembly[] assemblies) => Discover(typeof(ICoreSettings), assemblies);

		/// <summary>Checks that every settings candidate is a concrete, non-generic <see cref="ICoreSettings"/> class.</summary>
		internal static IReadOnlyList<Type> CheckSettingsCandidates(IEnumerable<Type> candidates) {
			ArgumentNullException.ThrowIfNull(candidates);
			var list = candidates.Distinct().ToList();
			foreach (var type in list) {
				if (type == null || !type.IsClass || type.IsAbstract || type.ContainsGenericParameters
						|| !typeof(ICoreSettings).IsAssignableFrom(type)) {
					throw new ArgumentException($"{type} is not a concrete {nameof(ICoreSettings)} class.", nameof(candidates));
				}
			}
			return list;
		}

		private static IReadOnlyList<Type> Discover(Type marker, Assembly[] assemblies) {
			ArgumentNullException.ThrowIfNull(assemblies);
			return assemblies
				.SelectMany(a => a.GetTypes())
				.Where(t => t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters && marker.IsAssignableFrom(t))
				.Select(CheckSingleMarker)
				.OrderBy(t => t.FullName, StringComparer.Ordinal)
				.ToList();
		}

		/// <summary>Records the candidate core services; nothing is planned until a root is requested.</summary>
		internal ServiceGraph(IEnumerable<Type> candidates, ILogger logger, object[] externals)
			: this(typeof(ICoreService), candidates, logger, externals, null, []) {
		}

		/// <summary>
		/// Records the candidate script services of one script load. Core services and the settings core startup loaded
		/// are reused as running instances; no new settings are read for scripts.
		/// </summary>
		internal static ServiceGraph ForScripts(IEnumerable<Type> candidates, ILogger logger, object[] externals,
				IReadOnlyDictionary<Type, object> coreSettings, IReadOnlyList<object> coreServices) {
			ArgumentNullException.ThrowIfNull(coreSettings);
			ArgumentNullException.ThrowIfNull(coreServices);
			return new ServiceGraph(typeof(IScriptService), candidates, logger, externals, coreSettings, coreServices);
		}

		private ServiceGraph(Type marker, IEnumerable<Type> candidates, ILogger logger, object[] externals,
				IReadOnlyDictionary<Type, object> coreSettings, IReadOnlyList<object> coreServices) {
			ArgumentNullException.ThrowIfNull(candidates);
			this.marker = marker;
			this.logger = logger;
			this.externals = externals;
			this.coreSettings = coreSettings;
			this.coreServices = coreServices;
			// Discovery may include LoggerService, but it is always owned and started by phase zero.
			this.candidates = candidates.Distinct().Where(t => t != typeof(LoggerService)).ToList();
			foreach (var type in this.candidates) {
				if (!marker.IsAssignableFrom(type)) throw new ArgumentException($"{type} is not an {marker.Name}.");
				CheckSingleMarker(type);
			}
		}

		private static Type CheckSingleMarker(Type type) {
			if (typeof(ICoreService).IsAssignableFrom(type) && typeof(IScriptService).IsAssignableFrom(type)) {
				throw new ArgumentException($"{type} can't be both an {nameof(ICoreService)} and an {nameof(IScriptService)}.");
			}
			return type;
		}

		/// <summary>
		/// Plans the services <paramref name="root"/>'s constructor needs, transitively, in dependency order. With
		/// <paramref name="allCandidates"/> every candidate is planned too; otherwise candidates outside the root's
		/// closure are never inspected. Throws when the plan can't be started.
		/// </summary>
		internal ActivationPlan PlanFor(Type root, bool allCandidates) {
			ArgumentNullException.ThrowIfNull(root);
			if (!root.IsClass || root.IsAbstract) throw new ArgumentException($"{root} must be a concrete class.");
			// A root receives services; making it one would leave nothing to own and dispose it.
			if (typeof(ICoreService).IsAssignableFrom(root) || typeof(IScriptService).IsAssignableFrom(root)) {
				throw new ArgumentException($"{root} is a service, not a root.");
			}

			var ordered = new List<Plan>();
			// A false entry marks an active DFS branch, so revisiting it identifies a cycle.
			var done = new Dictionary<Type, bool>();
			void Visit(Type type) {
				if (done.TryGetValue(type, out bool finished)) {
					if (!finished) throw new InvalidOperationException($"Dependency cycle through {type}.");
					return;
				}
				done[type] = false;
				var plan = Build(type, Visit);
				done[type] = true;
				// Add the service only after all of its dependencies have been visited.
				ordered.Add(plan);
			}
			if (allCandidates) candidates.ForEach(Visit);
			var rootPlan = Build(root, Visit);
			return new ActivationPlan(ordered, rootPlan);
		}

		private Plan Build(Type type, Action<Type> visit) {
			var constructor = SingleConstructor(type);
			var arguments = constructor.GetParameters().Select(p => Choose(type, p, visit)).ToList();
			return new Plan(type, constructor, arguments);
		}

		/// <summary>
		/// Chooses one parameter's source, in order: settings, the logger, an external, a collection, a running core
		/// service or a candidate. Externals stop traversal. A collection holds the logger when it matches, then every
		/// matching running core service, then every matching candidate; individual externals are never added to it,
		/// but an external that is itself the collection replaces it.
		/// </summary>
		private Dependency Choose(Type consumer, ParameterInfo parameter, Action<Type> visit) {
			var type = parameter.ParameterType;
			if (typeof(ICoreSettings).IsAssignableFrom(type)) {
				// Scripts reuse what core startup loaded; reading new settings would need the config store again.
				if (coreSettings != null && !coreSettings.ContainsKey(type)) {
					throw new InvalidOperationException(
						$"{consumer} needs {type} ({parameter.Name}), which the core services did not load; scripts can only reuse core settings.");
				}
				return new SettingsDependency(type);
			}
			// Core outlives every script load, so it can never hold a script service.
			if (marker == typeof(ICoreService) && typeof(IScriptService).IsAssignableFrom(type)) {
				throw new InvalidOperationException(
					$"{consumer} needs script service {type} ({parameter.Name}); core never depends on script services.");
			}
			RequireServiceInterface(consumer, parameter, type);
			if (type.IsInstanceOfType(logger)) return new InstanceDependency(logger);
			if (TryGetEnumerableElementType(type, out var elementType)) {
				RequireServiceInterface(consumer, parameter, elementType);
			}

			var external = Single(externals.Where(type.IsInstanceOfType), consumer, parameter, "externals");
			if (external != null) return new InstanceDependency(external);

			if (elementType != null) {
				// Every matching service must start before the consumer. An empty collection is almost certainly
				// a missing candidate, so it fails startup early.
				var services = FindServices(elementType).ToList();
				var instances = new[] { logger }.Concat(coreServices).Where(elementType.IsInstanceOfType).ToList();
				if (services.Count == 0 && instances.Count == 0) {
					throw new InvalidOperationException(
						$"{consumer} needs {type} ({parameter.Name}), but no service implements {elementType}.");
				}
				services.ForEach(visit);
				return new CollectionDependency(elementType, instances, services);
			}

			// A running core service and a candidate are equally ambiguous for a script consumer.
			var running = coreServices.Where(type.IsInstanceOfType).Take(2).ToList();
			var candidate = FindServices(type).Take(2).ToList();
			if (running.Count + candidate.Count > 1) {
				throw new InvalidOperationException(
					$"{consumer} needs {type} ({parameter.Name}), which more than one of the services implement.");
			}
			if (running.Count == 1) return new InstanceDependency(running[0]);
			if (candidate.Count == 0) {
				throw new InvalidOperationException($"{consumer} needs {type} ({parameter.Name}), which no service implements.");
			}
			visit(candidate[0]);
			return new ServiceDependency(candidate[0]);
		}

		/// <summary>Rejects a dependency naming a service class, including a collection element, rather than its interface.</summary>
		private static void RequireServiceInterface(Type consumer, ParameterInfo parameter, Type type) {
			if (!type.IsInterface && (typeof(ICoreService).IsAssignableFrom(type) || typeof(IScriptService).IsAssignableFrom(type))) {
				throw new InvalidOperationException(
					$"{consumer} needs concrete service {type} ({parameter.Name}); depend on a service interface instead.");
			}
		}

		private static T Single<T>(IEnumerable<T> matches, Type consumer, ParameterInfo parameter, string kind) where T : class {
			var list = matches.Take(2).ToList();
			if (list.Count > 1) {
				throw new InvalidOperationException(
					$"{consumer} needs {parameter.ParameterType} ({parameter.Name}), which more than one of the {kind} implement.");
			}
			return list.SingleOrDefault();
		}

		private IEnumerable<Type> FindServices(Type type) => candidates.Where(type.IsAssignableFrom);

		/// <summary>Identifies the element type of a supported enumerable dependency.</summary>
		private static bool TryGetEnumerableElementType(Type type, out Type elementType) {
			if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>)) {
				elementType = type.GetGenericArguments()[0];
				return true;
			}
			elementType = null;
			return false;
		}

		private static ConstructorInfo SingleConstructor(Type type) {
			// A record's compiler-generated copy constructor is not an injection constructor.
			bool isRecord = type.GetMethod("<Clone>$", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) != null;
			var constructors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
				.Where(c => !(isRecord && c.GetParameters() is [{ ParameterType: var p }] && p == type))
				.ToList();
			if (constructors.Count != 1) throw new ArgumentException($"{type} must have exactly one constructor.");
			return constructors[0];
		}
	}
}
