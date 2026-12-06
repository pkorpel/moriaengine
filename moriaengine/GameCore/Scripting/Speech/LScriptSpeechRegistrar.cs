using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.Scripting.TriggerGroups;

namespace SteamEngine.Scripting.Speech {
	/// <summary>
	/// Loads the <c>[speech]</c> and <c>[speechdef]</c> sections of the script files into <see cref="ITriggerGroupCatalog"/>,
	/// keeping each speech's identity across a resync; see <see cref="ScriptSectionHandler{T}"/>.
	/// </summary>
	internal sealed class LScriptSpeechRegistrar(IScriptCatalog scripts, ITriggerGroupCatalog catalog) : ScriptSectionHandler<ScriptedSpeech> {
		public override IReadOnlyCollection<string> SectionTypes { get; } = ["speech", "speechdef"];

		protected override string NameOf(PropsSection section) => section.HeaderName.ToLowerInvariant();

		protected override object Find(string name) => scripts.Find(name);

		protected override ScriptedSpeech Create(string name, PropsSection section) {
			var speech = new ScriptedSpeech(name);
			this.Refill(speech, section);
			return speech;
		}

		protected override void Refill(ScriptedSpeech speech, PropsSection section) {
			speech.LoadTriggers(section);
			speech.UnUnload();
		}

		protected override bool TryRegister(ScriptedSpeech speech) => catalog.TryAdd(speech);

		protected override void Unregister(ScriptedSpeech speech) => catalog.Remove(speech);

		protected override void Unload(ScriptedSpeech speech) => speech.Unload();

		protected override LogStr DuplicateMessage(string name) => "A script called " + LogStr.Ident(name) + " already exists!";
	}
}
