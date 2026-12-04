using System;
using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.LScript;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// Loads the <c>[function name]</c> sections of the script files into <see cref="FunctionRegistry"/>. A holder
	/// keeps its identity across a resync of its file: unloading the file only empties it, and loading the function
	/// again compiles the same holder, so compiled code referring to it stays valid. Unloading the scripts removes
	/// every holder this service registered.
	/// This is a prototype; production uses <see cref="ScriptLoader"/> until the script-file service is available.
	/// </summary>
	internal sealed class LScriptFunctionsService(FunctionRegistry registry, ILogger log) : IScriptService, IScriptSectionHandler {
		private readonly object sync = new();
		// Every holder this service registered, and the file each currently loaded one came from.
		private readonly HashSet<LScriptHolder> owned = [];
		private readonly Dictionary<LScriptHolder, string> fileOf = [];

		public IReadOnlyCollection<string> SectionTypes { get; } = ["function"];

		public bool StartsAsScript => true;

		public void Init() { }

		/// <summary>
		/// Compiles the function into its holder: the same holder when this service has it and its file was unloaded,
		/// otherwise a new one. A name taken by any other function is logged and skipped, leaving that function as it is.
		/// </summary>
		public void Load(string file, PropsSection section) {
			if (section.TriggerCount > 1) {
				log.WriteWarning("Triggers in a function are nonsensual (and ignored).", section.Filename, section.HeaderLine);
			}
			var trigger = section.GetTrigger(0);

			// Claim the holder under the lock, then compile it.
			LScriptHolder reused = null;
			lock (sync) {
				var existing = registry.Find(trigger.TriggerName);
				if (existing is LScriptHolder holder && owned.Contains(holder) && !fileOf.ContainsKey(holder)) {
					fileOf.Add(holder, file);
					reused = holder;
				} else if (existing != null) {
					LogDuplicate(section);
					return;
				}
			}
			if (reused != null) {
				reused.Compile(trigger);
				return;
			}

			// A new holder compiles in its constructor; registering it can still lose to another file loading the same name.
			var created = new LScriptHolder(trigger);
			lock (sync) {
				if (registry.Find(trigger.TriggerName) != null) {
					LogDuplicate(section);
					return;
				}
				try {
					created.RegisterAsFunction();
				} catch (ScriptHolder.FunctionAlreadyExistsException) {
					LogDuplicate(section);
					return;
				}
				owned.Add(created);
				fileOf.Add(created, file);
			}
		}

		/// <summary>Empties the functions of <paramref name="file"/>; they stay registered until loaded again or the scripts unload.</summary>
		public void Unload(string file) {
			lock (sync) {
				foreach (var (holder, source) in new List<KeyValuePair<LScriptHolder, string>>(fileOf)) {
					if (source != file) continue;
					holder.Unload();
					fileOf.Remove(holder);
				}
			}
		}

		// A function removed from the scripts stays registered and unloaded, so running it reports that it is unloaded.
		public void LoadingFinished() { }

		/// <summary>Unloads and removes every holder this service registered.</summary>
		public void Dispose() {
			lock (sync) {
				foreach (var holder in owned) {
					holder.Unload();
					registry.Remove(holder);
				}
				owned.Clear();
				fileOf.Clear();
			}
		}

		private void LogDuplicate(PropsSection section) =>
			log.WriteError("Function " + LogStr.Ident(section.HeaderName) + " already exists!",
				section.Filename, section.HeaderLine);
	}
}
