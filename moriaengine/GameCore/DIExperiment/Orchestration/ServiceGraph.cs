using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SteamEngine.DIExperiment {
	// How planning decided to satisfy one constructor parameter; activation only looks the value up.
	internal abstract record Dependency;
	internal sealed record SettingsDependency(Type Type) : Dependency;
	internal sealed record InstanceDependency(object Value) : Dependency;
	internal sealed record ServiceDependency(Type Type) : Dependency;
	internal sealed record CollectionDependency(Type ElementType, bool IncludesLogger, IReadOnlyList<Type> Services) : Dependency;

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

		private readonly ILogger logger;
		private readonly object[] externals;
		private readonly List<Type> candidates;

		/// <summary>Finds concrete services in the explicitly supplied assemblies.</summary>
		internal static IEnumerable<Type> Discover(params Assembly[] assemblies) => assemblies
			.SelectMany(a => a.GetTypes())
			.Where(t => t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters && typeof(ICoreService).IsAssignableFrom(t))
			.OrderBy(t => t.FullName, StringComparer.Ordinal);

		/// <summary>Records the candidate services; nothing is planned until a root is requested.</summary>
		internal ServiceGraph(IEnumerable<Type> candidates, ILogger logger, object[] externals) {
			this.logger = logger;
			this.externals = externals;
			// Discovery may include LoggerService, but it is always owned and started by phase zero.
			this.candidates = candidates.Distinct().Where(t => t != typeof(LoggerService)).ToList();
			foreach (var type in this.candidates) {
				if (!typeof(ICoreService).IsAssignableFrom(type)) throw new ArgumentException($"{type} is not an {nameof(ICoreService)}.");
			}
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
			if (typeof(ICoreService).IsAssignableFrom(root)) throw new ArgumentException($"{root} is a service, not a root.");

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
		/// Chooses one parameter's source, in order: settings, the logger, an external, a collection, a candidate.
		/// Externals stop traversal. A collection holds the logger when it matches, then every matching candidate;
		/// individual externals are never added to it, but an external that is itself the collection replaces it.
		/// </summary>
		private Dependency Choose(Type consumer, ParameterInfo parameter, Action<Type> visit) {
			var type = parameter.ParameterType;
			if (typeof(ICoreSettings).IsAssignableFrom(type)) return new SettingsDependency(type);
			if (type.IsInstanceOfType(logger)) return new InstanceDependency(logger);

			var external = Single(externals.Where(type.IsInstanceOfType), consumer, parameter, "externals");
			if (external != null) return new InstanceDependency(external);

			if (TryGetEnumerableElementType(type, out var elementType)) {
				// Every matching service must start before the consumer. An empty collection is almost certainly
				// a missing candidate, so it fails startup early.
				var services = FindServices(elementType).ToList();
				bool includesLogger = elementType.IsInstanceOfType(logger);
				if (services.Count == 0 && !includesLogger) {
					throw new InvalidOperationException(
						$"{consumer} needs {type} ({parameter.Name}), but no service implements {elementType}.");
				}
				services.ForEach(visit);
				return new CollectionDependency(elementType, includesLogger, services);
			}

			var service = Single(FindServices(type), consumer, parameter, "services")
				?? throw new InvalidOperationException($"{consumer} needs {type} ({parameter.Name}), which no service implements.");
			visit(service);
			return new ServiceDependency(service);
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
