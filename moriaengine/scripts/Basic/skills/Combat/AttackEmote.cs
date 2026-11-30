/*
	This program is free software; you can redistribute it and/or modify
	it under the terms of the GNU General Public License as published by
	the Free Software Foundation; either version 2 of the License, or
	(at your option) any later version.

	This program is distributed in the hope that it will be useful,
	but WITHOUT ANY WARRANTY; without even the implied warranty of
	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
	GNU General Public License for more details.

	You should have received a copy of the GNU General Public License
	along with this program; if not, write to the Free Software
	Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA  02111-1307  USA
	Or visit http://www.gnu.org/copyleft/gpl.html
*/

using SteamEngine.Common;
using SteamEngine.Regions;

namespace SteamEngine.CompiledScripts {

	/// <summary>#1604 - Sphere 0.99z8's fight-start emote (CCharFight.cpp Memory_Fight_Start): when a character starts
	/// fighting a new target, the onlookers see "*You see A attacking T*" and the target sees "*A is attacking you*",
	/// both red over the attacker. Called once per engagement by WeaponSkillTargetQueuePlugin.AddTarget.</summary>
	internal static class AttackEmote {
		/// <summary>Sphere's sector: the crowd is counted in the attacker's 64x64 block of the map.</summary>
		private const int SphereSectorSize = 64;

		internal static void Send(Character attacker, Character target) {
			if (!attacker.IsAliveAndValid || !target.IsAliveAndValid || (attacker == target)) {
				return; //Sphere's Fight_Attack refuses these before Memory_Fight_Start
			}
			if ((attacker.Def as NPCDef)?.BerserkBrain == true) {
				return; //Sphere's NPCBRAIN_BESERK (blade spirits, vortexes) attacks everything without a word
			}

			//the onlookers only where it's quiet: Sphere's "too busy for this" below 7 characters in the sector
			string others = null;
			if (Crowd(attacker) < CombatSettings.instance.attackEmoteCrowd) {
				others = string.Format(System.Globalization.CultureInfo.InvariantCulture,
					Loc<AttackEmoteLoc>.Get(Language.Default).YouSeeAttacking, attacker.Name, target.Name);
			}

			//the target always, if it can see the attacker; the attacker itself gets nothing
			string forTarget = string.Format(System.Globalization.CultureInfo.InvariantCulture,
				Loc<AttackEmoteLoc>.Get(target.Language).IsAttackingYou, attacker.Name);
			attacker.Emote(others, null, target, forTarget);
		}

		/// <summary>The connected characters (players and NPCs) in the attacker's 64x64 block, as Sphere's
		/// CSector.GetCharComplexity counts its active characters.</summary>
		internal static int Crowd(Character ch) {
			int minX = ch.X - (ch.X % SphereSectorSize), minY = ch.Y - (ch.Y % SphereSectorSize);
			int count = 0;
			foreach (AbstractCharacter unused in ch.GetMap().GetCharsInRectangle(
					new ImmutableRectangle(minX, minY, minX + SphereSectorSize - 1, minY + SphereSectorSize - 1))) {
				count++;
			}
			return count;
		}
	}

	public class AttackEmoteLoc : CompiledLocStringCollection<AttackEmoteLoc> {
		internal string YouSeeAttacking = "*You see {0} attacking {1}*";
		internal string IsAttackingYou = "*{0} is attacking you*";
	}
}
