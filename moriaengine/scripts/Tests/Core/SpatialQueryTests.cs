using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SteamEngine.Orchestration;
using SteamEngine.Regions;
using SteamEngine.UoData;

namespace SteamEngine.CompiledScripts {
	/// <summary>Exercises the live sector indexes for owned characters, ground items and multi components.</summary>
	public static partial class SpatialQueryTests {
		private const int Range = 3;

		/// <summary>Reports sector membership and collision through an owned player's scene and disposes its probes.</summary>
		[SteamFunction]
		public static void TestSectorLists(Character admin, ScriptArgs args) {
			// Reserve clear rows in separate sectors of the owned player's map.
			var self = (Character) Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			Map map = self.GetMap();
			byte m = self.M;
			int y = self.Y;
			int x = FindOpenRow(map, self.X + 40, y);
			int y2 = y + 17;
			int x2 = FindOpenRow(map, x + 33, y2);
			StringBuilder report = new StringBuilder("SECTOR_LISTS:");

			Point4D home = new Point4D(self);
			var probeArea = new ImmutableRectangle(x, y, x2, y2);
			var probes = new ThingProbeScope();
			bool restored = false;
			try {
				// Start with an NPC and an item on adjacent ground tiles.
				NPC npc = probes.Create<NPC>(ThingDef.GetByDefname("c_a_jackrabbit"), x, y, map.GetTileZ(x, y), m);
				NPCAiTimer.GetFor(npc).NeverSleeps = true;
				Item item = probes.Create<Item>(ThingDef.GetByDefname("i_dagger"), x + 1, y, map.GetTileZ(x + 1, y), m);
				Check(report, "made", Finds(map, x, y, npc, item, true, true));

				// Removing the probes from the old sector and inserting into the next must happen together.
				npc.P(x2, y2, map.GetTileZ(x2, y2), m);
				item.P(x2 + 1, y2, map.GetTileZ(x2 + 1, y2), m);
				Check(report, "movedAway", Finds(map, x, y, npc, item, false, false));
				Check(report, "movedHere", Finds(map, x2, y2, npc, item, true, true));

				// A disconnected NPC belongs only to the disconnected list until reconnect.
				npc.Disconnect();
				bool inDisconnects = Count(map.GetDisconnectsInRange(x2, y2, Range), npc) == 1;
				Check(report, "disconnected", Finds(map, x2, y2, npc, item, false, true, disconnected: true) && inDisconnects);
				npc.Reconnect();
				bool outOfDisconnects = Count(map.GetDisconnectsInRange(x2, y2, Range), npc) == 0;
				Check(report, "reconnected", Finds(map, x2, y2, npc, item, true, true) && outOfDisconnects);

				//a wall or field spell asks CanFit with characters: the NPC's own tile is taken, without them it's free
				bool fitsWithoutChars = map.CanFit(npc.X, npc.Y, npc.Z, 16, false, false, false);
				bool fitsWithChars = map.CanFit(npc.X, npc.Y, npc.Z, 16, false, true, false);
				//and an item that blocks: a wall on the free tile west of the NPC (CanFit's item loop)
				int wz = map.GetTileZ(x2 - 1, y2);
				bool freeBeforeWall = map.CanFit(x2 - 1, y2, wz, 16, false, false, false);
				Item wall = probes.Create<Item>(ThingDef.GetByDefname("i_wall_stone"), x2 - 1, y2, wz, m);
				bool wallBlocks = !map.CanFit(x2 - 1, y2, wz, 16, false, false, false);
				wall.Delete();
				bool fit = fitsWithoutChars && !fitsWithChars && freeBeforeWall && wallBlocks;
				Check(report, "fit", fit);
				if (!fit) {
					report.Append("(at=" + npc.X + "/" + npc.Y + "/" + npc.Z + ",withoutChars=" + fitsWithoutChars + ",withChars=" + fitsWithChars +
						",freeBeforeWall=" + freeBeforeWall + ",wallBlocks=" + wallBlocks + ")");
				}

				// A contained item leaves the ground index and rejoins it on drop.
				item.Cont = self.Backpack;
				Check(report, "pickedUp", ReferenceEquals(item.Cont, self.Backpack) && Finds(map, x2, y2, npc, item, true, false));
				item.P(x2 + 1, y2, map.GetTileZ(x2 + 1, y2), m);
				Check(report, "dropped", Finds(map, x2, y2, npc, item, true, true));

				// The player belongs to both lists at the destination and neither at home while away.
				self.P(x2 - 1, y2, map.GetTileZ(x2 - 1, y2), m);
				bool player = (Count(map.GetCharsInRange(x2, y2, Range), self) == 1) && (Count(map.GetPlayersInRange(x2, y2), self) == 1) &&
					(Count(map.GetThingsInRange(x2, y2, Range), self) == 1) && (Count(map.GetNPCsInRectangle(new ImmutableRectangle(x2, y2, Range)), self) == 0) &&
					(Count(map.GetItemsInRange(x2, y2, Range), self) == 0) && IndexedAs(map, x2, y2, self, "Chars", player: true) &&
					IndexedAs(map, home.X, home.Y, self, null);
				self.P(home);
				restored = true;
				player &= Count(map.GetCharsInRange(x2, y2, Range), self) == 0 &&
					Count(map.GetPlayersInRange(x2, y2), self) == 0;
				Check(report, "player", player);
			} finally {
				// Check the source, destination and restored player lists even if a probe fails early.
				probes.Finish("SECTOR_LISTS_CLEANED", () => Point4D.Equals(home, self) &&
					ProbesAreAbsent(map, probeArea, probes.Things) && IndexedAs(map, x2, y2, self, null) &&
					IndexedAs(map, home.X, home.Y, self, "Chars", player: true), restored ? null : () => self.P(home));
			}
			Console.WriteLine(report.Append(" end").ToString());
		}

		/// <summary>Places a house across two sectors and checks the components in each against its model data.</summary>
		[SteamFunction]
		public static void TestSpatialMultiComponents(Character admin) {
			// Span an X seam without straddling a Y seam: the small house extends three tiles from its anchor.
			Map map = admin.GetMap();
			int x = (admin.X + 64) & ~15, y = (admin.Y & ~15) + 8;
			var west = new ImmutableRectangle(x - 16, y - 8, x - 1, y + 7);
			var east = new ImmutableRectangle(x, y - 8, x + 15, y + 7);
			var anchor = new Point4D(x, y, map.GetTileZ(x, y), map.M);
			var def = (MultiItemDef) ThingDef.GetByDefname("i_multi_house_stone_plaster_small");
			MultiData data = Service<IMultiDataCatalog>.I.GetByModel(def.Model);
			bool footprintEmpty = !HasMultiComponents(map, west) && !HasMultiComponents(map, east);
			var probes = new ThingProbeScope();
			var report = new StringBuilder("MULTI_COMPONENTS:");
			var failures = new List<string>();
			try {
				// This footprint belongs to the test only if both sectors start without any multis.
				if (!footprintEmpty) {
					throw new InvalidOperationException("The multi probe requires two sectors without other multis.");
				}
				probes.Create<Item>(def, x, y, anchor.Z, map.M);
				Check(report, "west", MatchesMultiComponents(map, west, anchor, data));
				Check(report, "east", MatchesMultiComponents(map, east, anchor, data));

				// Check order against the raw lists and measure the same nonempty range after warm-up.
				var rect = new ImmutableRectangle(x, y, 18);
				CompareInOrder("multisOrder", map.GetMultiComponentsInRange(x, y, 18),
					SectorWalk(map, rect, true, "MultiComponents"), failures, requireResults: true);
				Check(report, "ordered", failures.Count == 0);
				int before = failures.Count;
				CheckAllocation(Query("multis", () => {
					int count = 0;
					// Use a concrete foreach for the allocation check rather than boxing the range enumerable.
					foreach (var _ in map.GetMultiComponentsInRange(x, y, 18)) {
						count++;
					}
					return count;
				}), failures, requireResults: true);
				Check(report, "noAlloc", failures.Count == before);
			} finally {
				// Removing the house must unlink its components from both sectors.
				probes.Finish("MULTI_COMPONENTS_CLEANED", () =>
					!footprintEmpty || (!HasMultiComponents(map, west) && !HasMultiComponents(map, east)));
			}
			if (failures.Count != 0) {
				report.Append(" (").Append(string.Join(";", failures)).Append(')');
			}
			Console.WriteLine(report.ToString());
		}

		private static bool HasMultiComponents(Map map, ImmutableRectangle rect) =>
			SectorWalk(map, rect, false, "MultiComponents").Count != 0;

		/// <summary>Requires each model component expected in this sector exactly once at its translated position.</summary>
		private static bool MatchesMultiComponents(Map map, ImmutableRectangle rect, Point4D anchor, MultiData data) {
			var expected = new HashSet<MultiComponentDescription>();
			// Derive the expected set from the model, not from either sector's live component list.
			for (int i = 0; i < data.Count; i++) {
				var part = data[i];
				if (rect.Contains(anchor.X + part.OffsetX, anchor.Y + part.OffsetY)) {
					expected.Add(part);
				}
			}
			if (expected.Count == 0) {
				return false;
			}
			// The catalog describes both identity and relative coordinates; neither comes from the query under test.
			foreach (var part in map.GetMultiComponentsInRectangle(rect)) {
				var model = part.Mcd;
				if (!expected.Remove(model) || part.Id != model.ItemId || part.M != anchor.M ||
					(part.X, part.Y, part.Z) != (anchor.X + model.OffsetX, anchor.Y + model.OffsetY, anchor.Z + model.OffsetZ)) {
					return false;
				}
			}
			return expected.Count == 0;
		}

		/// <summary>The first x from x0 east where x-1, x and x+1 on row y have nothing blocking and nobody standing there,
		/// so CanFit at x answers only for what the test puts there.</summary>
		private static int FindOpenRow(Map map, int x0, int y) {
			for (int x = x0; x < x0 + 12; x++) {
				// The three probe tiles must share one sector, including the wall west of the NPC.
				if ((x & 15) is 0 or 15) {
					continue;
				}
				bool open = true;
				for (int dx = -1; dx <= 1; dx++) {
					open &= map.CanFit(x + dx, y, map.GetTileZ(x + dx, y), 16, false, true, false); //no surface asked: a slope's land Z isn't its average
				}
				if (open) {
					return x;
				}
			}
			throw new InvalidOperationException("No clear three-tile row near " + x0 + "," + y + ".");
		}

		/// <summary>Checks exact sector membership and live range results for the NPC and item.</summary>
		private static bool Finds(Map map, int x, int y, NPC npc, Item item, bool npcThere, bool itemThere, bool disconnected = false) {
			int npcs = npcThere ? 1 : 0;
			int items = itemThere ? 1 : 0;
			ImmutableRectangle rect = new ImmutableRectangle(x, y, Range);
			return IndexedAs(map, x, y, npc, npcThere ? "Chars" : disconnected ? "Disconnects" : null) &&
				IndexedAs(map, x, y, item, itemThere ? "Items" : null) &&
				(Count(map.GetCharsInRange(x, y, Range), npc) == npcs) &&
				(Count(map.GetNPCsInRectangle(rect), npc) == npcs) &&
				(Count(map.GetNPCsInLoadedSectors(rect), npc) == npcs) &&
				(Count(map.GetThingsInRange(x, y, Range), npc) == npcs) &&
				(Count(map.GetItemsInRange(x, y, Range), item) == items) &&
				(Count(map.GetThingsInRange(x, y, Range), item) == items);
		}

		/// <summary>Checks exact membership of a Thing in the raw sector lists, regardless of its current coordinates.</summary>
		private static bool IndexedAs(Map map, int x, int y, Thing thing, string expectedList, bool player = false) {
			ImmutableRectangle cell = new ImmutableRectangle(x, y, 0);
			// A player is in both Chars and Players; any entry in another list would be stale or misplaced.
			foreach (string list in new[] { "Chars", "Items", "Disconnects", "Players" }) {
				int expected = list == expectedList || (player && list == "Players") ? 1 : 0;
				if (Count(SectorWalk(map, cell, false, list), thing) != expected) {
					return false;
				}
			}
			return true;
		}

		/// <summary>Checks that none of the owned Things remain in the affected raw sector lists after deletion.</summary>
		private static bool ProbesAreAbsent(Map map, ImmutableRectangle area, IEnumerable<Thing> probes) {
			var owned = new HashSet<Thing>(probes, ReferenceEqualityComparer.Instance);
			return !SectorWalk(map, area, false, "Chars", "Items", "Disconnects", "Players")
				.Exists(entry => owned.Contains((Thing) entry));
		}

		/// <summary>Counts references to the exact probe, excluding unrelated objects with the same model or type.</summary>
		private static int Count<T>(IEnumerable<T> found, Thing wanted) {
			int count = 0;
			// Count duplicates rather than stopping at the first matching reference.
			foreach (T thing in found) {
				if (ReferenceEquals(thing, wanted)) {
					count++;
				}
			}
			return count;
		}

		private static void Check(StringBuilder report, string step, bool ok) {
			report.Append(' ').Append(step).Append('=').Append(ok ? "True" : "False");
		}
	}
}
