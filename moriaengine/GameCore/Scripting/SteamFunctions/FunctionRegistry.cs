using System;
using System.Collections.Generic;
using System.Linq;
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
	/// Owns the case-insensitive name table for compiled and LScript functions. The services that make the holders add
	/// them and remove them again: the core's compiled holders for the process, script holders for their generation.
	/// Not thread-safe: functions are added and removed one at a time while scripts load and unload.
	/// </summary>
	internal sealed class FunctionRegistry : ICoreService, IFunctionRegistry, IDisposable {
		private readonly Dictionary<string, ScriptHolder> functionsByName = new(StringComparer.OrdinalIgnoreCase);

		public void Init() { }

		public ScriptHolder Find(string name) => this.functionsByName.GetValueOrDefault(name);

		public IEnumerable<ScriptHolder> All => this.functionsByName.Values.ToArray();

		/// <summary>Adds the holder if its name is free; a duplicate leaves the earlier holder in place.</summary>
		public bool TryAdd(ScriptHolder holder) => this.functionsByName.TryAdd(holder.Name, holder);

		/// <summary>Removes this exact holder; a different holder registered under its name stays.</summary>
		public void Remove(ScriptHolder holder) =>
			((ICollection<KeyValuePair<string, ScriptHolder>>) this.functionsByName).Remove(new KeyValuePair<string, ScriptHolder>(holder.Name, holder));

		/// <summary>Clears the process's remaining functions.</summary>
		public void Dispose() => this.functionsByName.Clear();
	}
}
