using System;
using SteamEngine.Orchestration;
using SteamEngine.Regions;
using SteamEngine.Timers;

namespace SteamEngine.CompiledScripts {
	/// <summary>Owned objects for real administrator inspection dialogs.</summary>
	public static class InfoDialogTests {
		// Owns inspection probes on the caller until cleanup, including partial death processing.
		private static readonly TagKey probesTK = TagKey.Acquire("_infoDialogProbes_");

		/// <summary>Things created for one inspection, plus the corpse that death processing creates.</summary>
		private sealed class Probes {
			internal readonly ThingProbeScope Things = new();
			internal Corpse Corpse;
		}

		/// <summary>Creates a titan whose real skills can be inspected.</summary>
		[SteamFunction]
		public static void TestInfoTitan(Character self) {
			var probes = new Probes();
			self.SetTag(probesTK, probes);
			NPC titan = probes.Things.Create<NPC>(ThingDef.GetByDefname("c_titan"), self.P());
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
		public static void TestInfoDialogCorpse(Character self) {
			Player victim = (Player) self;
			var probes = new Probes();
			self.SetTag(probesTK, probes);
			NPC killer = probes.Things.Create<NPC>(ThingDef.GetByDefname("c_a_jackrabbit"), victim.P());
			killer.DeleteTimer(TimerKey.Acquire("_npcAiTimer_"));
			try {
				victim.CauseDeath(killer);
			} finally {
				// Find the owned corpse even when death processing fails partway through.
				foreach (AbstractItem item in victim.GetMap().GetItemsInRange(victim.X, victim.Y, 5)) {
					if (item is Corpse found && found.Owner == victim) {
						probes.Corpse = found;
						break;
					}
				}
				if (victim.Flag_Dead) {
					victim.Resurrect(null);
				}
			}
			if (probes.Corpse == null) {
				throw new InvalidOperationException("The disposable victim did not leave a corpse.");
			}
			Console.WriteLine("INFO_CORPSE: " + probes.Corpse.Uid);
		}

		/// <summary>Deletes only objects created by these probes and clears their retained references.</summary>
		[SteamFunction]
		public static void TestInfoCleanup(Character self, ScriptArgs args) {
			Character owner = string.IsNullOrWhiteSpace(args.Args) ? self :
				Thing.UidGetCharacter(Convert.ToUInt32(args.Argv[0])) as Character;
			// An unresolved owner means its probes can no longer be found or verified.
			if (owner == null) {
				Console.WriteLine("INFO_CLEANED: False");
				return;
			}
			var probes = (Probes) owner.GetTag(probesTK);
			// No owned resources exist if setup has not installed its scene.
			if (probes == null) {
				Console.WriteLine("INFO_CLEANED: True");
				return;
			}
			try {
				// The corpse comes from death processing rather than a directly owned factory call.
				probes.Things.Finish("INFO_CLEANED", () => probes.Corpse == null || probes.Corpse.IsDeleted,
					() => probes.Corpse?.Delete());
			} finally {
				owner.RemoveTag(probesTK);
			}
		}
	}
}
