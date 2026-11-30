using Xunit;

namespace SteamEngine.Tests.Protocol {
	/// <summary>Chain probes for a cast: which triggers fire, and in what order. Server side: scripts/Tests/TriggerChainSpellTests.cs.</summary>
	[Collection(TriggerChainSpellCollection.Name)]
	public class TriggerChainSpellTests : LivingWorldTestBase {
		public TriggerChainSpellTests(GameServerPairFixture servers)
			: base(servers, "triggerchainspell", "CHAINS") {
		}

		[Fact]
		public void ACastIsADenyThenItsStartThenNotifications() {
			using (TestGameClient game = this.Login("Kouzelnik")) {
				this.Run(game, ".TestChainCast", "CHAINS_CAST_DONE");
				this.AssertChecks("startOrder", "successOrder", "refusedStopsBeforeTheCast");
			}
		}

		/// <summary>A starving caster's attempt hurts and fails (pkorpel's decision).</summary>
		[Fact]
		public void AStarvingCastHurtsAndFails() {
			using (TestGameClient game = this.Login("Hladovy")) {
				this.Run(game, ".TestChainStarvingCast", "CHAINS_STARVING_DONE");
				this.AssertChecks("starvingHurts", "starvingFails");
			}
		}
	}

	[CollectionDefinition(Name)]
	public class TriggerChainSpellCollection : ICollectionFixture<GameServerPairFixture> {
		public const string Name = "TriggerChainSpell";
	}
}
