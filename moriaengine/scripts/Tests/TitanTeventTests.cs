using System;

namespace SteamEngine.CompiledScripts {
	/// <summary>Server-side helpers for Tests/Protocol/TitanTeventTests.cs.</summary>
	public static class TitanTeventTests {
		/// <summary>Reports the titan's abilities corresponding to its tevents.</summary>
		[SteamFunction]
		public static void TestCheckTitanTeventAbilities(Character self) {
			NPCDef titanDef = (NPCDef) ThingDef.GetByDefname("c_titan");
			NPC titan = (NPC) titanDef.Create(self.P());

			bool hasMonster = false, hasCharacter = false, hasKnockback = false;
			int totalAbilities = 0;
			foreach (Ability ability in titan.Abilities) {
				totalAbilities++;
				string defname = ((AbilityDef) ability.Def).Defname;
				if (string.Equals(defname, "a_tevent_e_monster", StringComparison.OrdinalIgnoreCase)) {
					hasMonster = true;
				} else if (string.Equals(defname, "a_tevent_e_character", StringComparison.OrdinalIgnoreCase)) {
					hasCharacter = true;
				} else if (string.Equals(defname, "a_tevent_e_npc_knockback", StringComparison.OrdinalIgnoreCase)) {
					hasKnockback = true;
				}
			}

			Console.WriteLine("TEVENT_ABILITIES: total=" + totalAbilities +
				" hasMonster=" + hasMonster + " hasCharacter=" + hasCharacter + " hasKnockback=" + hasKnockback);
		}
	}
}
