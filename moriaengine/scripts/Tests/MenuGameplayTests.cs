using System;
using System.Collections.Generic;
using System.Globalization;
using SteamEngine.Timers;

namespace SteamEngine.CompiledScripts {
	/// <summary>Owns only the NPC, spellbook and character effects created by MenuGameplayTests.</summary>
	public static class MenuGameplayTestHelpers {
		private sealed class OwnedResources {
			internal Player Player;
			internal NPC Npc;
			internal SpellBook Book;
		}

		private static readonly Dictionary<int, OwnedResources> owned = new Dictionary<int, OwnedResources>();

		/// <summary>Creates the disposable player's test book and tracking target.</summary>
		[SteamFunction]
		public static void TestMenuGameplaySetup(Character self) {
			Player player = (Player) self;
			var resources = new OwnedResources { Player = player };
			owned[player.Uid] = resources;

			// Use open terrain and high skills so the real Tracking and Magery menus can run predictably.
			MovementSpeedTests.TestTeleportToOpenGround(player);
			player.Profession = Professions.Mage;
			player.SetRealSkillValue((int) SkillName.Magery, 1000);
			player.SetRealSkillValue((int) SkillName.Tracking, 1000);

			// The spells' actual dialogs read their choices from this owned backpack spellbook.
			resources.Book = (SpellBook) ThingDef.GetByDefname("i_spellbook").Create(player.Backpack);
			resources.Book.AddSpell(SpellDef.GetByDefname("s_polymorph"));
			resources.Book.AddSpell(SpellDef.GetByDefname("s_summon_creature"));

			// Keep a nearby, stationary owned animal as the real Tracking menu's target.
			resources.Npc = (NPC) ThingDef.GetByDefname("c_a_jackrabbit").Create(
				player.X + 2, player.Y, player.Z, player.M);
			resources.Npc.Name = "Menu Probe Rabbit";
			resources.Npc.DeleteTimer(TimerKey.Acquire("_npcAiTimer_"));
			Console.WriteLine("MENU_GAMEPLAY_SETUP: npc=" + resources.Npc.Name +
				" daemon=" + ThingDef.GetByDefname("c_daemon").Model);
		}

		/// <summary>Starts the real Tracking skill.</summary>
		[SteamFunction]
		public static void TestMenuGameplayTrack(Character self) {
			self.SelectSkill(SkillName.Tracking);
		}

		/// <summary>Starts Summon Creature using the owned spellbook.</summary>
		[SteamFunction]
		public static void TestMenuGameplaySummon(Character self) {
			StartCast((Player) self, "s_summon_creature");
		}

		/// <summary>Starts Polymorph using the owned spellbook.</summary>
		[SteamFunction]
		public static void TestMenuGameplayPolymorph(Character self) {
			StartCast((Player) self, "s_polymorph");
		}

		/// <summary>Stops the caller's current skill.</summary>
		[SteamFunction]
		public static void TestMenuGameplayAbort(Character self) {
			self.AbortSkill();
			self.DeletePlugin(NPCTrackingPlugin.npcTrackingPluginKey);
			Console.WriteLine("MENU_GAMEPLAY_ABORTED:");
		}

		/// <summary>Reports the player's selected menu style, tracking target and form.</summary>
		[SteamFunction]
		public static void TestMenuGameplayReport(Character self) {
			NPCTrackingPlugin tracking = self.GetPlugin(NPCTrackingPlugin.npcTrackingPluginKey) as NPCTrackingPlugin;
			string target = tracking?.whoToTrack?.Name ?? "none";
			Console.WriteLine("MENU_GAMEPLAY_REPORT: style=" + MenuStyles.Of((Player) self) +
				" tracking=" + (tracking != null) + " target=" + target +
				" model=" + self.Model + " polymorphed=" + PolymorphSpellDef.IsPolymorphed(self) +
				" skill=" + (self.CurrentSkillName != SkillName.None));
		}

		/// <summary>Deletes owned resources and stops effects even when another cleanup action fails.</summary>
		[SteamFunction]
		public static void TestMenuGameplayCleanup(Character self, ScriptArgs sa) {
			int uid = Convert.ToInt32(sa.Argv[0], CultureInfo.InvariantCulture);
			if (!owned.TryGetValue(uid, out OwnedResources resources)) {
				Console.WriteLine("MENU_GAMEPLAY_CLEANUP: uid=" + uid + " found=False");
				return;
			}

			var errors = new List<Exception>();
			// A failure in one release must not prevent the remaining owned resources being released.
			Cleanup(() => resources.Player.AbortSkill(), errors);
			Cleanup(() => PolymorphSpellDef.End(resources.Player), errors);
			Cleanup(() => resources.Player.DeletePlugin(NPCTrackingPlugin.npcTrackingPluginKey), errors);
			Cleanup(() => resources.Book?.Delete(), errors);
			Cleanup(() => resources.Npc?.Delete(), errors);
			owned.Remove(uid);
			if (errors.Count != 0) {
				throw new AggregateException("Gameplay menu cleanup failed.", errors);
			}
			Console.WriteLine("MENU_GAMEPLAY_CLEANUP: uid=" + uid + " found=True");
		}

		/// <summary>Collects one cleanup error while allowing other releases to run.</summary>
		private static void Cleanup(Action action, List<Exception> errors) {
			try {
				action();
			} catch (Exception error) {
				errors.Add(error);
			}
		}

		/// <summary>Enters the real spell selection phase with the owned book.</summary>
		private static void StartCast(Player player, string spellName) {
			player.Mana = player.MaxMana;
			SpellBook book = owned[player.Uid].Book;
			SkillSequenceArgs.Acquire(player, SkillName.Magery, null, null, book,
				SpellDef.GetByDefname(spellName), null).PhaseSelect();
		}
	}
}
