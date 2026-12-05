using System;
using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Scripting.TriggerGroups;

namespace SteamEngine.Scripting.Speech {
	/// <summary>Loads the script assembly's speech placeholders without putting their gameplay behavior in GameCore.</summary>
	public interface ISpeechPlaceholderLoader {
		/// <summary>Loads a placeholder from <paramref name="section"/>, refilling <paramref name="existing"/> if supplied.</summary>
		AbstractSpeech Load(PropsSection section, AbstractSpeech existing);
	}

	/// <summary>Owns the active generation's file-backed speech and keeps its identity across text resync.</summary>
	internal sealed class LScriptSpeechService(IScriptCatalog scripts, ITriggerGroupCatalog catalog, ISpeechPlaceholderLoader placeholders) :
			IScriptService, IScriptSectionHandler {
		private readonly HashSet<AbstractSpeech> owned = [];
		private readonly Dictionary<string, HashSet<AbstractSpeech>> speechByFile = new(StringComparer.Ordinal);

		public IReadOnlyCollection<string> SectionTypes { get; } = ["speech", "speechdef", "speechstub"];

		public bool StartsAsScript(string sectionType) => false;

		public void Init() { }

		/// <summary>Loads or refills one speech. A real speech takes precedence over a placeholder of the same name.</summary>
		public void Load(string file, PropsSection section) {
			bool isPlaceholder = section.HeaderType.Equals("speechstub", StringComparison.OrdinalIgnoreCase);
			string name = isPlaceholder ? section.HeaderName : section.HeaderName.ToLowerInvariant();
			var existing = scripts.Find(name);

			// A placeholder never overrides a real speech, including one registered by the compiled scanner.
			if (isPlaceholder && existing is AbstractSpeech { IsPlaceholder: false }) return;

			// Same-kind sections refill this service's speech, even if a previous section is still loaded.
			if (existing is AbstractSpeech speech && speech.IsPlaceholder == isPlaceholder && this.owned.Contains(speech)) {
				this.LoadSpeech(section, name, isPlaceholder, speech);
				this.Track(file, speech);
				return;
			}

			// Load the body before claiming a name or withdrawing the placeholder it replaces.
			var replaced = !isPlaceholder && existing is AbstractSpeech { IsPlaceholder: true } placeholder ? placeholder : null;
			if (existing != null && replaced == null) throw DuplicateName(name);
			var created = this.LoadSpeech(section, name, isPlaceholder, null);
			if (replaced != null) {
				catalog.Remove(replaced);
				replaced.Unload();
				this.owned.Remove(replaced);
			}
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

		/// <summary>Loads the section's patterns and marks the result loaded, reusing an existing instance if supplied.</summary>
		private AbstractSpeech LoadSpeech(PropsSection section, string name, bool isPlaceholder, AbstractSpeech existing) {
			AbstractSpeech loaded;
			if (isPlaceholder) {
				loaded = placeholders.Load(section, existing);
			} else {
				// Real file-backed speech owned by this service is always a ScriptedSpeech.
				var scripted = (ScriptedSpeech) existing ?? new ScriptedSpeech(name);
				scripted.LoadTriggers(section);
				loaded = scripted;
			}
			loaded.UnUnload();
			return loaded;
		}

		/// <summary>Records which file to unload this speech with on resync.</summary>
		private void Track(string file, AbstractSpeech speech) {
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
