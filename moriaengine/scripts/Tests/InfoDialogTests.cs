using System;
using System.Collections.Generic;
using SteamEngine.Orchestration;
using SteamEngine.Regions;
using SteamEngine.Timers;

namespace SteamEngine.CompiledScripts {
	/// <summary>Owned objects for real administrator inspection dialogs.</summary>
	public static class InfoDialogTests {
		private static NPC titan;
		private static NPC killer;
		private static Corpse corpse;

		/// <summary>Creates a titan whose real skills can be inspected.</summary>
		[SteamFunction]
		public static void TestInfoTitan(Character self) {
			titan = (NPC) ThingDef.GetByDefname("c_titan").Create(self.P());
			titan.DeleteTimer(TimerKey.Acquire("_npcAiTimer_"));
			Console.WriteLine("INFO_TITAN: " + titan.Uid);
		}

		/// <summary>Gives the disposable caller one real ability for inspection.</summary>
		[SteamFunction]
		public static void TestInfoAbility(Character self) {
			AbilityDef ability = (AbilityDef) Service<IScriptCatalog>.I.Find("a_weapon_dodge");
			self.SetRealAbilityPoints(ability, 10);
			Console.WriteLine("INFO_ABILITY: " + self.Uid);
		}

		/// <summary>Creates a real corpse owned by the disposable caller and resurrects them without consuming it.</summary>
		[SteamFunction]
		public static void TestCoreInfoCorpse(Character self) {
			Player victim = (Player) self;
			killer = (NPC) ThingDef.GetByDefname("c_a_jackrabbit").Create(victim.P());
			killer.DeleteTimer(TimerKey.Acquire("_npcAiTimer_"));
			try {
				victim.CauseDeath(killer);
			} finally {
				// Find the owned corpse even when death processing fails partway through.
				foreach (AbstractItem item in victim.GetMap().GetItemsInRange(victim.X, victim.Y, 5)) {
					if (item is Corpse found && found.Owner == victim) {
						corpse = found;
						break;
					}
				}
				if (victim.Flag_Dead) {
					victim.Resurrect(null);
				}
			}
			if (corpse == null) {
				throw new InvalidOperationException("The disposable victim did not leave a corpse.");
			}
			Console.WriteLine("INFO_CORPSE: " + corpse.Uid);
		}

		/// <summary>Deletes only objects created by these probes and clears their retained references.</summary>
		[SteamFunction]
		public static void TestInfoCleanup(Character self) {
			var errors = new List<Exception>();
			// Attempt every owned deletion even if another object fails to delete.
			DeleteOwned(corpse, errors);
			DeleteOwned(killer, errors);
			DeleteOwned(titan, errors);
			corpse = null;
			killer = null;
			titan = null;
			if (errors.Count != 0) {
				throw new AggregateException("Info probe cleanup failed.", errors);
			}
			Console.WriteLine("INFO_CLEANED: True");
		}

		/// <summary>Collects deletion errors so other owned objects can still be cleaned.</summary>
		private static void DeleteOwned(Thing thing, List<Exception> errors) {
			try {
				if (thing != null && !thing.IsDeleted) {
					thing.Delete();
				}
			} catch (Exception error) {
				errors.Add(error);
			}
		}
	}
}
