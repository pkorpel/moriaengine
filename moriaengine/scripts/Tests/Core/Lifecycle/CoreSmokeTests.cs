using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using SteamEngine.Common;
using SteamEngine.Persistence;
using SteamEngine.Regions;
using SteamEngine.Timers;

namespace SteamEngine.CompiledScripts {
	/// <summary>Owned scene setup, persistence inspection and cleanup for Protocol/Core/Lifecycle/CoreSmokeTests.</summary>
	/// <remarks>
	/// Both a recompile and a restart replace this script assembly and the world objects. Scene bookkeeping therefore lives
	/// in saved tags on the observer, actor and items, not in static fields. Saved object references resolve
	/// to their loaded counterparts, so the state and cleanup commands can find the same scene after reload.
	/// These tags are test bookkeeping, not gameplay ownership or behavior.
	/// </remarks>
	public static class CoreSmokeTests {
		private const string ActorAccount = "coresmokeactor";

		// Deliberately not saved: a new value proves the state command ran in a replacement script assembly.
		private static readonly string generation = Guid.NewGuid().ToString("N");

		// Each scene item's value is its actor reference. Cleanup can find it anywhere, even after it was moved.
		private static readonly TagKey owner = TagKey.Acquire("_coreSmokeOwner_");
		private const int TimerProbeCount = 500;

		// Slots of the scene's plugins on the observing admin and the sheep, so cleanup can remove the admin's.
		private static readonly PluginKey paralyzeKey = PluginKey.Acquire("_coreSmokeParalyze_");
		private static readonly PluginKey ignitionKey = PluginKey.Acquire("_coreSmokeIgnition_");
		private static readonly PluginKey craftingKey = PluginKey.Acquire("_coreSmokeCrafting_");
		private static readonly PluginKey queueKey = PluginKey.Acquire("_combatPlugin_");
		private static readonly PluginKey trackerKey = PluginKey.Acquire("_weaponSkillTarget_");
		private static readonly PluginKey chargeKey = PluginKey.Acquire("_magicCharge_");

		/// <summary>Scopes the fixed scene tag names to this test, e.g. "actor" becomes "_coreSmoke_actor".</summary>
		private static TagKey Key(string name) => TagKey.Acquire("_coreSmoke_" + name);

		/// <summary>Creates a movable scene for the ordinary actor and moves the observing admin beside it.</summary>
		[SteamFunction]
		public static void TestCoreSmokeSetup(Character self) {
			// self is the observing fixture admin; actions under test belong to this separate ordinary player.
			Player actor = AbstractAccount.GetByName(ActorAccount).Characters.OfType<Player>().Single();

			// The admin keeps the actor reference for state queries and its own Point4D for cleanup.
			// Register both before changing the scene so partial setup can still restore the observer.
			self.SetTag(Key("actor"), actor);
			self.SetTag(Key("observerOrigin"), new Point4D(self));

			// Unlike generation, this scene identity must survive save/load unchanged. Each phase includes it
			// in player speech, giving the client test a recognizable fence against older queued packets.
			actor.SetTag(Key("token"), Guid.NewGuid().ToString("N"));

			// Choose traversable terrain without moving the actor through the path under test.
			MovementSpeedTests.TestTeleportToOpenGround(actor);
			Point4D origin = new Point4D(actor);
			Point4D destination = null;
			int direction = 0;
			for (; direction < 8; direction++) {
				if (actor.GetMap().CheckMovement(actor, actor.MovementSettings, (Direction) direction, false,
						out int x, out int y, out int z)) {
					destination = new Point4D(x, y, z, actor.M);
					break;
				}
			}
			if (destination == null) {
				throw new InvalidOperationException("No ordinary-player step is available in the smoke scene.");
			}

			// Start facing away from the selected step so the client's first request turns without stepping.
			actor.Direction = (Direction) ((direction + 4) % 8);

			// origin/destination are the two Point4D endpoints; direction is the outward heading (0-7).
			// They remain fixed as the actor moves: the client walks outward before reload and back afterward.
			// Saving them prevents the loaded helper from redefining the expected path from the actor's new position.
			actor.SetTag(Key("origin"), origin);
			actor.SetTag(Key("destination"), destination);
			actor.SetTag(Key("direction"), direction);

			// Keep the observer in update range but off the actor's one-tile route.
			self.Go(origin.X + 2, origin.Y + 2, origin.Z, origin.M);

			// Free the disposable actor's hands so equipping the torch and .UseHand have an unambiguous target.
			actor.FindLayer(LayerNames.Hand1)?.Delete();
			actor.FindLayer(LayerNames.Hand2)?.Delete();

			// Prepare skill access and stamina; the client still opens the tracking UI and requests each move.
			actor.SetRealSkillValue((int) SkillName.Tracking, 1000);
			actor.Stam = actor.MaxStam;

			// Keep references to the surviving objects: torch follows the pickup/pack/equip path, while ground
			// is an untouched gold marker proving that ground content survives at the original tile.
			actor.SetTag(Key("torch"), Own(actor, "i_torch", origin));
			actor.SetTag(Key("ground"), Own(actor, "i_gold", origin));

			// beforePotion/afterPotion are integer serials, not object references: the first potion is deleted
			// before saving, and a tag must not try to persist a reference to that deleted object.
			// The second stays on the ground through reload and is consumed by the repeated client scenario.
			actor.SetTag(Key("beforePotion"), Own(actor, "i_potion_StrengthLess", origin).Uid);
			actor.SetTag(Key("afterPotion"), Own(actor, "i_potion_StrengthLess", origin).Uid);

			AddPluginsMadeInCode(self, actor, origin);
			EditRegions();
			TestCoreSmokeState(self);
		}

		/// <summary>
		/// #1163 - puts a plugin of every kind whose def is made in code on the observing admin, a sheep and a dagger. Such
		/// defs must exist before the world loads, or the loaded plugins are dropped.
		/// </summary>
		/// <remarks>
		/// The admin holds the player plugins, not the actor, whose client walks, drinks and equips in this scene.
		/// The sheep stands frozen on the admin's tile, off the actor's route, and holds paralysis, which a GM is immune to.
		/// </remarks>
		private static void AddPluginsMadeInCode(Character self, Player actor, Point4D origin) {
			NPC sheep = (NPC) ThingDef.GetByDefname("c_sheep_woolly").Create(self.X, self.Y, self.Z, self.M);
			sheep.SetTag(owner, actor);
			NPCAiTimer.Freeze(sheep, 7200);
			Item dagger = (Item) ThingDef.GetByDefname("i_dagger").Create(actor.Backpack);
			dagger.SetTag(owner, actor);
			actor.SetTag(Key("sheep"), sheep);
			actor.SetTag(Key("dagger"), dagger);

			// Combat and effect plugins, each lasting two hours so they are still running after the reload.
			WeaponSkillTargetQueuePlugin.AcquireCombatPlugin(sheep);
			WeaponSkillTargetTrackerPlugin.InstallTargetTracker(self, sheep);
			ParalyzeEffectPluginDef.Paralyze(sheep, paralyzeKey, TimeSpan.FromHours(2));
			WarcryEffectPlugin warcry = (WarcryEffectPlugin) WarcryEffectPluginDef.instance.Create();
			warcry.Init(sheep, EffectFlag.FromAbility | EffectFlag.HarmfulEffect, 1, TimeSpan.FromHours(2));
			self.AddPlugin(WarcryEffectPlugin.warcyEffectPluginKey, warcry);
			double chargeSeconds = ClassAbilitySettings.instance.chargeDurationSeconds;
			ClassAbilitySettings.instance.chargeDurationSeconds = 7200;
			try {
				MagicChargePlugin.AddCharge(self, MagicChargeSchool.Fire);
			} finally {
				ClassAbilitySettings.instance.chargeDurationSeconds = chargeSeconds;
			}

			// Discordance and ignition change stats when they start and give them back when they end.
			// Keep the values from before, so ending them after the reload can be compared.
			actor.SetTag(Key("sheepStats"), Stats(sheep));
			DiscordanceEffectPlugin discord = (DiscordanceEffectPlugin) DiscordanceEffectPluginDef.instance.Create();
			discord.discordEffectPower = 1000;
			sheep.AddPluginAsSimple(DiscordanceSkillDef.effectPluginKey, discord);
			discord.Timer = 7200;
			actor.SetTag(Key("observerRegen"), self.HitsRegenSpeed);
			IgnitionEffectPlugin ignition = (IgnitionEffectPlugin) IgnitionEffectPluginDef.instance.Create();
			ignition.Init(sheep, EffectFlag.FromAbility | EffectFlag.HarmfulEffect, 0.5, TimeSpan.FromHours(2));
			self.AddPlugin(ignitionKey, ignition);

			// Item, crafting and snooping plugins.
			PoisonedItemPlugin.Bind(dagger, PoisonKind.AbsoluteDamage, "smoke test poison", 10, 5);
			self.AddNewPlugin(craftingKey, CraftingProcessPluginDef.instance);
			SnoopingPlugin snoop = (SnoopingPlugin) self.AddNewPlugin(SnoopingPlugin.snoopedPluginKey, SnoopingPluginDef.instance);
			snoop.Timer = 7200;
		}

		/// <summary>
		/// #813 - edits the archive's static regions as a GM would: a flag on one, another deleted, a new one created.
		/// The save holds only these changes, applied on top of the archive map when the world loads.
		/// </summary>
		/// <remarks>Nothing restores these regions: the edits stay in this test's own world, whose snapshots teardown removes.</remarks>
		private static void EditRegions() {
			FlaggedRegion edited = (FlaggedRegion) StaticRegion.GetByDefname("a_Ereborsky_dul");
			edited.Flags = edited.Flags | RegionFlags.NoPvp;
			StaticRegion.GetByDefname("a_dum_2").Delete();
			FlaggedRegion created = new FlaggedRegion("a_test_gm_region", StaticRegion.GetByDefname("a_world"));
			if (!created.InitializeNewRegion("Test GM Region", new Point4D(100, 100, 0, 0),
					new List<ImmutableRectangle> { new ImmutableRectangle(90, 90, 110, 110) })) {
				throw new InvalidOperationException("The smoke scene's new region could not be created.");
			}
		}

		/// <summary>Strength, dexterity, intelligence and the three maximums, as one comparable value.</summary>
		private static string Stats(Character ch) =>
			ch.Str + "," + ch.Dex + "," + ch.Int + "," + ch.MaxHits + "," + ch.MaxMana + "," + ch.MaxStam;

		/// <summary>#1483 - a dupe of an item hears its triggers in the original's plugin order.</summary>
		[SteamFunction]
		public static void TestCoreSmokeDupe(Character self) {
			Player actor = (Player) self.GetTag(Key("actor"));
			Item original = (Item) ThingDef.GetByDefname("i_dagger").Create(actor.Backpack);
			original.SetTag(owner, actor);
			int n = 0;
			foreach (PluginDef def in new PluginDef[] { ConvictPluginDef.instance, CraftingProcessPluginDef.instance, HiddenPluginDef.instance, HungerPluginDef.instance }) {
				original.AddNewPlugin(PluginKey.Acquire("_coreSmokeDupe" + (n++) + "_"), def);
			}
			Item copy = (Item) original.Dupe();
			copy.SetTag(owner, actor);
			string originalOrder = PluginOrder(original);
			string copyOrder = PluginOrder(copy);
			copy.Delete();
			original.Delete();
			Console.WriteLine("CORE_SMOKE_DUPE: original=" + originalOrder + " copy=" + copyOrder);
		}

		/// <summary>The order in which the holder's plugins hear its triggers.</summary>
		private static string PluginOrder(PluginHolder holder) =>
			string.Join(",", holder.GetNonSimplePlugins().Select(plugin => plugin.Def.PrettyDefname));

		/// <summary>Ends discordance and ignition after the reload and reports whether the stats they took came back.</summary>
		[SteamFunction]
		public static void TestCoreSmokeEndEffects(Character self) {
			Player actor = (Player) self.GetTag(Key("actor"));
			Character sheep = (Character) actor.GetTag(Key("sheep"));
			sheep.DeletePlugin(DiscordanceSkillDef.effectPluginKey);
			self.DeletePlugin(ignitionKey);
			double regenBefore = ConvertTools.ToDouble(actor.GetTag(Key("observerRegen")));
			Console.WriteLine("CORE_SMOKE_EFFECTS_ENDED: sheepRestored=" + (Stats(sheep) == (string) actor.GetTag(Key("sheepStats"))) +
				" regenRestored=" + (Math.Abs(self.HitsRegenSpeed - regenBefore) < 1e-6) +
				" sheep=" + Stats(sheep) + " regen=" + self.HitsRegenSpeed);
		}

		/// <summary>#1360 - before the first save of a boot, the world load has reserved the save's buffers.</summary>
		[SteamFunction]
		public static void TestCoreSmokeSavePool(Character self) {
			long loaded = WorldSaver.LastLoadedBytes;
			long needed = (loaded + loaded / 8 + (1 << 20) - 1) >> 20;
			Console.WriteLine("CORE_SMOKE_SAVE_POOL: loaded=" + (loaded > 0) + " reserved=" + (WorldSaver.PooledSaveChunks >= needed) +
				" needed=" + needed + " pooled=" + WorldSaver.PooledSaveChunks);
		}

		/// <summary>Creates an item whose ownership remains discoverable after a script/world reload.</summary>
		private static Item Own(Player actor, string defname, Point4D point) {
			Item item = (Item) ThingDef.GetByDefname(defname).Create(point);

			// The saved actor reference scopes cleanup to this scene without depending on location or container.
			item.SetTag(owner, actor);
			return item;
		}

		/// <summary>Bounds the first potion effect's remaining lifetime for the save/load expiration check, then reports state.</summary>
		[SteamFunction]
		public static void TestCoreSmokePrepareSave(Character self) {
			Player actor = (Player) self.GetTag(Key("actor"));
			if (actor.GetPlugin(PotionEffectPlugin.MainSlot) is not PotionEffectPlugin effect) {
				throw new InvalidOperationException("The first potion must apply its effect before preparing the save.");
			}

			// Shorten only the real effect already applied by drinking, not its stat bonus or expiration callback.
			// Ten server-time seconds leave room to save/reload; the server clock pauses during recompile.
			effect.Timer = 10;
			TestCoreSmokeState(self);
		}

		/// <summary>Arms Global-bound timers whose callbacks report if their original world survives recompilation.</summary>
		[SteamFunction]
		public static void TestCoreSmokeArmTimerProbes(Character self) {
			// Keep the original owner alive from any original timer still reachable by the scheduler.
			var globals = Globals.Instance;
			for (int i = 0; i < TimerProbeCount; i++) {
				globals.AddTimer(TimerKey.Acquire("_coreSmokeTimer_" + i), new CoreSmokeTimerProbe(globals)).PeriodInSeconds = 0.1;
			}
			Console.WriteLine("CORE_SMOKE_TIMERS_ARMED: count=" + TimerProbeCount);
		}

		/// <summary>Reports how many probes are attached and how many callbacks have run on the current Globals.</summary>
		[SteamFunction]
		public static void TestCoreSmokeCheckTimerProbes(Character self) {
			int found = 0;
			int fired = 0;
			// Count the restored probes without stopping them, so the caller can wait for a real callback.
			for (int i = 0; i < TimerProbeCount; i++) {
				TimerKey key = TimerKey.Acquire("_coreSmokeTimer_" + i);
				if (Globals.Instance.GetTimer(key) is CoreSmokeTimerProbe probe) {
					found++;
					fired += probe.Fired;
				}
			}
			Console.WriteLine("CORE_SMOKE_TIMERS: found=" + found + " fired=" + fired);
		}

		/// <summary>Reports only existing state; this command never performs the scenario's actions.</summary>
		[SteamFunction]
		public static void TestCoreSmokeState(Character self) {
			// Follow the saved observer -> actor -> scene references. After reload these are loaded objects,
			// not references retained by the old script assembly.
			Player actor = (Player) self.GetTag(Key("actor"));
			Item torch = (Item) actor.GetTag(Key("torch"));
			Item ground = (Item) actor.GetTag(Key("ground"));
			Point4D origin = (Point4D) actor.GetTag(Key("origin"));
			Point4D destination = (Point4D) actor.GetTag(Key("destination"));
			int before = ConvertTools.ToInt32(actor.GetTag(Key("beforePotion")));
			int after = ConvertTools.ToInt32(actor.GetTag(Key("afterPotion")));
			PotionEffectPlugin effect = actor.GetPlugin(PotionEffectPlugin.MainSlot) as PotionEffectPlugin;

			// The client deserializes this into Scene and compares the complete report across recompile.
			// Current position is separate from the saved route; reporting state must not reset either.
			Console.WriteLine("CORE_SMOKE_STATE: " + JsonSerializer.Serialize(new {
				// Assembly identity changes; saved scene identity and object serials must not.
				Generation = generation, Token = (string) actor.GetTag(Key("token")),
				Actor = actor.Uid, Torch = torch.Uid, Pack = actor.Backpack.Uid, Ground = ground.Uid,
				BeforePotion = before, AfterPotion = after,
				X = actor.X, Y = actor.Y, Z = actor.Z, M = actor.M,
				OriginX = origin.X, OriginY = origin.Y, OriginZ = origin.Z,
				StepX = destination.X, StepY = destination.Y, StepZ = destination.Z,
				Direction = ConvertTools.ToInt32(actor.GetTag(Key("direction"))),

				// Public item state complements the observer's packet assertions, including the torch's lit model.
				TorchModel = torch.Model, TorchColor = torch.Color, TorchLayer = ((Equippable) torch).TypeDef.Layer,
				Equipped = torch.IsEquipped && (torch.Cont == actor),
				GroundPresent = ground.IsOnGround && (ground.X == origin.X) && (ground.Y == origin.Y) && (ground.M == origin.M),
				BeforeExists = PotionExists(actor, before), AfterExists = PotionExists(actor, after),

				// Strength plus the active plugin checks the saved potion effect, not merely its visual packet.
				// Timer seconds left distinguish an armed timer from a saved plugin with no running timer.
				// Remaining duration/cooldown readiness change with time; Linked checks the restored player session.
				Strength = actor.Str, Effect = effect != null, EffectSecondsLeft = effect?.Timer ?? -1,
				CanDrink = PotionDrinking.CanDrinkNow(actor), PLevel = actor.Account.MaxPLevel,
				Linked = actor.GameState != null,

				// Which of the plugins made in code are present, the order of the admin's, the stats their effects
				// changed next to the values from before the effects, and the edited regions: all must read the same
				// after the reload.
				Plugins = PresentPlugins(self, actor), PluginOrder = ScenePluginOrder(self),
				SheepStats = Stats((Character) actor.GetTag(Key("sheep"))), SheepBefore = (string) actor.GetTag(Key("sheepStats")),
				Regen = self.HitsRegenSpeed, RegenBefore = ConvertTools.ToDouble(actor.GetTag(Key("observerRegen"))),
				Regions = RegionReport()
			}));
		}

		/// <summary>Names the scene's plugins that are present, in a fixed order, e.g. "queue,tracker,paralyze".</summary>
		private static string PresentPlugins(Character self, Player actor) {
			Character sheep = (Character) actor.GetTag(Key("sheep"));
			Item dagger = (Item) actor.GetTag(Key("dagger"));
			var present = new (string Name, bool Found)[] {
				("queue", sheep.GetPlugin(queueKey) is WeaponSkillTargetQueuePlugin),
				("tracker", self.GetPlugin(trackerKey) is WeaponSkillTargetTrackerPlugin),
				("paralyze", sheep.GetPlugin(paralyzeKey) is ParalyzeEffectPlugin),
				("discord", sheep.GetPlugin(DiscordanceSkillDef.effectPluginKey) is DiscordanceEffectPlugin),
				("warcry", self.GetPlugin(WarcryEffectPlugin.warcyEffectPluginKey) is WarcryEffectPlugin),
				("charge", self.GetPlugin(chargeKey) is MagicChargePlugin),
				("ignition", self.GetPlugin(ignitionKey) is IgnitionEffectPlugin),
				("poison", PoisonedItemPlugin.GetPoisonPlugin(dagger) != null),
				("crafting", self.GetPlugin(craftingKey) is CraftingProcessPlugin),
				("snoop", self.GetPlugin(SnoopingPlugin.snoopedPluginKey) is SnoopingPlugin),
			};
			return string.Join(",", present.Where(p => p.Found).Select(p => p.Name));
		}

		/// <summary>#1483 - the trigger order of the scene's plugins on the admin, ignoring any other plugin the admin has.</summary>
		private static string ScenePluginOrder(Character self) {
			var scene = new HashSet<Plugin>(new[] { trackerKey, WarcryEffectPlugin.warcyEffectPluginKey, chargeKey, ignitionKey,
				craftingKey, SnoopingPlugin.snoopedPluginKey }.Select(self.GetPlugin).Where(plugin => plugin != null));
			return string.Join(",", self.GetNonSimplePlugins().Where(scene.Contains).Select(plugin => plugin.Def.PrettyDefname));
		}

		/// <summary>The region counts and the edited regions as GMs and the map lookup see them.</summary>
		private static string RegionReport() {
			FlaggedRegion edited = (FlaggedRegion) StaticRegion.GetByDefname("a_Ereborsky_dul");
			StaticRegion created = StaticRegion.GetByDefname("a_test_gm_region");
			Map map = Map.GetMap(0);
			// Counts catch a load that drops or duplicates archive regions while it applies the saved edits.
			int all = 0, fromScripts = 0, gmEdited = 0;
			foreach (StaticRegion region in StaticRegion.AllRegions) {
				all++;
				if (region.IsFromScripts) {
					fromScripts++;
				}
				// GM-created regions are left out: they reload without the GM-modified marker (#1747).
				if (region.IsFromScripts && region.IsGmModified) {
					gmEdited++;
				}
			}
			// The edited archive region keeps its origin, events and resources; only its flags change.
			return "all=" + all + " fromScripts=" + fromScripts + " gmEdited=" + gmEdited +
				" edited=0x" + ((int) edited.Flags).ToString("x", System.Globalization.CultureInfo.InvariantCulture) +
				" editedGm=" + edited.IsGmModified + " editedFromScripts=" + edited.IsFromScripts +
				" events=" + string.Join("+", edited.RegionEvents) + " resources=" + string.Join("+", edited.RegionResources) +
				" deleted=" + (StaticRegion.GetByDefname("a_dum_2") == null) +
				" created=" + ((created != null) && !created.IsFromScripts ? created.Name : "none") +
				" at100=" + map.GetRegionFor(100, 100)?.Defname + " at4740=" + map.GetRegionFor(4740, 2190)?.Defname;
		}

		/// <summary>
		/// Finds an owned scene potion without mistaking another item's reused serial for it.
		/// A serial alone is insufficient: drinking can create an empty flask after another potion was deleted.
		/// </summary>
		private static bool PotionExists(Player actor, int uid) =>
			Thing.UidGetItem(uid) is Item item && item.GetTag(owner) == actor &&
			item.Def == ThingDef.GetByDefname("i_potion_StrengthLess");

		/// <summary>Deletes the disconnected actor/account and its tagged items wherever they are, and restores the observer.</summary>
		[SteamFunction]
		public static void TestCoreSmokeCleanup(Character self) {
			// Remove probes even when setup or recompile assertions failed before the normal post-reload check.
			for (int i = 0; i < TimerProbeCount; i++) {
				Globals.Instance.DeleteTimer(TimerKey.Acquire("_coreSmokeTimer_" + i));
			}

			AbstractAccount account = AbstractAccount.GetByName(ActorAccount);
			if (account != null) {
				// Partial character creation can leave the account with no characters.
				foreach (Player actor in account.Characters.OfType<Player>()) {
					// The client test closes the socket and waits for detachment before invoking this command.
					if (actor.GameState != null) {
						throw new InvalidOperationException("Disconnect the smoke actor before cleanup.");
					}

					// Match the owner tag rather than deleting nearby world content. Search all things because
					// an assertion can fail with the torch on the ground, in the backpack or equipped, and the sheep is an NPC.
					// Materialize before deletion, which mutates Thing.AllThings.
					foreach (Thing thing in Thing.AllThings.Where(t => t.GetTag(owner) == actor).ToArray()) {
						thing.Delete();
					}
				}

				// Account deletion removes the disposable characters, their remaining carried items and scene tags.
				account.Delete();
			}

			// The scene's plugins on the admin outlive the actor; remove them by their slots.
			foreach (PluginKey key in new[] { trackerKey, WarcryEffectPlugin.warcyEffectPluginKey, chargeKey, ignitionKey,
					craftingKey, SnoopingPlugin.snoopedPluginKey }) {
				self.DeletePlugin(key);
			}

			// observerOrigin belongs to the admin, not the disposable actor, so restore it explicitly,
			// including its plane and height. These saved tags also remain usable after a recompile.
			if (self.GetTag(Key("observerOrigin")) is Point4D origin) {
				self.Go(origin);
			}

			// The admin survives the test; remove its references to the scene and the position backup.
			// Actor/item tags disappear with the disposable objects instead of needing individual removal.
			self.RemoveTag(Key("actor"));
			self.RemoveTag(Key("observerOrigin"));
			Console.WriteLine("CORE_SMOKE_CLEANED: " + (AbstractAccount.GetByName(ActorAccount) == null));
		}
	}

	/// <summary>Counts callbacks from the current smoke world and identifies callbacks from its replaced predecessor.</summary>
	[SaveableClass, DeepCopyableClass]
	public class CoreSmokeTimerProbe : BoundTimer {
		// Not saved: only callbacks on each replacement probe can satisfy the post-reload check.
		internal int Fired;
		// Not saved: loaded probes bind only to the replacement owner.
		private readonly Globals originalOwner;

		[LoadingInitializer, DeepCopyImplementation]
		public CoreSmokeTimerProbe() {
		}

		public CoreSmokeTimerProbe(Globals originalOwner) {
			this.originalOwner = originalOwner;
		}

		/// <summary>Records a reloaded callback or reports that a timer ran for an obsolete Globals instance.</summary>
		protected override void OnTimeout(TagHolder cont) {
			// A callback on the replaced owner reports independently of the loaded callback count.
			if ((this.originalOwner ?? cont) != Globals.Instance) {
				Console.WriteLine("CORE_SMOKE_STALE_TIMER: old Globals callback");
			} else {
				this.Fired++;
			}
		}
	}
}
