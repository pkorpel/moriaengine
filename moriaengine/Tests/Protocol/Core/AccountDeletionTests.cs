using System;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	[Collection(GameServerPairCollection.Name)]
	public sealed class AccountDeletionTests {
		private readonly GameServerPairWithAdminFixture fixture;

		public AccountDeletionTests(GameServerPairWithAdminFixture fixture) {
			this.fixture = fixture;
		}

		/// <summary>Connected deletion is refused; disconnected account and character deletion succeeds.</summary>
		[Fact]
		public void ConnectedDeletionRequiresDisconnect() {
			this.fixture.Run(scope => {
				// The permanent fixture administrator must never be the deletion subject.
				var subject = scope.CreateCharacter(scope.NewAccount(), "Deletion Tester");
				scope.Ask(subject, ".TestPromoteToGM", "PROMOTE_TO_GM:");
				var player = scope.CreateCharacter(scope.NewAccount(), "Deletion Player");
				scope.Ask(player, ".TestPlayerDeletionAuthorization", "PLAYER_DELETION_UNAUTHORIZED");

				// The helper verifies both guards, then logs out and deletes only its own elevated account.
				int mark = this.fixture.Servers.GameOutputSnapshot().Length;
				scope.Ask(subject, ".TestConnectedDeletionGuards", "DISCONNECTED_ACCOUNT_AND_PLAYER_DELETED=True");
				Assert.Contains("CONNECTED_DELETION_REJECTED", this.fixture.Servers.GameOutputSnapshot().Substring(mark));
			});
		}
	}
}
