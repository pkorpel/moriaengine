using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Text;
using SteamEngine.Communication.TCP;
using SteamEngine.Networking;
using SteamEngine.Orchestration;
using SteamEngine.Regions;

namespace SteamEngine.CompiledScripts {
	public static partial class SpatialQueryTests {
		private const int Calls = 50;

		/// <summary>Compares the shared map's queries and enumerates through deletion of owned NPCs only.</summary>
		[SteamFunction]
		public static void TestRangeQueries(Character admin, ScriptArgs args) {
			var self = (Character) Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			Map map = self.GetMap();
			byte m = self.M;
			Point4D home = new Point4D(self.X, self.Y, self.Z, self.M);
			//a sector corner two sectors east of the player: the things around it lie in four sectors
			int cx = (self.X + 40) & ~15;
			int cy = self.Y & ~15;
			var probes = new ThingProbeScope();
			var probeArea = new ImmutableRectangle(cx, cy, 7);
			var report = new StringBuilder("RANGE_QUERIES:");
			try {
				// Spread owned items and NPCs across the corner, then put the player within query range.
				NPCDef rabbit = (NPCDef) ThingDef.GetByDefname("c_a_jackrabbit");
				ItemDef dagger = (ItemDef) ThingDef.GetByDefname("i_dagger");
				int[] offsets = { -7, -3, -1, 0, 2, 6 };
				foreach (int dx in offsets) {
					foreach (int dy in offsets) {
						int x = cx + dx, y = cy + dy;
						if (((dx + dy) & 3) == 0) {
							NPC npc = probes.Create<NPC>(rabbit, x, y, map.GetTileZ(x, y), m);
							NPCAiTimer.GetFor(npc).NeverSleeps = true;
						} else {
							probes.Create<Item>(dagger, x, y, map.GetTileZ(x, y), m);
						}
					}
				}
				NPC gone = probes.Create<NPC>(rabbit, cx + 1, cy - 2, map.GetTileZ(cx + 1, cy - 2), m);
				gone.Disconnect();
				self.P(cx - 2, cy + 1, map.GetTileZ(cx - 2, cy + 1), m);

				//around the corner, one tile, wider than a sector, off-centre, and over the map's edge
				var areas = new List<int[]> {
					new[] { cx, cy, 5 }, new[] { cx + 2, cy, 0 }, new[] { cx - 1, cy + 1, 20 }, new[] { 3, 3, 8 }
				};
				var mismatches = new List<string>();
				foreach (int[] a in areas) {
					CompareAll(map, m, new ImmutableRectangle(a[0], a[1], a[2]), a[0], a[1], a[2], mismatches);
				}
				CompareRectangle(map, m, new ImmutableRectangle(cx - 10, cy - 2, cx + 3, cy + 9), mismatches);
				int hx = home.X, hy = home.Y; //statics: the spawn point has one just east of it (#788)
				CompareStatics(map, hx, hy, 6, mismatches);
				// Check order against the sectors' own lists, independently of the range queries.
				var liveArea = new ImmutableRectangle(cx, cy, 20);
				CompareInOrder("thingsOrder", map.GetThingsInRange(cx, cy, 20), SectorWalk(map, liveArea, true, "Chars", "Items"), mismatches);
				CompareInOrder("charsOrder", map.GetCharsInRange(cx, cy, 20), SectorWalk(map, liveArea, true, "Chars"), mismatches);
				CompareInOrder("staticsOrder", map.GetStaticsAndMultiComponentsInRange(hx, hy, 18),
					SectorWalk(map, new ImmutableRectangle(hx, hy, 18), true, "Statics", "MultiComponents"), mismatches, requireResults: true);
				//LScript reaches a query by reflection and walks it as an IEnumerable (OpNode_Foreach): the boxed struct
				int inCSharp = 0;
				foreach (Thing t in map.GetThingsInRange(cx, cy, 5)) {
					inCSharp++;
				}
				object inLScript = Service<IFunctionRegistry>.I.Find("f_rangequery_lscript_count").Run(self, cx, cy); // SpatialQueryTests.scp
				if ((inCSharp == 0) || (Convert.ToInt32(inLScript) != inCSharp)) {
					mismatches.Add("lscript found " + inLScript + " expected " + inCSharp);
				}
				report.Append(" match=").Append(mismatches.Count == 0);
				if (mismatches.Count > 0) {
					report.Append("(").Append(string.Join(";", mismatches)).Append(")");
				}

				// Measure allocations only in the warmed queries, not in constructing their inputs.
				var allocating = new List<string>();
				Thing seen = probes.Things[0];
				ImmutableRectangle rect14 = new ImmutableRectangle(cx, cy, 14); //made once: a rectangle is an allocation of its own
				var queries = new List<KeyValuePair<string, Func<int>>> {
					Query("chars", () => { int c = 0; foreach (AbstractCharacter t in map.GetCharsInRange(cx, cy, 14)) { c++; } return c; }),
					Query("things", () => { int c = 0; foreach (Thing t in map.GetThingsInRange(cx, cy, 18)) { c++; } return c; }),
					Query("items", () => { int c = 0; foreach (AbstractItem t in map.GetItemsInRange(cx, cy, 18)) { c++; } return c; }),
					Query("npcs", () => { int c = 0; foreach (AbstractCharacter t in map.GetNPCsInRectangle(rect14)) { c++; } return c; }),
					Query("npcsLoaded", () => { int c = 0; foreach (AbstractCharacter t in map.GetNPCsInLoadedSectors(rect14)) { c++; } return c; }),
					Query("players", () => { int c = 0; foreach (AbstractCharacter t in map.GetPlayersInRange(cx, cy, 18)) { c++; } return c; }),
					Query("disconnects", () => { int c = 0; foreach (Thing t in map.GetDisconnectsInRange(cx, cy, 18)) { c++; } return c; }),
					Query("connections", () => { int c = 0; foreach (GameState t in map.GetConnectionsInRange(cx, cy, 18)) { c++; } return c; }),
					Query("whoCanSee", () => { int c = 0; foreach (GameState t in map.GetConnectionsWhoCanSee(seen)) { c++; } return c; }),
					Query("statics", () => { int c = 0; foreach (AbstractInternalItem t in map.GetStaticsAndMultiComponentsInRange(hx, hy, 18)) { c++; } return c; }),
					Query("onCoords", () => { int c = 0; foreach (AbstractInternalItem t in map.GetStaticsAndMultiComponentsOnCoords(hx + 1, hy)) { c++; } return c; })
				};
				foreach (var q in queries) {
					CheckAllocation(q, allocating, requireResults: q.Key != "onCoords");
				}
				report.Append(" noAlloc=").Append(allocating.Count == 0);
				if (allocating.Count > 0) {
					report.Append("(").Append(string.Join(";", allocating)).Append(")");
				}

				// Derive the expected identities from owned state, not from the query under test.
				var pending = new HashSet<Thing>(ReferenceEqualityComparer.Instance);
				foreach (Thing thing in probes.Things) {
					if (thing is NPC && !thing.Flag_Disconnected && rect14.Contains(thing)) {
						pending.Add(thing);
					}
				}
				var deleted = new HashSet<Thing>(ReferenceEqualityComparer.Instance);
				bool deletesCleanly = pending.Count >= 3;
				// The enumerator must visit every owned NPC even when the current entry is removed.
				foreach (AbstractCharacter ch in map.GetNPCsInRectangle(rect14)) {
					if (pending.Remove(ch)) {
						ch.Delete();
						deleted.Add(ch);
					} else if (deleted.Contains(ch)) {
						deletesCleanly = false;
					}
				}
				// A second walk must not return any of the removed entries.
				foreach (AbstractCharacter ch in map.GetNPCsInRectangle(rect14)) {
					deletesCleanly &= !deleted.Contains(ch);
				}
				report.Append(" deleteWhileWalking=").Append(deletesCleanly && pending.Count == 0);
			} finally {
				// Verify the raw lists as well as coordinates, including when setup stops early.
				probes.Finish("RANGE_QUERIES_CLEANED", () => Point4D.Equals(home, self) &&
					ProbesAreAbsent(map, probeArea, probes.Things) && IndexedAs(map, cx - 2, cy + 1, self, null) &&
					IndexedAs(map, home.X, home.Y, self, "Chars", player: true), () => self.P(home));
			}
			Console.WriteLine(report.Append(" end").ToString());
		}

		private static KeyValuePair<string, Func<int>> Query(string name, Func<int> query) {
			return new KeyValuePair<string, Func<int>>(name, query);
		}

		/// <summary>Reports allocations after warm-up and optionally requires the query to visit at least one entry.</summary>
		private static void CheckAllocation(KeyValuePair<string, Func<int>> query, List<string> failures, bool requireResults) {
			// First use can compile the code and load sectors; neither is part of the measured walk.
			int found = query.Value();
			long before = GC.GetAllocatedBytesForCurrentThread();
			for (int i = 0; i < Calls; i++) {
				query.Value();
			}
			long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
			if (bytes != 0) {
				failures.Add(query.Key + "=" + bytes + "B over " + Calls + " calls");
			}
			if (requireResults && found == 0) {
				failures.Add(query.Key + " found nothing");
			}
		}

		/// <summary>Each query by range and by the same rectangle against the brute-force look.</summary>
		private static void CompareAll(Map map, byte m, ImmutableRectangle rect, int x, int y, int range, List<string> mismatches) {
			string at = x + "," + y + "," + range;
			Compare("chars@" + at, map.GetCharsInRange(x, y, range), Brute(m, rect, t => (t is AbstractCharacter) && !t.Flag_Disconnected), mismatches);
			Compare("things@" + at, map.GetThingsInRange(x, y, range), Brute(m, rect, t => !t.Flag_Disconnected), mismatches);
			Compare("items@" + at, map.GetItemsInRange(x, y, range), Brute(m, rect, t => t is AbstractItem), mismatches);
			Compare("players@" + at, map.GetPlayersInRange(x, y, range), Brute(m, rect, t => (t is AbstractCharacter) && t.IsPlayer && !t.Flag_Disconnected), mismatches);
			Compare("disconnects@" + at, map.GetDisconnectsInRange(x, y, range), Brute(m, rect, t => t.Flag_Disconnected), mismatches);
			CompareRectangle(map, m, rect, mismatches);
			var conns = new List<object>();
			foreach (AbstractCharacter player in Brute(m, rect, t => (t is AbstractCharacter) && t.IsPlayer && !t.Flag_Disconnected)) {
				if (player.GameState != null) {
					conns.Add(player.GameState);
				}
			}
			Compare("connections@" + at, map.GetConnectionsInRange(x, y, range), conns, mismatches);
		}

		private static void CompareRectangle(Map map, byte m, ImmutableRectangle rect, List<string> mismatches) {
			string at = rect.ToString();
			Compare("charsRect@" + at, map.GetCharsInRectangle(rect), Brute(m, rect, t => (t is AbstractCharacter) && !t.Flag_Disconnected), mismatches);
			Compare("thingsRect@" + at, map.GetThingsInRectangle(rect), Brute(m, rect, t => !t.Flag_Disconnected), mismatches);
			Compare("itemsRect@" + at, map.GetItemsInRectangle(rect), Brute(m, rect, t => t is AbstractItem), mismatches);
			Compare("npcsRect@" + at, map.GetNPCsInRectangle(rect), Brute(m, rect, t => (t is AbstractCharacter) && !t.IsPlayer && !t.Flag_Disconnected), mismatches);
			Compare("npcsLoaded@" + at, map.GetNPCsInLoadedSectors(rect), Brute(m, rect, t => (t is AbstractCharacter) && !t.IsPlayer && !t.Flag_Disconnected), mismatches);
			Compare("playersRect@" + at, map.GetPlayersInRectangle(rect), Brute(m, rect, t => (t is AbstractCharacter) && t.IsPlayer && !t.Flag_Disconnected), mismatches);
			Compare("disconnectsRect@" + at, map.GetDisconnectsInRectangle(rect), Brute(m, rect, t => t.Flag_Disconnected), mismatches);
		}

		/// <summary>Statics have no list to look over by brute force: the rectangle's query must equal its tiles' queries put together.</summary>
		private static void CompareStatics(Map map, int x, int y, int range, List<string> mismatches) {
			var byTile = new List<object>();
			for (int tx = x - range; tx <= x + range; tx++) {
				for (int ty = y - range; ty <= y + range; ty++) {
					foreach (AbstractInternalItem s in map.GetStaticsAndMultiComponentsOnCoords(tx, ty)) {
						byTile.Add(s);
					}
				}
			}
			Compare("statics", map.GetStaticsAndMultiComponentsInRange(x, y, range), byTile, mismatches);
			Compare("staticsRect", map.GetStaticsAndMultiComponentsInRectangle(new ImmutableRectangle(x, y, range)), byTile, mismatches);
		}

		/// <summary>Reads the ordered lists of the loaded sectors intersecting a rectangle, optionally filtering entries by position.</summary>
		private static List<object> SectorWalk(Map map, ImmutableRectangle rect, bool filterByPosition, params string[] lists) {
			const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
			Array sectors = (Array) typeof(Map).GetField("sectors", any).GetValue(map);
			var found = new List<object>();
			int factor = (int) typeof(Map).GetField("sectorFactor", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
			int sxEnd = Math.Min(rect.MaxX >> factor, sectors.GetLength(0) - 1), syEnd = Math.Min(rect.MaxY >> factor, sectors.GetLength(1) - 1);
			// Walk sectors X-major and then the named lists in the order requested by the caller.
			for (int sx = Math.Max(0, rect.MinX) >> factor; sx <= sxEnd; sx++) {
				for (int sy = Math.Max(0, rect.MinY) >> factor; sy <= syEnd; sy++) {
					object sector = sectors.GetValue(sx, sy);
					if (sector == null) {
						continue;
					}
					foreach (string list in lists) {
						var entries = (System.Collections.IEnumerable) sector.GetType().GetProperty(list, any).GetValue(sector);
						// A repeated reference is invalid within one list (and could otherwise make a cycle hang).
						var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
						foreach (object entry in entries) {
							if (!seen.Add(entry)) {
								throw new InvalidOperationException($"Repeated entry in sector {sx},{sy} list {list}.");
							}
							if (!filterByPosition || rect.Contains((IPoint2D) entry)) {
								found.Add(entry);
							}
						}
					}
				}
			}
			return found;
		}

		/// <summary>Checks that a query returns the same references in order as an independent walk.</summary>
		private static void CompareInOrder<T>(string what, IEnumerable<T> query, List<object> expected, List<string> mismatches, bool requireResults = false) {
			var got = new List<object>();
			// Materialize the query before comparing so extra entries cannot be mistaken for a prefix match.
			foreach (T t in query) {
				got.Add(t);
			}
			bool same = got.Count == expected.Count;
			for (int i = 0; same && (i < got.Count); i++) {
				same = ReferenceEquals(got[i], expected[i]);
			}
			if (!same || (requireResults && got.Count == 0)) {
				mismatches.Add(what + " got " + got.Count + " expected " + expected.Count + (same ? " (none at all)" : " or another order"));
			}
		}

		/// <summary>Everything on the plane inside the rectangle, lying on the ground (characters always do), that the filter takes.</summary>
		private static List<object> Brute(byte m, ImmutableRectangle rect, Func<Thing, bool> filter) {
			var found = new List<object>();
			foreach (Thing t in Thing.AllThings) {
				if ((t.M == m) && t.IsOnGround && rect.Contains(t) && filter(t)) {
					found.Add(t);
				}
			}
			return found;
		}

		/// <summary>The same things, each found once.</summary>
		private static void Compare<T>(string what, IEnumerable<T> query, List<object> expected, List<string> mismatches) {
			var counts = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
			int total = 0;
			foreach (T t in query) {
				counts.TryGetValue(t, out int n);
				counts[t] = n + 1;
				total++;
			}
			bool ok = total == expected.Count;
			foreach (object e in expected) {
				ok &= counts.TryGetValue(e, out int n) && (n == 1);
			}
			if (!ok) {
				mismatches.Add(what + " found " + total + " expected " + expected.Count);
			}
		}
	}
}
