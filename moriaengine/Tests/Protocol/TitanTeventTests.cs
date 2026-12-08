using System.Threading;
using SteamEngine.Tests.Protocol.Core;
using Xunit;

namespace SteamEngine.Tests.Protocol {
	/// <summary>Checks the abilities attached to a titan's unresolved tevents.</summary>
	[Collection(InfoDialogCollection.Name)]
	public class TitanTeventTests {
		private readonly GameServerPairFixture fixture;

		public TitanTeventTests(GameServerPairFixture servers) {
			this.fixture = servers;
		}

		/// <summary>Checks converted tevent abilities and deletion of the helper's owned titan.</summary>
		[Fact]
		public void TitanGetsStubAbilitiesForUnresolvedTevents() {
			using var client = CommandPermissionTests.Connect("protocoltest", "InfoTeventTester");
			client.SendSpeech(".TestSetGmOn");
			Thread.Sleep(500);

			string result = CommandPermissionTests.Ask(this.fixture, client, ".TestCheckTitanTeventAbilities", "TEVENT_ABILITIES:");
			Assert.Contains("hasMonster=True", result);
			Assert.Contains("hasCharacter=True", result);
			Assert.Contains("hasKnockback=True", result);
			Assert.Contains("deleted=True", result);
		}
	}
}
