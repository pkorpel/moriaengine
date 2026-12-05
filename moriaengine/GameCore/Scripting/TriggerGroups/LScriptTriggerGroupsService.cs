using System;
using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.TriggerGroups {
	/// <summary>
	/// Loads the <c>[typedef]</c>, <c>[triggergroup]</c>, <c>[events]</c> and <c>[event]</c> sections of the script files
	/// into <see cref="ITriggerGroupCatalog"/>. A group keeps its identity across a resync of its file: unloading the
	/// file only empties it, and loading the section again fills the same group, so things holding it run the new
	/// triggers. Unloading the scripts removes every group this service registered. Sections are loaded and unloaded
	/// one at a time, so it needs no locking.
	/// </summary>
	internal sealed class LScriptTriggerGroupsService(ITriggerGroupCatalog catalog, IScriptCatalog scripts, ILogger log) :
			IScriptService, IScriptSectionHandler {
		// A group stays owned after its file unloads, for reuse; a claim says a loaded file defines it now, so another
		// section of the same name is a duplicate even while the group is empty.
		private readonly HashSet<ScriptedTriggerGroup> owned = [];
		private readonly HashSet<ScriptedTriggerGroup> claimed = [];
		private readonly Dictionary<string, List<ScriptedTriggerGroup>> groupsByFile = new(StringComparer.Ordinal);

		public IReadOnlyCollection<string> SectionTypes { get; } = ["typedef", "triggergroup", "events", "event"];

		// The body is a list of triggers, each read as code by the parser.
		public bool StartsAsScript(string sectionType) => false;

		public void Init() { }

		/// <summary>
		/// Loads the section's triggers into its group: the same group when this service has it and its file was
		/// unloaded, otherwise a new one. A name taken by any other script is logged and skipped, leaving that script as it is.
		/// </summary>
		public void Load(string file, PropsSection section) {
			string name = section.HeaderName;

			// Reuse this service's unclaimed group; any other script with the name is a duplicate.
			var existing = scripts.Find(name);
			if (existing is ScriptedTriggerGroup group && this.owned.Contains(group) && !this.claimed.Contains(group)) {
				this.Claim(group, file);
				group.LoadTriggers(section);
				return;
			}
			if (existing != null) {
				LogDuplicate(section);
				return;
			}

			// A new group is registered only once its triggers are loaded.
			var created = new ScriptedTriggerGroup(name);
			created.LoadTriggers(section);
			if (!catalog.TryAdd(created)) {
				LogDuplicate(section);
				return;
			}
			this.owned.Add(created);
			this.Claim(created, file);
		}

		/// <summary>Empties the groups of <paramref name="file"/>; they stay registered until loaded again or the scripts unload.</summary>
		public void Unload(string file) {
			if (!this.groupsByFile.Remove(file, out var groups)) return;
			foreach (var group in groups) {
				group.Unload();
				this.claimed.Remove(group);
			}
		}

		/// <summary>Trigger groups are never part of region recovery.</summary>
		public void LoadForRecovery(string file, PropsSection section) =>
			throw new NotSupportedException("Trigger group sections are not reloaded for recovery.");

		public void LoadingStarted(ScriptLoadingRoute route) { }

		// A group removed from the scripts stays registered and unloaded, so running it reports that it is unloaded.
		public void LoadingFinished(ScriptLoadingRoute route) { }

		/// <summary>Removes every group this service registered, then unloads them.</summary>
		public void Dispose() {
			// Remove first: withdrawing a *_global group runs its @unAssign, which an unloaded group can't.
			foreach (var group in this.owned) catalog.Remove(group);
			foreach (var group in this.owned) group.Unload();
			this.owned.Clear();
			this.claimed.Clear();
			this.groupsByFile.Clear();
		}

		/// <summary>Records <paramref name="group"/> as loaded from <paramref name="file"/>.</summary>
		private void Claim(ScriptedTriggerGroup group, string file) {
			this.claimed.Add(group);
			if (!this.groupsByFile.TryGetValue(file, out var groups)) {
				groups = [];
				this.groupsByFile.Add(file, groups);
			}
			groups.Add(group);
		}

		private void LogDuplicate(PropsSection section) =>
			log.WriteError("TriggerGroup " + LogStr.Ident(section.HeaderName) + " defined multiple times.",
				section.Filename, section.HeaderLine);
	}
}
