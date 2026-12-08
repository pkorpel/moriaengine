using System;
using Xunit;
using SteamEngine.Tests.Protocol;

namespace SteamEngine.Tests.Protocol.Core {
	public sealed class AccountDeletionTests {
		/// <summary>Connected deletion is refused; disconnected account and character deletion succeeds.</summary>
		[Fact]
		public void ConnectedDeletionRequiresDisconnect() {
			using var fixture = new GameServerPairFixture();
			using var client = CommandPermissionTests.Connect("deletiontest", "Deletion Tester");
			CommandPermissionTests.Ask(fixture, client, ".TestEnableAutoAccountCreation", "AUTO_ACCOUNT_TEST: ENABLED");
			using (var player = CommandPermissionTests.Connect("deletionplayer", "Deletion Player")) {
				CommandPermissionTests.Ask(fixture, player, ".TestPlayerDeletionAuthorization", "PLAYER_DELETION_UNAUTHORIZED");
			}
			int mark = fixture.GameOutputSnapshot().Length;
			client.SendSpeech(".TestConnectedDeletionGuards");

			Assert.True(fixture.WaitForGameOutputSince("DISCONNECTED_ACCOUNT_AND_PLAYER_DELETED=True", mark, TimeSpan.FromSeconds(10)));
			Assert.Contains("CONNECTED_DELETION_REJECTED", fixture.GameOutputSnapshot().Substring(mark));
		}
	}
}
