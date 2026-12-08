using System;
using System.Globalization;
using Xunit;
using static SteamEngine.Tests.Fixtures.WorldPackets;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Ordinary-player gold pile merging.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class ItemStackingTests : ProtocolTest {
		public ItemStackingTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Dropping onto the pile or its container merges it and updates the open-pack viewer.</summary>
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void DroppingGoldOntoPileOrContainerMergesIt(bool dropOnContainer) {
			TestGameClient actor = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Gold Stacker");

			string setup = this.Scope.Ask(this.Scope.Admin,
				".TestSetupTwoGoldPiles " + this.Scope.Uid(actor).ToString(CultureInfo.InvariantCulture), "GOLD_STACK_SETUP:");
			uint pileA = Number(setup, "pileA");
			uint pileB = Number(setup, "pileB");
			uint backpack = Number(setup, "backpack");
			Assert.NotEqual(pileA, pileB);
			Assert.Contains("pileAAmount=50", setup);
			Assert.Contains("pileBAmount=30", setup);

			// Both clients open the pack; the administrator observes its subsequent updates.
			TestGameClient observer = this.Scope.Admin;
			observer.SendDoubleClick(backpack);
			observer.ExpectPackets((0x24, "observer opened backpack", payload => Uid(payload, 0) == backpack));
			observer.FenceWorldTraffic();
			actor.SendDoubleClick(backpack);
			actor.ExpectPackets((0x24, "opened backpack", payload => Uid(payload, 0) == backpack));

			// Picking up the source removes it from the viewer's open pack.
			actor.SendPickUpItem(pileA, 50);
			observer.ExpectPackets((0x1D, "source removed from backpack", payload => Uid(payload, 0) == pileA));

			// Dropping onto the pile or container sends the merged amount to the viewer.
			ushort coordinate = dropOnContainer ? ushort.MaxValue : (ushort) 0;
			actor.SendDropItem(pileA, coordinate, coordinate, 0, (int) (dropOnContainer ? backpack : pileB));
			observer.ExpectPackets((0x25, "merged pile in backpack",
				payload => Uid(payload, 0) == pileB && U16(payload, 7) == 80 && Uid(payload, 13) == backpack));

			// Inspect the final world state after the viewer receives the merged pile.
			string source = this.Scope.Ask(this.Scope.Admin, ".TestReportGoldPile " + pileA, "GOLD_STACK_RESULT: uid=" + pileA);
			Assert.Contains("exists=False", source);
			string target = this.Scope.Ask(this.Scope.Admin, ".TestReportGoldPile " + pileB, "GOLD_STACK_RESULT: uid=" + pileB);
			Assert.Contains("exists=True amount=80", target);
		}

		/// <summary>Reads a named UID from a report, for example `pileA=42` with `name` equal to `pileA` returns 42.</summary>
		private static uint Number(string line, string name) {
			string value = line.Substring(line.IndexOf(name + "=", StringComparison.Ordinal) + name.Length + 1);
			return uint.Parse(value.Split(' ')[0], CultureInfo.InvariantCulture);
		}
	}
}
