using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.LScript;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.SteamFunctions {
	/// <summary>
	/// Loads the <c>[function name]</c> sections of the script files into <see cref="FunctionRegistry"/>. A holder
	/// keeps its identity across a resync of its file, so compiled code referring to it stays valid; see
	/// <see cref="ScriptSectionHandler{T}"/>.
	/// </summary>
	internal sealed class LScriptFunctionsRegistrar(IFunctionRegistry registry, ILogger log) : ScriptSectionHandler<LScriptHolder> {
		public override IReadOnlyCollection<string> SectionTypes { get; } = ["function"];

		public override bool StartsAsScript(string sectionType) => true;

		/// <summary>Warns about triggers in a function, which are ignored, then loads its body.</summary>
		public override void Load(string file, PropsSection section) {
			if (section.TriggerCount > 1) {
				log.WriteWarning("Triggers in a function are nonsensual (and ignored).", section.Filename, section.HeaderLine);
			}
			base.Load(file, section);
		}

		protected override string NameOf(PropsSection section) => section.GetTrigger(0).TriggerName;

		protected override object Find(string name) => registry.Find(name);

		// A new holder compiles in its constructor.
		protected override LScriptHolder Create(string name, PropsSection section) => new(section.GetTrigger(0));

		protected override void Refill(LScriptHolder holder, PropsSection section) => holder.Compile(section.GetTrigger(0));

		protected override bool TryRegister(LScriptHolder holder) => registry.TryAdd(holder);

		protected override void Unregister(LScriptHolder holder) => registry.Remove(holder);

		protected override void Unload(LScriptHolder holder) => holder.Unload();

		protected override LogStr DuplicateMessage(string name) => "Function " + LogStr.Ident(name) + " already exists!";
	}
}
