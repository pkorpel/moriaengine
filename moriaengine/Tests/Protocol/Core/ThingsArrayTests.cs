using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>UID lookup and enumeration work at the last slot and after the registry grows.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class ThingsArrayTests : ProtocolTest {
		public ThingsArrayTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Checks UID lookup and one complete enumeration at capacity and after growth, then verifies cleanup.</summary>
		[Fact]
		public void EnumeratingThingsWorksAsTheArrayFills() {
			// Register cleanup before issuing the command, so missing output also fails the shared scope.
			int start = this.Servers.GameOutputSnapshot().Length;
			this.Scope.RegisterCleanup(() =>
				Assert.Contains("THINGS_ARRAY_CLEANED: True", this.Servers.GameOutputSnapshot()[start..]));
			Assert.EndsWith("full=True grown=True", this.Scope.Ask(this.Scope.Admin,
				".TestThingsFillingTheArray", "THINGS_ARRAY:"));
		}
	}
}
