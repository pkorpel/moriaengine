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

		/// <summary>Earlier attackers stop, so only the new fight can send anything; the target is healed.</summary>
		private static void StopEarlierFights() {
			foreach (Character old in spawned) {
				WeaponSkillTargetQueuePlugin.RemoveTarget(old, target);
				NPCAiTimer.GetFor((NPC) old)?.Disengage();
			}
			target.Hits = target.MaxHits;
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
					StopEarlierFights();
					Character npc = Spawn(PlainDef, 1);
					CombatSettings.instance.attackEmoteCrowd = npc.GetMap().GetCharComplexity(npc.X, npc.Y) + 1; //quiet, whatever stands about the test spot
					WeaponSkillTargetQueuePlugin.AddTarget(npc, target);
					line = "attacker=" + npc.Name + " uid=" + npc.Uid.ToString(CultureInfo.InvariantCulture);
					break;
				}
				case "again": {
					Character npc = spawned[spawned.Count - 1];
					WeaponSkillTargetQueuePlugin.AddTarget(npc, target);
					line = "attacker=" + npc.Name;
					break;
				}
				case "player": {
					StopEarlierFights();
					Character npc = Spawn(PlainDef, -1);
					npc.Name = "Emote Terc";
					CombatSettings.instance.attackEmoteCrowd = target.GetMap().GetCharComplexity(target.X, target.Y) + 1;
					WeaponSkillTargetQueuePlugin.AddTarget(target, npc);
					line = "victim=" + npc.Name;
					break;
				}
				case "crowd": {
					StopEarlierFights();
					WeaponSkillTargetQueuePlugin.RemoveTarget(target, spawned[spawned.Count - 1]); //nor the player's own
					Character npc = Spawn(PlainDef, 2);
					npc.Name = "Emote Davovy";
					CombatSettings.instance.attackEmoteCrowd = npc.GetMap().GetCharComplexity(npc.X, npc.Y); //exactly the limit: Sphere shows it only below
					WeaponSkillTargetQueuePlugin.AddTarget(npc, target);
					line = "attacker=" + npc.Name + " crowd=" + npc.GetMap().GetCharComplexity(npc.X, npc.Y) + " limit=" + CombatSettings.instance.attackEmoteCrowd;
					break;
				}
				case "ai": {
					//the NPC AI's own path: an attack order, then its Fight tick hands the target to AddTarget
					StopEarlierFights();
					Character npc = Spawn(PlainDef, -2);
					npc.Name = "Emote Strazce";
					CombatSettings.instance.attackEmoteCrowd = 1000; //the AI's tick comes later: a passer-by mustn't make a crowd meanwhile
					NPCAiTimer.Attack((NPC) npc, target);
					line = "attacker=" + npc.Name;
					break;
				}
				case "lostsight": {
					//what WeaponSkillDef.On_Stroke does when the attacker loses sight: the queue (and its plugin) goes
					Character npc = spawned[spawned.Count - 1];
					WeaponSkillTargetQueuePlugin.RemoveTarget(npc, target);
					line = "engaged=" + WeaponSkillTargetQueuePlugin.IsActivelyEngaging(npc, target);
					break;
				}
				case "engaged": {
					Character npc = spawned[spawned.Count - 1];
					line = "engaged=" + WeaponSkillTargetQueuePlugin.IsActivelyEngaging(npc, target);
					break;
				}
				case "attackagain": {
					//MaybeTurnOn and the boss scripts order an attack on the target it already fights
					Character npc = spawned[spawned.Count - 1];
					NPCAiTimer.Attack((NPC) npc, target);
					line = "attacker=" + npc.Name;
					break;
				}
				case "plain": {
					//the plain Emote(text): the caller's sentence, shown between stars
					Character npc = spawned[spawned.Count - 1];
					npc.Emote(npc.Name + " zkousi emote");
					line = "speaker=" + npc.Name;
					break;
				}
				case "kick": {
					//#1608 - a rewritten emote through its real path: kick.scp's p_kick on the NPC's next swing at the target, its
					//KickEmote SteamFunction, loc_kick's sentence, Emote's stars
					Character npc = spawned[spawned.Count - 1];
					ActivableAbilityDef kick = (ActivableAbilityDef) AbilityDef.GetByDefname("a_kick");
					npc.ModifyAbilityPoints(kick, 20); //0.09 a point: a sure kick
					npc.Stam = npc.MaxStam;
					target.Stam = 1; //the kick comes on a landed swing: a tired target can't dodge, whatever the client's stats
					kick.Activate(npc);
					line = "kicker=" + npc.Name + " active=" + kick.IsActive(npc);
					break;
				}
				case "berserk": {
					StopEarlierFights();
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
