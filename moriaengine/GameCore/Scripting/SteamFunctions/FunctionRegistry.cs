using System;
using System.Collections.Generic;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.SteamFunctions {
	/// <summary>
	/// The lookup of steam functions by name. Core code reads it. It registers the core's own compiled functions
	/// for the whole process; the services of each script load add theirs and remove them when unloaded. It wraps
	/// <see cref="ScriptHolder"/>'s registry, which generated holders' constructors register into.
	/// </summary>
	internal sealed class FunctionRegistry(CoreClassManager classes, ILogger log) : ICoreService, IDisposable {
		private readonly List<ScriptHolder> coreHolders = [];

		/// <summary>Constructs the core's compiled holders; they stay registered across script reloads.</summary>
		public void Init() => CompiledHolders.Construct(classes.ConcreteSubclassesOf<CompiledScriptHolder>(), coreHolders, log);

		public ScriptHolder Find(string name) => ScriptHolder.GetFunction(name);

		public IEnumerable<ScriptHolder> All => ScriptHolder.AllFunctions;

		/// <summary>Removes this exact holder; a different holder registered under its name stays.</summary>
		public void Remove(ScriptHolder holder) => ScriptHolder.UnregisterFunction(holder);

		public void Dispose() {
			foreach (var holder in coreHolders) Remove(holder);
			coreHolders.Clear();
		}
	}
}
