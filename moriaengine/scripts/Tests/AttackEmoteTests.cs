using System;
using System.Collections.Generic;
using System.Globalization;

namespace SteamEngine.CompiledScripts {

	/// <summary>#1604 - server-side helpers for Tests/Protocol/AttackEmoteTests.cs: the onlooker (a GM) puts the target (a
	/// plain player) beside itself on open ground, then each step starts one fight through
	/// WeaponSkillTargetQueuePlugin.AddTarget, the engine's single fight-start point.</summary>
	public static class AttackEmoteTests {
		private const string PlainDef = "npc_test_fame_karma"; //calm: it fights only when told to, so its AI adds no fights of its own
		private static readonly List<Character> spawned = new List<Character>();
		private static Character onlooker, target;

		/// <summary>The target's uid, for the onlooker's setup.</summary>
		[SteamFunction]
		public static void TestAttackEmoteTarget(Character self) {
			self.Account.PLevel = 1;
			Console.WriteLine("ATTACKEMOTE_TARGET: uid=" + self.Uid.ToString(CultureInfo.InvariantCulture) + " end");
		}

		/// <summary>The onlooker on open ground, the target 2 tiles east; reports the setting's default.</summary>
		[SteamFunction]
		public static void TestAttackEmoteSetup(Character self, ScriptArgs sa) {
			Cleanup();
			onlooker = self;
			target = (Character) Thing.UidGetCharacter(int.Parse(sa.Args.Trim().Trim('"'), CultureInfo.InvariantCulture));
			MovementSpeedTests.TestTeleportToOpenGround(self);
			target.P(self.X + 2, self.Y, self.Z, self.M);
			Console.WriteLine("ATTACKEMOTE_SETUP: default=" + CombatSettings.instance.attackEmoteCrowd + " end");
		}

		private static Character Spawn(string defname, int dx) {
			Character npc = (Character) ((NPCDef) ThingDef.GetByDefname(defname)).Create(target.X + dx, target.Y + 1, target.Z, target.M);
			spawned.Add(npc);
			return npc;
		}

		/// <summary>One fight per step: npc (an NPC attacks the target), again (the same fight once more), player (the target
		/// attacks an NPC), crowd (as many characters in the block as the limit), berserk (a blade spirit).</summary>
		[SteamFunction]
		public static void TestAttackEmoteStep(Character self, ScriptArgs sa) {
			string step = sa.Args.Trim().Trim('"');
			string line;
			switch (step) {
				case "npc": {
					Character npc = Spawn(PlainDef, 1);
					CombatSettings.instance.attackEmoteCrowd = AttackEmote.Crowd(npc) + 1; //quiet, whatever stands about the test spot
					WeaponSkillTargetQueuePlugin.AddTarget(npc, target);
					line = "attacker=" + npc.Name;
					break;
				}
				case "again": {
					Character npc = spawned[spawned.Count - 1];
					WeaponSkillTargetQueuePlugin.AddTarget(npc, target);
					line = "attacker=" + npc.Name;
					break;
				}
				case "player": {
					Character npc = Spawn(PlainDef, -1);
					npc.Name = "Emote Terc";
					CombatSettings.instance.attackEmoteCrowd = AttackEmote.Crowd(target) + 1;
					WeaponSkillTargetQueuePlugin.AddTarget(target, npc);
					line = "victim=" + npc.Name;
					break;
				}
				case "crowd": {
					foreach (Character old in spawned) {
						WeaponSkillTargetQueuePlugin.RemoveTarget(old, target); //no earlier fight left to answer for
					}
					Character npc = Spawn(PlainDef, 2);
					npc.Name = "Emote Davovy";
					CombatSettings.instance.attackEmoteCrowd = AttackEmote.Crowd(npc); //exactly the limit: Sphere shows it only below
					WeaponSkillTargetQueuePlugin.AddTarget(npc, target);
					line = "attacker=" + npc.Name + " crowd=" + AttackEmote.Crowd(npc) + " limit=" + CombatSettings.instance.attackEmoteCrowd;
					break;
				}
				case "berserk": {
					CombatSettings.instance.attackEmoteCrowd = 1000;
					Character spirit = Spawn("c_blade_spirit", 3);
					spirit.Name = "Emote Duch";
					WeaponSkillTargetQueuePlugin.AddTarget(spirit, target);
					line = "attacker=" + spirit.Name + " berserk=" + ((NPCDef) spirit.Def).BerserkBrain;
					break;
				}
				default:
					line = "unknown";
					break;
			}
			Console.WriteLine("ATTACKEMOTE_STEP: " + step + " " + line + " end");
		}

		[SteamFunction]
		public static void TestAttackEmoteCleanup(Character self) {
			Cleanup();
			Console.WriteLine("ATTACKEMOTE_CLEANUP: done");
		}

		private static void Cleanup() {
			foreach (Character npc in spawned) {
				if (!npc.IsDeleted) {
					npc.Delete();
				}
			}
			spawned.Clear();
			CombatSettings.instance.attackEmoteCrowd = 7;
		}
	}
}
