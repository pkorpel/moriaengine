using System;
using System.Collections.Generic;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.TriggerGroups {
	/// <summary>
	/// Constructs and registers the compiled trigger groups in the loaded script assemblies, and removes only those
	/// groups when the scripts unload. The core's groups belong to <see cref="CoreCompiledTriggerGroupsService"/> and stay.
	/// </summary>
	internal sealed class CompiledTriggerGroupsService(IScriptsClassManager classes, ITriggerGroupCatalog catalog, ILogger log) : IScriptService {
		private readonly List<TriggerGroup> groups = [];

		/// <summary>
		/// Constructs and registers the groups, logging and skipping taken names. A group without a public parameterless
		/// constructor, or whose constructor throws, fails the load. Main lists this service before the script files
		/// service, so the groups exist before any section or def refers to them.
		/// </summary>
		public void Init() => CompiledTriggerGroups.Register(classes.ConcreteScriptSubclassesOf<CompiledTriggerGroup>(), catalog, log, this.groups);

		/// <summary>Removes the groups registered by this generation, including a partial load.</summary>
		public void Dispose() {
			foreach (var group in this.groups) catalog.Remove(group);
			this.groups.Clear();
		}
	}

	/// <summary>
	/// Constructs and registers the compiled trigger groups of the core assemblies for the life of the process, and
	/// removes them when the core stops. Core services start before any script load, so script groups can't take their names.
	/// </summary>
	internal sealed class CoreCompiledTriggerGroupsService(ICoreClassManager classes, ITriggerGroupCatalog catalog, ILogger log) : ICoreService, IDisposable {
		private readonly List<TriggerGroup> groups = [];

		/// <summary>Constructs and registers the core's groups, logging and skipping taken names.</summary>
		public void Init() => CompiledTriggerGroups.Register(classes.ConcreteSubclassesOf<CompiledTriggerGroup>(), catalog, log, this.groups);

		/// <summary>Removes the core's groups.</summary>
		public void Dispose() {
			foreach (var group in this.groups) catalog.Remove(group);
			this.groups.Clear();
		}
	}

	internal static class CompiledTriggerGroups {
		/// <summary>
		/// Constructs compiled trigger groups with public parameterless constructors and adds them to the catalog. Logs
		/// taken names, fails for missing or throwing constructors, and records each group added in <paramref name="added"/>.
		/// </summary>
		internal static void Register(IEnumerable<Type> types, ITriggerGroupCatalog catalog, ILogger log, List<TriggerGroup> added) {
			foreach (var group in ClassManager.ConstructInstances<CompiledTriggerGroup>(types)) {
				// Add only after construction succeeds; record each addition so a partial load can be disposed.
				if (catalog.TryAdd(group)) {
					added.Add(group);
				} else {
					log.WriteError($"{group.GetType().FullName}: Script '{group.Defname}' already exists; Cannot create a TriggerGroup with the same name.");
				}
			}
		}
	}
}
