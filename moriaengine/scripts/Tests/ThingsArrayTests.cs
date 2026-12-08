using System;
using System.Collections.Generic;

namespace SteamEngine.CompiledScripts {

	/// <summary>#960 - server-side helper for Tests/Protocol/Core/WIP/ThingsArrayTests.cs.</summary>
	public static class ThingsArrayTests {
		/// <summary>Makes 2100 items one by one, past where the array of all Things grows, enumerating every Thing after each,
		/// then deletes them.</summary>
		[SteamFunction]
		public static void TestThingsFillingTheArray(Character self) {
			ItemDef def = (ItemDef) ThingDef.GetByDefname("i_gold");
			List<Item> made = new List<Item>();
			try {
				for (int i = 0; i < 2100; i++) {
					made.Add((Item) def.Create(self.X, self.Y, self.Z, self.M));
					int seen = 0;
					foreach (Thing thing in Thing.AllThings) {
						seen++;
					}
				}
				Console.WriteLine("THINGS_ARRAY: good made=" + made.Count);
			} catch (IndexOutOfRangeException) {
				Console.WriteLine("THINGS_ARRAY: threw at " + made.Count);
			}
			foreach (Item item in made) {
				item.Delete();
			}
		}
	}
}
