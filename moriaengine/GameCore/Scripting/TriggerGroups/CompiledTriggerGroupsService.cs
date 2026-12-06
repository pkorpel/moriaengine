using System;
using System.Collections.Generic;
using System.Linq;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.TriggerGroups {
	/// <summary>
	/// Constructs and registers compiled trigger groups and speech in the loaded script assemblies, and removes only those
	/// groups when the scripts unload. The core's groups belong to <see cref="CoreCompiledTriggerGroupsService"/> and stay.
	/// </summary>
	internal sealed class CompiledTriggerGroupsService(IScriptsClassManager classes, ITriggerGroupCatalog catalog, ILogger log) : IScriptService {
		private readonly List<TriggerGroup> groups = [];

		/// <summary>
		/// Constructs and registers the groups, logging and skipping taken names. Main lists this service before the
		/// script files service, so the groups exist before any section or def refers to them.
		/// </summary>
		public void Init() => CompiledTriggerGroups.Register(classes.ConcreteScriptSubclassesOf<CompiledTriggerGroup>(),
			classes.ConcreteScriptSubclassesOf<AbstractSpeech>(), catalog, log, this.groups);

		/// <summary>Removes the groups registered by this generation, including a partial load.</summary>
		public void Dispose() {
			foreach (var group in this.groups) catalog.Remove(group);
			this.groups.Clear();
		}
	}

	/// <summary>
	/// Constructs and registers compiled trigger groups and speech of the core assemblies for the life of the process, and
	/// removes them when the core stops. Core services start before any script load, so script groups can't take their names.
	/// </summary>
	internal sealed class CoreCompiledTriggerGroupsService(ICoreClassManager classes, ITriggerGroupCatalog catalog, ILogger log) : ICoreService, IDisposable {
		private readonly List<TriggerGroup> groups = [];

		/// <summary>Constructs and registers the core's groups, logging and skipping taken names.</summary>
		public void Init() => CompiledTriggerGroups.Register(classes.ConcreteSubclassesOf<CompiledTriggerGroup>(),
			classes.ConcreteSubclassesOf<AbstractSpeech>(), catalog, log, this.groups);

		/// <summary>Removes the core's groups.</summary>
		public void Dispose() {
			foreach (var group in this.groups) catalog.Remove(group);
			this.groups.Clear();
		}
	}

	internal static class CompiledTriggerGroups {
		/// <summary>
		/// Registers compiled groups and speech, logging taken names and recording each addition in
		/// <paramref name="added"/>. A construction error fails the load.
		/// </summary>
		internal static void Register(IEnumerable<Type> groupTypes, IEnumerable<Type> speechTypes, ITriggerGroupCatalog catalog,
				ILogger log, List<TriggerGroup> added) {
			foreach (var group in ClassManager.ConstructInstances<TriggerGroup>(groupTypes).Concat(speechTypes.SelectMany(ConstructSpeeches))) {
				// Add only after construction succeeds; record each addition so a partial load can be disposed.
				if (catalog.TryAdd(group)) {
					added.Add(group);
				} else {
					log.WriteError($"{group.GetType().FullName}: Script '{group.Defname}' already exists; Cannot create a TriggerGroup with the same name.");
				}
			}
		}

		/// <summary>Constructs speech with a public parameterless constructor; others register through <see cref="IScriptBootstrap"/>.</summary>
		private static IEnumerable<AbstractSpeech> ConstructSpeeches(Type type) =>
			type.GetConstructor(Type.EmptyTypes) != null ? ClassManager.ConstructInstances<AbstractSpeech>([type]) : [];
	}
}
