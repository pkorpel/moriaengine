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

using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.CompiledScripts.Dialogs;
using SteamEngine.Generators.Abstractions;

namespace SteamEngine.CompiledScripts {

	[ViewableClass]
	[PluginTemplate]
	public partial class WeaponSkillTargetQueuePlugin : TimerPlugin {
		LinkedList<Character> targetQueue = new LinkedList<Character>();

		private new Character Cont {
			get {
				return (Character) base.Cont;
			}
		}

		[SteamFunction]
		public static void AddTarget(Character attacker, Character target) {
			AcquireCombatPlugin(attacker).AddTarget(target);
		}

		/// <summary>#1604 - AddTarget for a fight the attacker is already in (the NPC AI picking it up after a lost sight
		/// deleted this plugin): no attack emote.</summary>
		public static void ResumeTarget(Character attacker, Character target) {
			AcquireCombatPlugin(attacker).AddTarget(target, false);
		}

		[SteamFunction]
		public static void RemoveTarget(Character attacker, Character target) {
			WeaponSkillTargetQueuePlugin p = attacker.GetPlugin(combatPluginPK) as WeaponSkillTargetQueuePlugin;
			if (p != null) {
				p.RemoveTarget(target);
			}
		}

		/// <summary>Real-user-reported: a ranged NPC fired a few shots then stopped attacking
		/// entirely, while a caster NPC in the same fight kept going. Root cause: On_Stroke's
		/// own LOS-loss check (below) calls RemoveTarget, which - once this was the only queued
		/// target - falls through FightCurrentTarget's empty-queue branch to this.Delete() (this
		/// plugin, not just the target). NPCAiTimer's own "AddTarget exactly once per engagement"
		/// guard (lastEngagedTarget) has no way to learn this plugin is now gone, so it never
		/// re-adds the target on a later tick even though Fight() keeps running - the NPC just
		/// stands there. Callers should re-add whenever this returns false, even if their own
		/// "already engaged" bookkeeping still thinks otherwise.</summary>
		public static bool IsActivelyEngaging(Character attacker, Character target) {
			WeaponSkillTargetQueuePlugin p = attacker.GetPlugin(combatPluginPK) as WeaponSkillTargetQueuePlugin;
			return (p != null) && p.targetQueue.Contains(target);
		}

		/// <summary>Sphere's act while fighting: who self is swinging at, or null.</summary>
		public static Character CurrentTarget(Character self) {
			WeaponSkillTargetQueuePlugin p = self.GetPlugin(combatPluginPK) as WeaponSkillTargetQueuePlugin;
			return ((p != null) && (p.targetQueue.First != null)) ? p.targetQueue.First.Value : null;
		}

		[SteamFunction]
		public static void FightCurrentTarget(Character self) {
			WeaponSkillTargetQueuePlugin p = self.GetPlugin(combatPluginPK) as WeaponSkillTargetQueuePlugin;
			if (p != null) {
				p.FightCurrentTarget();
			}
		}

		public void AddTarget(Character target) {
			this.AddTarget(target, true);
		}

		/// <summary>Puts the target first and fights it. #1604 - `announce`: Sphere's fight-start emote for a target that
		/// isn't in the queue yet (Memory_Fight_Start: not again for a target already fought).</summary>
		public void AddTarget(Character target, bool announce) {
			bool newEngagement = announce && !this.targetQueue.Contains(target);
			LinkedListNode<Character> node = this.targetQueue.First;
			if (node != null) {
				if (target != this.targetQueue.First.Value) {
					while (node != null) {
						if (node.Value == target) {
							this.targetQueue.Remove(node);
							break;
						}
						node = node.Next;
					}
					this.targetQueue.AddFirst(target);
				}
			} else {
				this.targetQueue.AddFirst(target);
			}

			if (newEngagement) {
				AnnounceFight(this.Cont, target);
			}
			this.FightCurrentTarget();
		}

		public void RemoveTarget(Character target) {
			LinkedListNode<Character> node = this.targetQueue.First;
			while (node != null) {
				if (node.Value == target) {
					this.targetQueue.Remove(node);
					break;
				}
				node = node.Next;
			}
			this.FightCurrentTarget();
		}

		public void FightCurrentTarget() {
			if (this.targetQueue.Count > 0) {
				this.Timer = CombatSettings.instance.secondsToRememberTargets;
				Character target = null;
				while (true) {
					target = this.targetQueue.First.Value;
					if (!target.IsAliveAndValid) {
						this.targetQueue.RemoveFirst();
						target = null;
					} else {
						break;
					}
				}
				if (target != null) {
					SkillName skill = GetSkillNameByWeaponType(this.Cont.WeaponType);
					SkillSequenceArgs seq = SkillSequenceArgs.Acquire(this.Cont, skill, target, null, this.Cont.Weapon, null, null);
					seq.PhaseSelect();
					return;
				}
			}
			this.Delete();//also aborts the skill
		}

		/// <summary>#157 - corrected: real converted weapon content's own `type=` field (e.g.
		/// `t_weapon_sword`/`t_weapon_fence`/`t_weapon_mace_*`) covers both sword- and
		/// axe-named weapons under the same "sword" category - Sphere's real Swordsmanship
		/// skill governs both, not axes alone needing TwoHand to count. Previously
		/// OneHandSword/OneHandAxe both fell through to Fencing (presumably a placeholder
		/// never audited, since no real content had ever populated WeaponType correctly
		/// before #157) - fixed so the 1h/2h split no longer changes which skill a
		/// sword-or-axe-category weapon trains, only spike (Fencing) and blunt (Macing)
		/// weapons are unaffected by this change.</summary>
		public static SkillName GetSkillNameByWeaponType(WeaponType weapType) {
			switch (weapType) {
				case WeaponType.BareHands:
					return SkillName.Wrestling;
				case WeaponType.XBow:
					return SkillName.Marksmanship;
				case WeaponType.Bow:
					return SkillName.Archery;
				case WeaponType.OneHandSword:
				case WeaponType.TwoHandSword:
				case WeaponType.OneHandAxe:
				case WeaponType.TwoHandAxe:
					return SkillName.Swords;
				case WeaponType.OneHandSpike:
				case WeaponType.TwoHandSpike:
					return SkillName.Fencing;
				case WeaponType.OneHandBlunt:
				case WeaponType.TwoHandBlunt:
					return SkillName.Macing;
			}
			throw new SEException("weapType out of range");
		}

		public void On_WarModeChange() {
			if (!this.Cont.Flag_WarMode) {//
				this.Delete();
			}
		}

		public void On_UnAssign(Character cont) {
			if (cont.CurrentSkill is WeaponSkillDef) {
				cont.AbortSkill();
			}
		}

		public void On_Assign() {
			this.Timer = CombatSettings.instance.secondsToRememberTargets;
		}

		public void On_Timer() {
			this.Delete();
		}

		public void On_Death() {
			this.Delete();
		}

		public void On_NewPosition() {
			Character cont = this.Cont;
			SkillSequenceArgs skillSeq = SkillSequenceArgs.GetSkillSequenceArgs(cont);

			if (skillSeq != null) {
				if (skillSeq.SkillDef.Id == (int) SkillName.Marksmanship) {//nonrun archery
					cont.AbortSkill();
					this.FightCurrentTarget();
				} else if (skillSeq.SkillDef is WeaponSkillDef) {
					skillSeq.PhaseStroke();
				}
			}
		}

		public void On_ItemEnter(Character cont, Item i) {
			if (i is Weapon) {
				cont.InvalidateCombatWeaponValues();
				if (cont.CurrentSkill is WeaponSkillDef) {
					cont.AbortSkill();
					//this.FightCurrentTarget();
				}
			}
		}

		public void On_ItemLeave(Character cont, Item i) {
			if (i is Weapon) {
				cont.InvalidateCombatWeaponValues();
				if (cont.CurrentSkill is WeaponSkillDef) {
					cont.AbortSkill();
					//this.FightCurrentTarget();
				}
			}
		}

		/// <summary>#1604 - Sphere 0.99z8's fight-start emote (CCharFight.cpp Memory_Fight_Start): the onlookers see "*You see A
		/// attacking T*" unless the attacker's sector is busy, the target always sees "*A is attacking you*", both red over
		/// the attacker.</summary>
		private static void AnnounceFight(Character attacker, Character target) {
			if (!attacker.IsAliveAndValid || !target.IsAliveAndValid || (attacker == target)) {
				return; //Sphere's Fight_Attack refuses these before Memory_Fight_Start
			}
			if ((attacker.Def as NPCDef)?.BerserkBrain == true) {
				return; //Sphere's NPCBRAIN_BESERK (blade spirits, vortexes) attacks everything without a word
			}
			string others = string.Format(System.Globalization.CultureInfo.InvariantCulture,
				Loc<AttackEmoteLoc>.Get(Language.Default).YouSeeAttacking, attacker.Name, target.Name);
			string forTarget = string.Format(System.Globalization.CultureInfo.InvariantCulture,
				Loc<AttackEmoteLoc>.Get(target.Language).IsAttackingYou, attacker.Name);
			attacker.Emote(others, null, target, forTarget, crowdLimit: CombatSettings.instance.attackEmoteCrowd);
		}

		private static PluginKey combatPluginPK = PluginKey.Acquire("_combatPlugin_");

		[SteamFunction]
		public static WeaponSkillTargetQueuePlugin AcquireCombatPlugin(Character self) {
			WeaponSkillTargetQueuePlugin p = self.GetPlugin(combatPluginPK) as WeaponSkillTargetQueuePlugin;
			if (p == null) {
				p = (WeaponSkillTargetQueuePlugin) self.AddNewPlugin(combatPluginPK, WeaponSkillTargetQueuePluginDef.instance);
			}
			return p;
		}
	}

	public class AttackEmoteLoc : CompiledLocStringCollection<AttackEmoteLoc> {
		internal string YouSeeAttacking = "*You see {0} attacking {1}*";
		internal string IsAttackingYou = "*{0} is attacking you*";
	}

	[ViewableClass]
	[PluginDefTemplate]
	partial class WeaponSkillTargetQueuePluginDef : TimerPluginDef {
		public static WeaponSkillTargetQueuePluginDef instance = (WeaponSkillTargetQueuePluginDef)
			new WeaponSkillTargetQueuePluginDef("p_weaponSkillTargetQueue", "C# scripts", -1).Register();
	}

}
