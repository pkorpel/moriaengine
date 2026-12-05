using System;
using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Scripting.TriggerGroups;

namespace SteamEngine.Scripting.Speech {
	/// <summary>Owns the active generation's file-backed speech and keeps its identity across text resync.</summary>
	internal sealed class LScriptSpeechService(IScriptCatalog scripts, ITriggerGroupCatalog catalog) :
			IScriptService, IScriptSectionHandler {
		private readonly HashSet<ScriptedSpeech> owned = [];
		private readonly Dictionary<string, HashSet<ScriptedSpeech>> speechByFile = new(StringComparer.Ordinal);

		public IReadOnlyCollection<string> SectionTypes { get; } = ["speech", "speechdef"];

		public bool StartsAsScript(string sectionType) => false;

		public void Init() { }

		/// <summary>Loads or refills one speech. A name already held by anything else throws.</summary>
		public void Load(string file, PropsSection section) {
			string name = section.HeaderName.ToLowerInvariant();
			var existing = scripts.Find(name);

			// This service's own speech is refilled, keeping its identity for resync.
			if (existing is ScriptedSpeech speech && this.owned.Contains(speech)) {
				LoadSpeech(section, speech);
				this.Track(file, speech);
				return;
			}

			// Load the body before claiming the name.
			if (existing != null) throw DuplicateName(name);
			var created = LoadSpeech(section, new ScriptedSpeech(name));
			if (!catalog.TryAdd(created)) throw DuplicateName(name);
			this.owned.Add(created);
			this.Track(file, created);
		}

		/// <summary>Empties a file's speech; its names stay registered for reuse during resync.</summary>
		public void Unload(string file) {
			if (!this.speechByFile.Remove(file, out var speeches)) return;
			foreach (var speech in speeches) speech.Unload();
		}

		public void LoadForRecovery(string file, PropsSection section) =>
			throw new NotSupportedException("Speech sections are not reloaded for recovery.");

		public void LoadingStarted(ScriptLoadingRoute route) { }

		public void LoadingFinished(ScriptLoadingRoute route) { }

		/// <summary>Withdraws this generation's file-backed speech from the catalog and empties its handlers.</summary>
		public void Dispose() {
			// Withdraw the registration before clearing its handlers, as for other trigger groups.
			foreach (var speech in this.owned) {
				catalog.Remove(speech);
				speech.Unload();
			}
			this.owned.Clear();
			this.speechByFile.Clear();
		}

		/// <summary>Loads the section's patterns into <paramref name="speech"/> and marks it loaded.</summary>
		private static ScriptedSpeech LoadSpeech(PropsSection section, ScriptedSpeech speech) {
			speech.LoadTriggers(section);
			speech.UnUnload();
			return speech;
		}

		/// <summary>Records which file to unload this speech with on resync.</summary>
		private void Track(string file, ScriptedSpeech speech) {
			if (!this.speechByFile.TryGetValue(file, out var speeches)) {
				speeches = [];
				this.speechByFile.Add(file, speeches);
			}
			speeches.Add(speech);
		}

		private static SEException DuplicateName(string name) =>
			new("A script called " + LogStr.Ident(name) + " already exists!");
	}
}
