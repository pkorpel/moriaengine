using System.Collections.Generic;
using SteamEngine.Common;

namespace SteamEngine.Scripting.TriggerGroups {
	/// <summary>
	/// Loads the <c>[typedef]</c>, <c>[triggergroup]</c>, <c>[events]</c> and <c>[event]</c> sections of the script files
	/// into <see cref="ITriggerGroupCatalog"/>. A group keeps its identity across a resync of its file, so things holding
	/// it run the new triggers; see <see cref="ScriptSectionHandler{T}"/>.
	/// </summary>
	internal sealed class LScriptTriggerGroupsRegistrar(ITriggerGroupCatalog catalog, IScriptCatalog scripts) :
			ScriptSectionHandler<ScriptedTriggerGroup> {
		public override IReadOnlyCollection<string> SectionTypes { get; } = ["typedef", "triggergroup", "events", "event"];

		protected override object Find(string name) => scripts.Find(name);

		protected override ScriptedTriggerGroup Create(string name, PropsSection section) {
			var group = new ScriptedTriggerGroup(name);
			group.LoadTriggers(section);
			return group;
		}

		protected override void Refill(ScriptedTriggerGroup group, PropsSection section) => group.LoadTriggers(section);

		protected override bool TryRegister(ScriptedTriggerGroup group) => catalog.TryAdd(group);

		protected override void Unregister(ScriptedTriggerGroup group) => catalog.Remove(group);

		protected override void Unload(ScriptedTriggerGroup group) => group.Unload();

		protected override LogStr DuplicateMessage(string name) => "TriggerGroup " + LogStr.Ident(name) + " defined multiple times.";
	}
}
