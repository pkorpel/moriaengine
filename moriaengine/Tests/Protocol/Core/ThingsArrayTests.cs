using Xunit;

using SteamEngine.Tests.Protocol;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>#960 - a Thing can sit in the last slot of the array of all Things. Enumerating them, as saves do, works
	/// however full the array is. Server-side command: scripts/Tests/ThingsArrayTests.cs.</summary>
	[Collection(ThingsArrayCollection.Name)]
	public class ThingsArrayTests {
		private readonly GameServerPairFixture fixture;

		public ThingsArrayTests(GameServerPairFixture servers) {
			this.fixture = servers;
		}

		/// <summary>Things made one by one past the point where the array grows, enumerating all Things after each, must never
		/// throw.</summary>
		[Fact]
		public void EnumeratingThingsWorksAsTheArrayFills() {
			using var client = CommandPermissionTests.Connect("thingsarray", "Array Tester");
			Assert.Contains("good made=2100", CommandPermissionTests.Ask(this.fixture, client, ".TestThingsFillingTheArray", "THINGS_ARRAY:"));
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public class ThingsArrayCollection : ICollectionFixture<GameServerPairFixture> {
		public const string Name = "ThingsArray";
	}
}
