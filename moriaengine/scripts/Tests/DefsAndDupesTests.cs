using System;
using SteamEngine.Timers;
using SteamEngine.Persistence;

namespace SteamEngine.CompiledScripts {
	/// <summary>#937 - what a clean boot must not have cost: defs that shared a model number or were a dupe with a
	/// name of their own, and the engine's own flag values over Sphere's.</summary>
	public static class DefsAndDupesTests {
		private static readonly string[] Defs = {
			"c_orc", "c_orc_nb", "c_vrk", "c_alligator",
			"i_door_sliding", "i_crop_sprouts3", "i_fruit_lettuce", "i_sign_post_new", "i_wooden_sign_post",
			"i_cleric_surcoat", "i_clerikova_stuha", "i_rock_3", "i_pet_horse", "i_multi_tower", "i_lemon_halved",
			"i_qv1_zakladzdi",
		};

		[SteamFunction]
		public static void TestDefsAndDupesDefs(Character self) {
			string missing = "";
			foreach (string defname in Defs) {
				if (ThingDef.GetByDefname(defname) == null) {
					missing += " " + defname;
				}
			}
			Console.WriteLine("DEFS_AND_DUPES_DEFS: missing=[" + missing.Trim() + "] attrStatic=" + Constant.GetValue("attr_static")
				+ " statfWar=" + Constant.GetValue("statf_war") + " sewingKit=" + (TemplateDef.GetByDefname("VENDOR_S_TAILOR") != null));
		}

		/// <summary>The dupe semantics #1744 is to replace: an NPC's dupe and an item's dupe with timers and timed plugins.</summary>
		[SteamFunction]
		public static void TestDefsAndDupesCopies(Character self) {
			Console.WriteLine("DEFS_AND_DUPES_COPIES: " + DupeTimers(self));
		}

		/// <summary>#1485 - an NPC's dupe is a new NPC of its def beside it, as Sphere's (a deep copy failed on its AI
		/// timer): it thinks with its own AI, and has none of the original's state (frozen, timers, the spawn gem's link).
		/// An item's dupe copies no timers either, as Sphere's, so one that can't be copied no longer fails it.</summary>
		private static string DupeTimers(Character self) {
			NPC original = (NPC) ThingDef.GetByDefname("c_a_jackrabbit").Create(self.X + 2, self.Y, self.Z, self.M);
			NPCAiTimer.Freeze(original, 600);
			original.AddTimer(UncopiedTimer.Key, new UncopiedTimer()).DueInSeconds = 600;
			original.AddTimer(CopiedTimer.Key, new CopiedTimer()).DueInSeconds = 600;
			Item gem = (Item) ThingDef.GetByDefname("i_dagger").Create(self.Backpack);
			original.SetTag(TagKey.Acquire("spawnGem"), gem);
			original.AddTriggerGroup(TriggerGroup.GetByDefname("e_spawned_char"));
			string line;
			NPC copy = null;
			bool itemDupe = false;
			try {
				copy = (NPC) original.Dupe();
				NPCAiTimer ai = NPCAiTimer.GetFor(copy);
				line = "npcDupe=" + ((copy != original) && (copy.Def == original.Def) && (Point2D.GetSimpleDistance(copy, original) <= 1) && (copy.M == original.M)) +
					" npcCopyThinks=" + ((ai != null) && (ai != NPCAiTimer.GetFor(original)) && !ai.IsPaused) +
					" npcCopyFresh=" + (!NPCAiTimer.IsFrozen(copy) && NPCAiTimer.IsFrozen(original)) +
					" timersStayBehind=" + (!copy.HasTimer(UncopiedTimer.Key) && !copy.HasTimer(CopiedTimer.Key) && original.HasTimer(CopiedTimer.Key)) +
					" spawnLinkDropped=" + (!copy.HasTag(TagKey.Acquire("spawnGem")) && !copy.HasTriggerGroup(TriggerGroup.GetByDefname("e_spawned_char")) &&
						original.HasTag(TagKey.Acquire("spawnGem")));
			} catch (Exception e) {
				line = "npcDupe=False(" + e.GetType().Name + ")";
			} finally {
				if (copy != null) {
					copy.Delete();
				}
			}
			Item withUncopied = (Item) ThingDef.GetByDefname("i_dagger").Create(self.Backpack);
			withUncopied.AddTimer(UncopiedTimer.Key, new UncopiedTimer()).DueInSeconds = 600;
			try {
				Item itemCopy = (Item) withUncopied.Dupe();
				itemDupe = !itemCopy.HasTimer(UncopiedTimer.Key);
				itemCopy.Delete();
			} catch (SEException) {
				itemDupe = false;
			}
			withUncopied.Delete();
			line += " itemDupeWithUncopiedTimer=" + itemDupe;
			line += " itemDupeLeavesRunningPlugins=" + DupeTimedPlugins.Check(self); //#1493
			original.RemoveTag(TagKey.Acquire("spawnGem")); //before the delete: the gem's count isn't this test's
			original.RemoveTriggerGroup(TriggerGroup.GetByDefname("e_spawned_char"));
			original.Delete();
			gem.Delete();
			return line;
		}

		/// <summary>#1485 - a timer that can be copied.</summary>
		[SaveableClass, DeepCopyableClass]
		public class CopiedTimer : BoundTimer {
			internal static readonly TimerKey Key = TimerKey.Acquire("_bootCopied_");

			[LoadingInitializer, DeepCopyImplementation]
			public CopiedTimer() {
			}

			protected override void OnTimeout(TagHolder cont) {
			}
		}

		/// <summary>#1485 - a timer with no copy implementation.</summary>
		[SaveableClass]
		public class UncopiedTimer : BoundTimer {
			internal static readonly TimerKey Key = TimerKey.Acquire("_bootUncopied_");

			[LoadingInitializer]
			public UncopiedTimer() {
			}

			protected override void OnTimeout(TagHolder cont) {
			}
		}
	}

	/// <summary>#1493 - a dupe leaves an item's running timer plugins with the original: the copy would get no timer and the
	/// plugin would never end. One waiting with no timer running, and a plain one, go along.</summary>
	internal static class DupeTimedPlugins {
		/// <summary>Checks that a dupe leaves a running timer plugin behind while copying paused and plain plugins.</summary>
		internal static bool Check(Character self) {
			PluginKey runningKey = PluginKey.Acquire("_dupeRunningProbe_"), waitingKey = PluginKey.Acquire("_dupeWaitingProbe_"),
				plainKey = PluginKey.Acquire("_dupePlainProbe_");
			Item kit = (Item) ThingDef.GetByDefname("i_dagger").Create(self.Backpack);
			Item copy = null;
			try {
				TimedProbePlugin running = (TimedProbePlugin) TimedProbePluginDef.instance.Create();
				kit.AddPlugin(runningKey, running);
				running.Timer = 600;
				TimedProbePlugin waiting = (TimedProbePlugin) TimedProbePluginDef.instance.Create();
				kit.AddPlugin(waitingKey, waiting);
				waiting.Timer = -1; //a paused timer: it goes along
				kit.AddPlugin(plainKey, KillCreditProbePluginDef.instance.Create());
				copy = (Item) kit.Dupe();
				int copied = 0;
				foreach (Plugin plugin in copy.GetAllPlugins()) {
					copied++;
				}
				Console.WriteLine("DUPE_TIMED_PLUGINS: running=" + (copy.GetPlugin(runningKey) != null) + " waiting=" + (copy.GetPlugin(waitingKey) != null)
					+ " plain=" + (copy.GetPlugin(plainKey) != null) + " copied=" + copied + " originalRunning=" + running.Timer);
				return (copy.GetPlugin(runningKey) == null) && (copy.GetPlugin(waitingKey) is TimedProbePlugin) && (copy.GetPlugin(plainKey) is KillCreditProbePlugin)
					&& (copied == 2) && (kit.GetPlugin(runningKey) == running) && (running.Timer > 500);
			} finally {
				if (copy != null) {
					copy.Delete();
				}
				kit.Delete();
			}
		}
	}

	public class TimedProbePluginDef : PluginDef {
		public static readonly TimedProbePluginDef instance =
			(TimedProbePluginDef) new TimedProbePluginDef("p_timed_probe", "C# scripts", -1).Register();

		public TimedProbePluginDef(string defname, string filename, int headerLine)
			: base(defname, filename, headerLine) {
		}

		protected override Plugin CreateImpl() {
			return new TimedProbePlugin();
		}

		public new static void Bootstrap() {
			RegisterPluginDef(typeof(TimedProbePluginDef), typeof(TimedProbePlugin));
		}
	}

	/// <summary>#1493 - a TimerPlugin that does nothing on its timer. Never saved.</summary>
	[DeepCopyableClass]
	[SaveableClass]
	public partial class TimedProbePlugin : TimerPlugin {
		[DeepCopyImplementation]
		public TimedProbePlugin(TimedProbePlugin copyFrom)
			: base(copyFrom) {
		}

		[LoadingInitializer]
		public TimedProbePlugin() {
		}

		public void On_Timer() {
		}
	}
}
