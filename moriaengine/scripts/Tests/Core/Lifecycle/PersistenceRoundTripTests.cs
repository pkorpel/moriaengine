using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using SteamEngine.Persistence;
using SteamEngine.Regions;
using SteamEngine.Timers;

namespace SteamEngine.CompiledScripts {
	public static class PersistenceRoundTripTests {
		// Holds the serializer-backed value matrix and the second reference used for identity checks.
		private static readonly TagKey dataTK = TagKey.Acquire("_persistenceRoundTripData_");
		private static readonly TagKey sameDataTK = TagKey.Acquire("_persistenceRoundTripSameData_");
		// Stores an enum value on the character to verify tag type restoration.
		private static readonly TagKey enumTagTK = TagKey.Acquire("_persistenceRoundTripEnumTag_");
		private static readonly TagKey defTagTK = TagKey.Acquire("_persistenceRoundTripDefTag_");
		// Names the saved character timer and the deferred death timer.
		private static readonly TimerKey timerTK = TimerKey.Acquire("_persistenceRoundTripTimer_");
		private static readonly TimerKey corpseKillTimerTK = TimerKey.Acquire("_persistenceRoundTripCorpseKill_");

		/// <summary>Writes an untouched world so the protocol test can verify that the `//Defs` section has no entries.</summary>
		[SteamFunction]
		public static void TestPersistenceBaselineSave(Character self) {
			Globals.Save();
			SaveTimings timings = WorldSaver.LastTimings;
			Console.WriteLine("PERSISTENCE_BASELINE: success=" + timings.Success + " folder=" + timings.Folder + " |");
		}

		/// <summary>Changes representative live state and schedules a deferred corpse for the round-trip save.</summary>
		[SteamFunction]
		public static void TestPersistencePrepare(Character self) {
			Player player = (Player) self;
			NPCDef rabbitDef = (NPCDef) ThingDef.GetByDefname("c_a_jackrabbit");

			// A real item and duplicate references prove that thing identity is reconstructed, not just its printed value.
			Item item = (Item) ThingDef.GetByDefname("i_gem_amethyst").Create(self.Backpack);
			Item deletedItem = (Item) ThingDef.GetByDefname("i_gem_amethyst").Create(self.Backpack);

			RaceNationPlugin.GetOrInstallPlugin(player).Race = Race.Human;
			// Ereboran defaults to Gondor, so the loaded Mordor value must come from persisted realm state.
			RaceNationPlugin.GetOrInstallPlugin(player).Nation = Nation.Ereboran;
			player.Realm = Realm.Mordor;
			self.Flag_Invulnerable = true;
			self.Flag_Insubst = true;
			self.HitsRegenSpeed = 1.0;
			self.Hits = (short) (self.MaxHits - 10);
			rabbitDef.SetTag(defTagTK, "persistence-def-tag");
			GatheringDelaySystem.BaseDelaySeconds = 7.5;
			self.SetTag(enumTagTK, PersistenceRoundTripEnum.Persisted);

			// This saveable object holds primitive, reference, framework and collection values together.
			var data = new PersistenceRoundTripData {
				Integer = 123456,
				Decimal = 12.5,
				Enabled = true,
				Text = "persistence-round-trip",
				ObjectValue = "boxed-string",
				ObjectNumber = 41,
				RealmValue = Realm.Mordor,
				WideEnum = PersistenceRoundTripEnum.Persisted,
				Flags = PersistenceRoundTripFlags.First | PersistenceRoundTripFlags.Second,
				Thing = item,
				SameThing = item,
				DeletedThing = deletedItem,
				Character = self,
				World = Globals.Instance,
				Def = rabbitDef,
				Plugin = RaceNationPlugin.GetInstalledPlugin(player),
				SavedPluginKey = PluginKey.Acquire("_persistenceRoundTripPluginKey_"),
				Point2 = new Point2D(123, 456),
				Point3 = new Point3D(123, 456, 7),
				Point4 = new Point4D(123, 456, 7, 2),
				Date = new DateTime(2020, 3, 4, 5, 6, 7, DateTimeKind.Utc),
				Duration = TimeSpan.FromTicks(123456789),
				Address = IPAddress.Parse("192.0.2.7"),
				Resources = ResourcesListParser.Parse("4 i_gold"),
				Integers = new[] { 11, 22, 33 },
				List = new List<int> { 7, 8, 9 },
				Dictionary = new Dictionary<string, int> { { "answer", 42 } },
				Table = new Hashtable { { "answer", 42 } },
				ArrayList = new ArrayList { "first", 17 }
			};
			// Keep the deleted reference in the object so the save must encode it as null.
			deletedItem.Delete();

			// Each collection has one alias and one separate instance with the same contents.
			data.SameIntegers = data.Integers;
			data.OtherIntegers = new[] { 11, 22, 33 };
			data.SameList = data.List;
			data.OtherList = new List<int> { 7, 8, 9 };
			self.SetTag(dataTK, data);
			self.SetTag(sameDataTK, data);

			// The separate persisted timer remains armed long enough for both boots and reports.
			self.AddTimer(timerTK, new PersistenceRoundTripTimer()).DueInSeconds = 2 * 60 * 60;

			// Death runs on the timer worker so the test observes the ordinary corpse creation path.
			NPC rabbit = (NPC) rabbitDef.Create(self.X + 1, self.Y, self.Z, self.M);
			rabbit.Direction = Direction.SouthWest;
			self.AddTimer(corpseKillTimerTK, new PersistenceRoundTripCorpseTimer(rabbit)).DueInSeconds = 0;
			Console.WriteLine(FormattableString.Invariant($"PERSISTENCE_PREPARED: item={item.Uid} |"));
		}

		/// <summary>Saves the changed world and reports the exact folder for on-disk def and instance assertions.</summary>
		[SteamFunction]
		public static void TestPersistenceSaveRoundTrip(Character self) {
			Globals.Save();
			SaveTimings timings = WorldSaver.LastTimings;
			Console.WriteLine("PERSISTENCE_SAVE: success=" + timings.Success + " folder=" + timings.Folder + " |");
		}

		/// <summary>Reports loaded values and identity, using the item and corpse UIDs supplied by the test client.</summary>
		[SteamFunction]
		public static void TestPersistenceReport(Character self, ScriptArgs sa) {
			// Look up the original objects by UID independently of the tags whose persistence is under test.
			string[] uids = sa.Args.Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries);
			if (uids.Length != 2) {
				throw new ArgumentException("Expected the item and corpse UIDs.", nameof(sa));
			}
			var item = Thing.UidGetItem(int.Parse(uids[0], CultureInfo.InvariantCulture)) as Item;
			var corpse = Thing.UidGetItem(int.Parse(uids[1], CultureInfo.InvariantCulture)) as Corpse;

			Player player = (Player) self;
			var data = self.GetTag(dataTK) as PersistenceRoundTripData;
			var sameData = self.GetTag(sameDataTK) as PersistenceRoundTripData;
			var racePlugin = RaceNationPlugin.GetInstalledPlugin(player);
			var realmPlugin = RealmPlugin.GetInstalledPlugin(self);
			var regenPlugin = self.HasPlugin(RegenerationPlugin.regenerationsPluginKey);
			var rabbitDef = (NPCDef) ThingDef.GetByDefname("c_a_jackrabbit");
			bool numbers = data != null && data.Integer == 123456 && data.Decimal == 12.5 && data.Enabled &&
				data.Text == "persistence-round-trip" && data.ObjectValue is string boxed && boxed == "boxed-string" &&
				data.ObjectNumber is int boxedNumber && boxedNumber == 41;
			bool enums = data != null && data.RealmValue == Realm.Mordor && data.WideEnum == PersistenceRoundTripEnum.Persisted &&
				data.Flags == (PersistenceRoundTripFlags.First | PersistenceRoundTripFlags.Second) &&
				self.GetTag(enumTagTK) is PersistenceRoundTripEnum tagEnum && tagEnum == PersistenceRoundTripEnum.Persisted;
			bool points = data?.Point2 is { X: 123, Y: 456 } && data.Point3 is { X: 123, Y: 456, Z: 7 } &&
				data.Point4 is { X: 123, Y: 456, Z: 7, M: 2 };
			bool pluginKey = data != null && ReferenceEquals(data.SavedPluginKey, PluginKey.Acquire("_persistenceRoundTripPluginKey_"));
			bool dateTime = data != null && data.Date.Ticks == new DateTime(2020, 3, 4, 5, 6, 7, DateTimeKind.Utc).Ticks &&
				data.Duration.Ticks == 123456789;
			bool resources = data != null && data.Resources.ToParsableString() == "4 i_gold";
			bool collections = data != null && string.Join(",", data.Integers) == "11,22,33" &&
				string.Join(",", data.List) == "7,8,9" && data.Dictionary["answer"] == 42 &&
				(int) data.Table["answer"] == 42 && (string) data.ArrayList[0] == "first" &&
				(int) data.ArrayList[1] == 17;

			// Check identity after the contents checks because these probes mutate the loaded collections.
			var (arrayShared, arrayIndependent) = CheckCollectionIdentity(data?.Integers, data?.SameIntegers, data?.OtherIntegers);
			var (listShared, listIndependent) = CheckCollectionIdentity(data?.List, data?.SameList, data?.OtherList);
			bool timer = self.GetTimer(timerTK) != null && self.GetTimer(timerTK).DueInSeconds > 0;
			bool pluginIdentity = data != null && ReferenceEquals(data.Plugin, racePlugin) && racePlugin != null &&
				realmPlugin != null && realmPlugin.Realm == Realm.Mordor;
			bool identity = data != null && ReferenceEquals(data, sameData);
			bool thingIdentity = data != null && item != null && item.Cont == self.Backpack &&
				item.Def == ThingDef.GetByDefname("i_gem_amethyst") &&
				ReferenceEquals(data.Thing, item) && ReferenceEquals(data.Thing, data.SameThing);
			bool deletedThing = data != null && data.DeletedThing == null;
			bool selfIdentity = data != null && ReferenceEquals(data.Character, self);
			bool worldIdentity = data != null && ReferenceEquals(data.World, Globals.Instance);
			bool defIdentity = data != null && ReferenceEquals(data.Def, rabbitDef);

			Console.WriteLine("PERSISTENCE_ROUNDTRIP: sameObject=" + identity + " thingIdentity=" + thingIdentity +
				" deletedThing=" + deletedThing +
				" selfIdentity=" + selfIdentity + " worldIdentity=" + worldIdentity + " defIdentity=" + defIdentity +
				" pluginIdentity=" + pluginIdentity + " numbers=" + numbers + " enumTypes=" + enums +
				" points=" + points + " pluginKey=" + pluginKey + " dateTime=" + dateTime +
				" ipAddress=" + (data?.Address?.Equals(IPAddress.Parse("192.0.2.7")) == true) +
				" resources=" + resources + " collections=" + collections +
				" arrayShared=" + arrayShared + " arrayIndependent=" + arrayIndependent +
				" listShared=" + listShared + " listIndependent=" + listIndependent + " timer=" + timer +
				" corpseDirection=" + (corpse == null ? "missing" : corpse.Direction.ToString()) +
				" invul=" + self.Flag_Invulnerable + " insubst=" + self.Flag_Insubst + " race=" + player.Race +
				" nation=" + player.Nation + " realm=" + player.Realm + " regenPlugin=" + regenPlugin +
				" defMoveRate=" + rabbitDef.MoveRate.ToString(CultureInfo.InvariantCulture) + " defTag=" +
				(rabbitDef.GetTag(defTagTK) ?? "missing") + " gatherDelay=" +
				GatheringDelaySystem.BaseDelaySeconds.ToString(CultureInfo.InvariantCulture) + " |");
		}

		/// <summary>Reports whether an alias shares a mutation and whether a separate, equal collection remains unchanged.</summary>
		private static (bool shared, bool independent) CheckCollectionIdentity(IList<int> values, IList<int> alias, IList<int> separate) {
			if (values == null || values.Count == 0) {
				return (false, false);
			}

			// Confirm that the separate instance starts with equal contents, then change only the first entry.
			bool separateAndEqual = separate != null && !ReferenceEquals(values, separate) && values.SequenceEqual(separate);
			int original = values[0];
			values[0] = original + 1;
			return (ReferenceEquals(values, alias) && alias[0] == original + 1, separateAndEqual && separate[0] == original);
		}
	}

	[SaveableClass]
	public sealed class PersistenceRoundTripData {
		[LoadingInitializer]
		public PersistenceRoundTripData() {
		}

		[SaveableData] public int Integer;
		[SaveableData] public double Decimal;
		[SaveableData] public bool Enabled;
		[SaveableData] public string Text;
		[SaveableData] public object ObjectValue;
		[SaveableData] public object ObjectNumber;
		[SaveableData] public Realm RealmValue;
		[SaveableData] public PersistenceRoundTripEnum WideEnum;
		[SaveableData] public PersistenceRoundTripFlags Flags;
		[SaveableData] public Thing Thing;
		[SaveableData] public Thing SameThing;
		[SaveableData] public Thing DeletedThing;
		[SaveableData] public Thing Character;
		[SaveableData] public Globals World;
		[SaveableData] public NPCDef Def;
		[SaveableData] public Plugin Plugin;
		[SaveableData] public PluginKey SavedPluginKey;
		[SaveableData] public Point2D Point2;
		[SaveableData] public Point3D Point3;
		[SaveableData] public Point4D Point4;
		[SaveableData] public DateTime Date;
		[SaveableData] public TimeSpan Duration;
		[SaveableData] public IPAddress Address;
		[SaveableData] public ResourcesList Resources;
		[SaveableData] public int[] Integers;
		[SaveableData] public int[] SameIntegers;
		[SaveableData] public int[] OtherIntegers;
		[SaveableData] public List<int> List;
		[SaveableData] public List<int> SameList;
		[SaveableData] public List<int> OtherList;
		[SaveableData] public Dictionary<string, int> Dictionary;
		[SaveableData] public Hashtable Table;
		[SaveableData] public ArrayList ArrayList;
	}

	public enum PersistenceRoundTripEnum : ulong {
		Persisted = 12345
	}

	[Flags]
	public enum PersistenceRoundTripFlags : ulong {
		First = 1,
		Second = 1024
	}

	[SaveableClass]
	public sealed class PersistenceRoundTripTimer : BoundTimer {
		[LoadingInitializer]
		public PersistenceRoundTripTimer() {
		}

		/// <summary>Expires without changing world state; the test checks that this timer remains armed after reload.</summary>
		protected override void OnTimeout(TagHolder cont) {
			Console.WriteLine("PERSISTENCE_TIMER_EXPIRED");
		}
	}

	[SaveableClass]
	public sealed class PersistenceRoundTripCorpseTimer : BoundTimer {
		private NPC victim;

		[LoadingInitializer]
		public PersistenceRoundTripCorpseTimer() {
		}

		/// <summary>Creates a timer that will kill the test-owned rabbit when it fires.</summary>
		public PersistenceRoundTripCorpseTimer(NPC victim) {
			this.victim = victim;
		}

		/// <summary>Kills the test rabbit and reports the new corpse's UID and direction after normal death handling.</summary>
		protected override void OnTimeout(TagHolder cont) {
			int x = this.victim.X;
			int y = this.victim.Y;
			Map map = this.victim.GetMap();
			// Ignore any corpses already in range so the reported UID belongs to this death.
			var corpses = map.GetThingsInRange(x, y, 1).OfType<Corpse>().ToHashSet();
			this.victim.CauseDeath(this.victim);
			var corpse = map.GetThingsInRange(x, y, 1).OfType<Corpse>().SingleOrDefault(found => !corpses.Contains(found));
			if (corpse == null) {
				throw new InvalidOperationException("The deferred rabbit death did not create a corpse.");
			}
			Console.WriteLine(FormattableString.Invariant($"PERSISTENCE_CORPSE_READY: corpse={corpse.Uid} direction={corpse.Direction} |"));
		}
	}
}
