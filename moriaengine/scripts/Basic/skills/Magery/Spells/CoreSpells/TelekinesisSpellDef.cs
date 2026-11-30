using SteamEngine.CompiledScripts.Dialogs;

namespace SteamEngine.CompiledScripts {

	/// <summary>#1001 - Sphere's SPELL_Telekin: a double click on the target from where the caster stands, without the reach test.</summary>
	[ViewableClass]
	public class TelekinesisSpellDef : SpellDef {
		public TelekinesisSpellDef(string defname, string filename, int headerLine)
			: base(defname, filename, headerLine) {
		}

		protected override void On_EffectChar(Character target, SpellEffectArgs spellEffectArgs) {
			target.Trigger_DClick(spellEffectArgs.Caster, true); //the whole deny chain; only the reach test is skipped, as Sphere's Telekinesis has no touch test
		}

		protected override void On_EffectItem(Item target, SpellEffectArgs spellEffectArgs) {
			target.Trigger_DClick(spellEffectArgs.Caster, true); //the whole deny chain; only the reach test is skipped, as Sphere's Telekinesis has no touch test
		}
	}
}
