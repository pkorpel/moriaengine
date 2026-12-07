using System;
using SteamEngine.Common;
using System.Collections.Generic;
using System.Linq;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.TriggerGroups {
	/// <summary>Registers a constructed trigger group for the current script generation.</summary>
	internal interface ICompiledTriggerGroupsRegistrar {
		/// <summary>Registers a group or speech, or throws if its name is taken.</summary>
		void Register(TriggerGroup group);
	}

	/// <summary>
	/// Constructs and registers compiled trigger groups and speech in the loaded script assemblies, and removes only those
	/// groups when the scripts unload. The core's groups belong to <see cref="CoreCompiledTriggerGroupsRegistrar"/> and stay.
	/// </summary>
	internal sealed class CompiledTriggerGroupsRegistrar(IScriptsClassManager classes, ITriggerGroupCatalog catalog, ILogger log) :
			IScriptService, ICompiledTriggerGroupsRegistrar {
		private readonly List<TriggerGroup> groups = [];

		/// <summary>
		/// Constructs and registers the groups, logging and skipping taken names. Main lists this service before the
		/// script files service, so the groups exist before any section or def refers to them.
		/// </summary>
		public void Init() => CompiledTriggerGroups.Register(classes.ConcreteScriptSubclassesOf<CompiledTriggerGroup>(),
			classes.ConcreteScriptSubclassesOf<AbstractSpeech>(), catalog, log, this.groups);

		/// <summary>Registers a constructed group and records it for generation cleanup, or throws on a duplicate.</summary>
		public void Register(TriggerGroup group) {
			ArgumentNullException.ThrowIfNull(group);
			if (!catalog.TryAdd(group)) {
				throw new InvalidOperationException($"{group.GetType().FullName}: Script '{group.Defname}' already exists; Cannot create a TriggerGroup with the same name.");
			}
			this.groups.Add(group);
		}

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
	internal sealed class CoreCompiledTriggerGroupsRegistrar(ICoreClassManager classes, ITriggerGroupCatalog catalog, ILogger log) : ICoreService, IDisposable {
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
				// Record successful registrations so a partial load can be disposed.
				TryAdd(group, catalog, log, added);
			}
		}

		/// <summary>Registers and records one group, or logs a taken name without taking ownership.</summary>
		internal static bool TryAdd(TriggerGroup group, ITriggerGroupCatalog catalog, ILogger log, List<TriggerGroup> added) {
			ArgumentNullException.ThrowIfNull(group);
			if (!catalog.TryAdd(group)) {
				log.WriteError($"{group.GetType().FullName}: Script '{group.Defname}' already exists; Cannot create a TriggerGroup with the same name.");
				return false;
			}
			added.Add(group);
			return true;
		}

		/// <summary>Constructs speech with a public parameterless constructor; others register through <see cref="IScriptBootstrap"/>.</summary>
		private static IEnumerable<AbstractSpeech> ConstructSpeeches(Type type) =>
			type.GetConstructor(Type.EmptyTypes) != null ? ClassManager.ConstructInstances<AbstractSpeech>([type]) : [];
	}
}
