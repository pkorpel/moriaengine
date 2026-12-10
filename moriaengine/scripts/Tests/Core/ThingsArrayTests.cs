using System;
using System.Collections.Generic;
using System.Reflection;

namespace SteamEngine.CompiledScripts {

	/// <summary>Exercises the live UID registry using only owned items.</summary>
	public static class ThingsArrayTests {
		/// <summary>Fills today's free UID slots, verifies the full and grown arrays, and removes all probe items.</summary>
		[SteamFunction]
		public static void TestThingsFillingTheArray(Character self) {
			// Read capacity without changing the live registry or exposing test-only runtime APIs.
			var registry = Thing.AllThings;
			FieldInfo backing = registry.GetType().GetField("array", BindingFlags.Instance | BindingFlags.NonPublic);
			Thing[] initialSlots = (Thing[]) backing.GetValue(registry);
			int initialFree = Array.FindAll(initialSlots, thing => thing == null).Length;
			int occupied = initialSlots.Length - initialFree;
			ItemDef def = (ItemDef) ThingDef.GetByDefname("i_gold");
			var probes = new ThingProbeScope(initialFree + 2);
			bool full, grown;
			try {
				// #1726 covers this UID-array growth regression. Keep probes unopened and beyond the admin's view to avoid packets.
				Container container = probes.Create<Container>(ThingDef.GetByDefname("i_chest_wooden_brass"),
					self.X + Globals.MaxUpdateRange + 10, self.Y, self.Z, self.M);
				Thing[] slots = (Thing[]) backing.GetValue(registry);
				int free = Array.FindAll(slots, thing => thing == null).Length;

				// Fill the original array without enumerating it per allocation.
				for (int i = 0; i < free; i++) {
					probes.Create<Item>(def, container);
				}
				full = ReferenceEquals(slots, backing.GetValue(registry)) && slots[^1] != null &&
					ReferenceEquals(Thing.UidGetThing(slots[^1].Uid), slots[^1]) && EnumeratesOnce(registry, slots.Length);

				// The next allocation must land in the grown array and be visible by both APIs.
				Item extra = probes.Create<Item>(def, container);
				Thing[] larger = (Thing[]) backing.GetValue(registry);
				grown = larger.Length > slots.Length && extra.Uid > slots.Length &&
					ReferenceEquals(Thing.UidGetThing(extra.Uid), extra) && EnumeratesOnce(registry, slots.Length + 1);
			} finally {
				// Verify the live registry returns to its original count after releasing the probes.
				probes.Finish("THINGS_ARRAY_CLEANED", () => EnumeratesOnce(registry, occupied));
			}
			Console.WriteLine("THINGS_ARRAY: added=" + probes.Things.Count + " full=" + full + " grown=" + grown);
		}

		/// <summary>Checks that enumeration returns the expected number of distinct live UIDs.</summary>
		private static bool EnumeratesOnce(IEnumerable<Thing> registry, int expectedCount) {
			var uids = new HashSet<int>();
			// Reject duplicate or deleted entries even when the total happens to be right.
			foreach (Thing thing in registry) {
				if (thing.IsDeleted || !uids.Add(thing.Uid)) {
					return false;
				}
			}
			return uids.Count == expectedCount;
		}
	}
}
