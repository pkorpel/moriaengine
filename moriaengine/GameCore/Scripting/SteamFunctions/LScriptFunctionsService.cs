using System;
using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.LScript;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.SteamFunctions {
	/// <summary>
	/// Loads the <c>[function name]</c> sections of the script files into <see cref="FunctionRegistry"/>. A holder
	/// keeps its identity across a resync of its file: unloading the file only empties it, and loading the function
	/// again compiles the same holder, so compiled code referring to it stays valid. Unloading the scripts removes
	/// every holder this service registered. Sections are loaded and unloaded one at a time, so it needs no locking.
	/// </summary>
	internal sealed class LScriptFunctionsService(IFunctionRegistry registry, ILogger log) : IScriptService, IScriptSectionHandler {
		// A compile failure can leave a holder unloaded while its file still owns the name; track file claims separately
		// from IsUnloaded so another duplicate cannot take over. Unloading releases the claim but keeps the holder for reuse.
		private readonly HashSet<LScriptHolder> owned = [];
		private readonly HashSet<LScriptHolder> claimed = [];
		private readonly Dictionary<string, List<LScriptHolder>> holdersByFile = new(StringComparer.Ordinal);

		public IReadOnlyCollection<string> SectionTypes { get; } = ["function"];

		public bool StartsAsScript(string sectionType) => StringComparer.OrdinalIgnoreCase.Equals(sectionType, "function");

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

			// Reuse this service's unclaimed holder; any other function with the name is a duplicate.
			var existing = registry.Find(trigger.TriggerName);
			if (existing is LScriptHolder holder && owned.Contains(holder) && !claimed.Contains(holder)) {
				Claim(holder, file);
				holder.Compile(trigger);
				return;
			}
			if (existing != null) {
				LogDuplicate(section);
				return;
			}

			// A new holder compiles in its constructor.
			var created = new LScriptHolder(trigger);
			if (!registry.TryAdd(created)) {
				LogDuplicate(section);
				return;
			}
			owned.Add(created);
			Claim(created, file);
		}

		/// <summary>Empties the functions of <paramref name="file"/>; they stay registered until loaded again or the scripts unload.</summary>
		public void Unload(string file) {
			if (!holdersByFile.Remove(file, out var holders)) return;
			foreach (var holder in holders) {
				holder.Unload();
				claimed.Remove(holder);
			}
		}

		/// <summary>Functions are never part of region recovery.</summary>
		public void LoadForRecovery(string file, PropsSection section) =>
			throw new NotSupportedException("Function sections are not reloaded for recovery.");

		public void LoadingStarted(ScriptLoadingRoute route) { }

		// A function removed from the scripts stays registered and unloaded, so running it reports that it is unloaded.
		public void LoadingFinished(ScriptLoadingRoute route) { }

		/// <summary>Unloads and removes every holder this service registered.</summary>
		public void Dispose() {
			foreach (var holder in owned) {
				holder.Unload();
				registry.Remove(holder);
			}
			owned.Clear();
			claimed.Clear();
			holdersByFile.Clear();
		}

		/// <summary>Records <paramref name="holder"/> as loaded from <paramref name="file"/>.</summary>
		private void Claim(LScriptHolder holder, string file) {
			claimed.Add(holder);
			if (!holdersByFile.TryGetValue(file, out var holders)) {
				holders = [];
				holdersByFile.Add(file, holders);
			}
			holders.Add(holder);
		}

		private void LogDuplicate(PropsSection section) =>
			log.WriteError("Function " + LogStr.Ident(section.HeaderName) + " already exists!",
				section.Filename, section.HeaderLine);
	}
}
