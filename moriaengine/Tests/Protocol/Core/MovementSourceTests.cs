using System.Threading;
using SteamEngine.Tests.Protocol;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Checks the command source used by queued client movement.</summary>
	[Collection(FloorAttackCollection.Name)]
	public class MovementSourceTests {
		private readonly GameServerPairFixture fixture;

		public MovementSourceTests(GameServerPairFixture servers) {
			this.fixture = servers;
		}

		private string Do(TestGameClient client, string what) {
			return CommandPermissionTests.Ask(this.fixture, client, ".TestMovementSource \"" + what + "\"", "MOVEMENT_SOURCE_TEST: " + what + " ");
		}

		/// <summary>A queued step runs with the stepping client as its source.</summary>
		[Fact]
		public void AQueuedStepIsItsOwnClients() {
			using var stepper = CommandPermissionTests.Connect("floortests", "Src Stepper");
			CommandPermissionTests.Ask(this.fixture, stepper, ".TestEnableAutoAccountCreation", "AUTO_ACCOUNT_TEST: ENABLED");
			using var pusher = CommandPermissionTests.Connect("srcpusher", "Src Pusher");
			string setup = this.Do(stepper, "stepsetup");
			Assert.Contains("ready", setup);
			string pushed = this.Do(pusher, "steppush");
			Assert.True(pushed.Contains("queued=True"), "the second step wasn't queued: " + pushed);
			Thread.Sleep(2000); //the queued step waits out the walk delay on the movement thread
			string result = this.Do(stepper, "stepresult");
			Assert.True(result.Contains("stepped=True srcWasStepper=True"), pushed + " / " + result);
		}
	}
}
