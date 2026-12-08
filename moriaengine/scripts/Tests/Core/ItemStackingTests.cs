/*
	This program is free software; you can redistribute it and/or modify
	it under the terms of the GNU General Public License as published by
	the Free Software Foundation; either version 2 of the License, or
	(at your option) any later version.

	This program is distributed in the hope that it will be useful,
	but WITHOUT ANY WARRANTY; without even the implied warranty of
	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
	GNU General Public License for more details.

	You should have received a copy of the GNU General Public License
	along with this program; if not, write to the Free Software
	Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA  02111-1307  USA
	Or visit http://www.gnu.org/copyleft/gpl.html
*/

using System;
using System.Globalization;

namespace SteamEngine.CompiledScripts {

	/// <summary>Sets up and inspects pile merging for the Core item-stacking protocol test.</summary>
	public static class ItemStackingTests {
		/// <summary>Uses actor UID `17` in `args` to create two backpack piles and returns e.g. `GOLD_STACK_SETUP: pileA=31 pileAAmount=50 pileB=32 pileBAmount=30 backpack=18`.</summary>
		[SteamFunction]
		public static void TestSetupTwoGoldPiles(Character self, ScriptArgs args) {
			Character actor = (Character) Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			actor.Go(self.X, self.Y, self.Z, self.M);
			ItemDef goldDef = (ItemDef) ThingDef.GetByDefname("i_gold");
			Container backpack = actor.Backpack;
			AbstractItem pileA = (AbstractItem) goldDef.Create(backpack);
			pileA.Amount = 50;
			AbstractItem pileB = (AbstractItem) goldDef.Create(backpack);
			pileB.Amount = 30;
			Console.WriteLine("GOLD_STACK_SETUP: pileA=" + pileA.Uid + " pileAAmount=" + pileA.Amount +
				" pileB=" + pileB.Uid + " pileBAmount=" + pileB.Amount +
				" backpack=" + backpack.Uid);
		}

		/// <summary>Reports a pile UID's state, e.g. argument `42` gives `GOLD_STACK_RESULT: uid=42 exists=True amount=50` or `GOLD_STACK_RESULT: uid=42 exists=False`.</summary>
		[SteamFunction]
		public static void TestReportGoldPile(Character self, ScriptArgs sa) {
			uint uid = Convert.ToUInt32(sa.Argv[0], CultureInfo.InvariantCulture);
			AbstractItem item = Thing.UidGetItem(uid);
			if (item == null) {
				Console.WriteLine("GOLD_STACK_RESULT: uid=" + uid + " exists=False");
				return;
			}
			Console.WriteLine("GOLD_STACK_RESULT: uid=" + uid + " exists=True amount=" + item.Amount);
		}

	}
}
