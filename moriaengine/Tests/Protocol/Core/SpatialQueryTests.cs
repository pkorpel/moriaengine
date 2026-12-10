using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>The live map indexes characters, items and multi components across sector boundaries.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class SpatialQueryTests : ProtocolTest {
		public SpatialQueryTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Checks exact membership at each stage of the owned scene.</summary>
		[Fact]
		public void RangeQueriesFindEachThingOnceThroughItsLife() {
			// Give the server-side scene a disposable player without giving that player staff commands.
			var actor = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Sector Lister");
			uint uid = this.Scope.Uid(actor);
			string report = this.RunProbe(".TestSectorLists " + uid, "SECTOR_LISTS");
			Assert.Equal("SECTOR_LISTS: made=True movedAway=True movedHere=True disconnected=True reconnected=True fit=True pickedUp=True " +
				"dropped=True player=True end", report);
		}

		/// <summary>Checks equivalence, allocation and deletion against the live shared map.</summary>
		[Fact]
		public void RangeQueriesMatchABruteForceLookAndAllocateNothing() {
			// Include a live ordinary connection in the query without using the administrator as the subject.
			var actor = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Range Querier");
			uint uid = this.Scope.Uid(actor);
			Assert.Equal("RANGE_QUERIES: match=True noAlloc=True deleteWhileWalking=True end",
				this.RunProbe(".TestRangeQueries " + uid, "RANGE_QUERIES"));
		}

		/// <summary>Checks a house's live components for sector membership, range order, and warmed allocations.</summary>
		[Fact]
		public void MultiComponentsAreIndexedOnBothSidesOfASectorEdge() {
			Assert.Equal("MULTI_COMPONENTS: west=True east=True ordered=True noAlloc=True",
				this.RunProbe(".TestSpatialMultiComponents", "MULTI_COMPONENTS"));
		}

		/// <summary>Runs a probe whose finally block must verify cleanup even if it cannot report its result.</summary>
		private string RunProbe(string command, string marker) {
			int start = this.Servers.GameOutputSnapshot().Length;
			this.Scope.RegisterCleanup(() =>
				Assert.Contains(marker + "_CLEANED: True", this.Servers.GameOutputSnapshot()[start..]));
			return this.Scope.Ask(this.Scope.Admin, command, marker + ":");
		}
	}
}
