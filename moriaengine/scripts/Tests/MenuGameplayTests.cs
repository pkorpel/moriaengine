using System;
using System.Globalization;
using SteamEngine.Timers;

namespace SteamEngine.CompiledScripts {
	/// <summary>Owns only the NPC, spellbook and character effects created by MenuGameplayTests.</summary>
	public static class MenuGameplayTestHelpers {
		private sealed class OwnedResources {
			internal SpellBook Book;
			internal readonly ThingProbeScope Probes = new();
		}

		// Keeps the disposable player's menu resources alive between setup, selections and cleanup.
		private static readonly TagKey ownedTK = TagKey.Acquire("_menuGameplayResources_");

		/// <summary>Creates the disposable player's test book and tracking target.</summary>
		[SteamFunction]
		public static void TestMenuGameplaySetup(Character self) {
			Player player = (Player) self;
			var resources = new OwnedResources();
			player.SetTag(ownedTK, resources);

			// Use open terrain and high skills so the real Tracking and Magery menus can run predictably.
			MovementSpeedTests.TestTeleportToOpenGround(player);
			player.Profession = Professions.Mage;
			player.SetRealSkillValue((int) SkillName.Magery, 1000);
			player.SetRealSkillValue((int) SkillName.Tracking, 1000);

			// The spells' actual dialogs read their choices from this owned backpack spellbook.
			resources.Book = resources.Probes.Create<SpellBook>(ThingDef.GetByDefname("i_spellbook"), player.Backpack);
			resources.Book.AddSpell(SpellDef.GetByDefname("s_polymorph"));
			resources.Book.AddSpell(SpellDef.GetByDefname("s_summon_creature"));

			// Keep a nearby, stationary owned animal as the real Tracking menu's target.
			NPC npc = resources.Probes.Create<NPC>(ThingDef.GetByDefname("c_a_jackrabbit"),
				player.X + 2, player.Y, player.Z, player.M);
			npc.Name = "Menu Probe Rabbit";
			npc.DeleteTimer(TimerKey.Acquire("_npcAiTimer_"));
			Console.WriteLine("MENU_GAMEPLAY_SETUP: npc=" + npc.Name +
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
			var player = Thing.UidGetCharacter((uint) uid) as Player;
			string marker = "MENU_GAMEPLAY_CLEANUP: uid=" + uid + " cleaned";
			// An unresolved player means its resources can no longer be found or verified.
			if (player == null) {
				Console.WriteLine(marker + ": False");
				return;
			}
			var resources = (OwnedResources) player.GetTag(ownedTK);
			// Cleanup is registered before setup creates any resources.
			if (resources == null) {
				Console.WriteLine(marker + ": True");
				return;
			}
			try {
				// Stop the skill and effects before deleting the book and target they may refer to.
				player.AbortSkill();
				PolymorphSpellDef.End(player);
				player.DeletePlugin(NPCTrackingPlugin.npcTrackingPluginKey);
			} finally {
				try {
					// Runs even after a failed release; the check then reports the remaining state.
					resources.Probes.Finish(marker, () => !PolymorphSpellDef.IsPolymorphed(player) &&
						player.GetPlugin(NPCTrackingPlugin.npcTrackingPluginKey) == null &&
						player.CurrentSkillName == SkillName.None);
				} finally {
					player.RemoveTag(ownedTK);
				}
			}
		}

		/// <summary>Enters the real spell selection phase with the owned book.</summary>
		private static void StartCast(Player player, string spellName) {
			player.Mana = player.MaxMana;
			SpellBook book = ((OwnedResources) player.GetTag(ownedTK)).Book;
			SkillSequenceArgs.Acquire(player, SkillName.Magery, null, null, book,
				SpellDef.GetByDefname(spellName), null).PhaseSelect();
		}
	}
}
