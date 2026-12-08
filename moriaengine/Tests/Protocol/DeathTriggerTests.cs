using Xunit;

namespace SteamEngine.Tests.Protocol {
	/// <summary>Death denial, killer attribution and gameplay effect lifetime at death.</summary>
	[Collection(DeathTriggerCollection.Name)]
	public class DeathTriggerTests : LivingWorldTestBase {
		public DeathTriggerTests(GameServerPairFixture servers)
			: base(servers, "deathtriggers", "CANCELLABLE") {
		}

		/// <summary>Checks death denial and killer attribution through damage, direct and nested death paths.</summary>
		[Fact]
		public void DenyDeathKeepsACharacterAlive() {
			using (TestGameClient game = this.Login("Umirajici")) {
				this.Run(game, ".TestDenyDeath", "CANCELLABLE_DENYDEATH:");
				string line = this.LastLine("CANCELLABLE_DENYDEATH:");
				Assert.True(line.Contains("kept=True asked=True killer=True noDeath=True beforeAnyStep=True diesWithout=True"), line + "\n" + this.fixture.GameOutputSnapshot());
				Assert.True(line.Contains("damageNamesItsAttacker=True noKillerNamesNobody=True aNestedDeathKeepsItsOwnKiller=True"), "#1464: " + line);
			}
		}

		/// <summary>Checks that death retains talent plugins but removes timed spell effects.</summary>
		[Fact]
		public void TalentsSurviveDeathButTimedEffectsEnd() {
			using (TestGameClient game = this.Login("Odchazejici")) {
				this.Run(game, ".TestPluginEffectsAtDeath", "CANCELLABLE_EFFECT_DEATH_DONE");
				this.AssertChecks("talentOutlivesDeath", "effectEndsAtDeath");
			}
		}
	}

	[CollectionDefinition(Name)]
	public class DeathTriggerCollection : ICollectionFixture<GameServerPairFixture> {
		public const string Name = "DeathTrigger";
	}
}
