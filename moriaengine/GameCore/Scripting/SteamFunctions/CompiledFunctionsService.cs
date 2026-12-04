using System;
using System.Collections.Generic;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.SteamFunctions {
	/// <summary>
	/// Constructs and registers the compiled function holders in the loaded script assemblies, and removes only
	/// those holders when the scripts unload. The core's holders belong to <see cref="FunctionRegistry"/> and stay.
	/// </summary>
	internal sealed class CompiledFunctionsService(IScriptsClassManager classes, IFunctionRegistry registry, ILogger log) : IScriptService {
		private readonly List<ScriptHolder> holders = [];

		/// <summary>
		/// Constructs and registers the holders, logging and skipping duplicate function names. A holder without a public
		/// parameterless constructor, or whose constructor throws, fails the load.
		/// </summary>
		public void Init() => CompiledHolders.Register(classes.ConcreteScriptSubclassesOf<CompiledScriptHolder>(), registry, log, this.holders);

		/// <summary>Removes the holders registered by this generation, including a partial load.</summary>
		public void Dispose() {
			foreach (var holder in this.holders) registry.Remove(holder);
			this.holders.Clear();
		}
	}

	internal static class CompiledHolders {
		/// <summary>
		/// Constructs holders with public parameterless constructors and registers them. Logs duplicate names,
		/// fails for missing or throwing constructors, and records successful registrations when a generation owns them.
		/// </summary>
		internal static void Register(IEnumerable<Type> types, IFunctionRegistry registry, ILogger log, List<ScriptHolder> owned = null) {
			foreach (var holder in ClassManager.ConstructInstances<CompiledScriptHolder>(types)) {
				// Add only after construction succeeds; record each addition so partial loads can be disposed.
				if (registry.TryAdd(holder)) {
					owned?.Add(holder);
				} else {
					log.WriteError($"{holder.GetType().FullName}: ScriptHolder '{holder.Name}' already exists; Cannot create a new one with the same name.");
				}
			}
		}
	}
}
