using Xunit;

namespace SteamEngine.Tests.Protocol {
	/// <summary>Chain probes for the double click and the step: which triggers fire, and in what order. Server side: scripts/Tests/TriggerChainTests.cs.</summary>
	[Collection(TriggerChainCollection.Name)]
	public class TriggerChainTests : LivingWorldTestBase {
		public TriggerChainTests(GameServerPairFixture servers)
			: base(servers, "triggerchain", "CHAIN") {
		}

		[Fact]
		public void TheDoubleClickChainAsksTheClickerThenTheTarget() {
			using (TestGameClient game = this.Login("Klikac")) {
				this.Run(game, ".TestChainDClick", "CHAIN_DCLICK_DONE");
				this.AssertChecks("dclickItem", "dclickChar");
			}
		}

		/// <summary>Telekinesis's double click: only the reach test is skipped.</summary>
		[Fact]
		public void SkippingTheReachTestKeepsTheOtherDenies() {
			using (TestGameClient game = this.Login("Telekinetik")) {
				this.Run(game, ".TestChainDClickFromAfar", "CHAIN_AFAR_DONE");
				this.AssertChecks("afarRefusedByReach", "skipReachRunsTheChain", "skipReachKeepsTargetDenies");
			}
		}

		/// <summary>A door is asked like any other item, by a click and by the OpenDoor macro.</summary>
		[Fact]
		public void ADoorIsADoubleClickByClickAndByMacro() {
			using (TestGameClient game = this.Login("Dverar")) {
				this.Run(game, ".TestChainDoor", "CHAIN_DOOR_DONE");
				this.AssertChecks("doorPlain", "doorLockedDenied", "doorMacroIsADClick", "doorKeyOpens");
			}
		}

		[Fact]
		public void TheStepIsADenyChainThenNotifications() {
			using (TestGameClient game = this.Login("Krokar")) {
				this.Run(game, ".TestChainStep", "CHAIN_STEP_DONE");
				this.AssertChecks("stepOrder", "teleportNotAStep", "denyStepStopsAll", "regionDenyStops", "forceAllowSkipsRest");
			}
		}
	}

	[CollectionDefinition(Name)]
	public class TriggerChainCollection : ICollectionFixture<GameServerPairFixture> {
		public const string Name = "TriggerChain";
	}
}
