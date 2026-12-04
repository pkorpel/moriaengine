using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.SteamFunctions {
	/// <summary>The case-insensitive table of compiled and LScript functions, published on <c>Service&lt;IFunctionRegistry&gt;</c>.</summary>
	public interface IFunctionRegistry {
		/// <summary>The function registered under <paramref name="name"/>, ignoring case, or null.</summary>
		ScriptHolder Find(string name);

		/// <summary>Every registered function.</summary>
		IEnumerable<ScriptHolder> All { get; }

		/// <summary>Adds the holder if its name is free and returns true; a duplicate returns false and the earlier holder stays.</summary>
		bool TryAdd(ScriptHolder holder);

		/// <summary>Removes this exact holder; a different holder registered under its name stays.</summary>
		void Remove(ScriptHolder holder);
	}

	/// <summary>
	/// Owns the case-insensitive name table for compiled and LScript functions. Core holders live for the process;
	/// script services add their own holders and remove them when their generation unloads.
	/// </summary>
	internal sealed class FunctionRegistry(CoreClassManager classes, ILogger log) : ICoreService, IFunctionRegistry, IDisposable {
		private readonly ConcurrentDictionary<string, ScriptHolder> functionsByName = new(StringComparer.OrdinalIgnoreCase);

		/// <summary>Registers the core's compiled holders, then publishes this registry for legacy lookups.</summary>
		public void Init() {
			CompiledHolders.Register(classes.ConcreteSubclassesOf<CompiledScriptHolder>(), this, log);
			Service<IFunctionRegistry>.Register(this);
		}

		public ScriptHolder Find(string name) => this.functionsByName.GetValueOrDefault(name);

		public IEnumerable<ScriptHolder> All => this.functionsByName.Values;

		/// <summary>Adds the holder if its name is free; a duplicate leaves the earlier holder in place.</summary>
		public bool TryAdd(ScriptHolder holder) => this.functionsByName.TryAdd(holder.Name, holder);

		/// <summary>Removes this exact holder; a different holder registered under its name stays.</summary>
		public void Remove(ScriptHolder holder) => this.functionsByName.TryRemove(new KeyValuePair<string, ScriptHolder>(holder.Name, holder));

		/// <summary>Withdraws the legacy lookup and clears the process's remaining functions.</summary>
		public void Dispose() {
			Service<IFunctionRegistry>.Unregister(this);
			this.functionsByName.Clear();
		}
	}
}
