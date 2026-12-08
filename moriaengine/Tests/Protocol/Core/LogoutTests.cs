using System;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Checks logout delay, account switching and connected-account and character deletion guards.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class LogoutTests : ProtocolTest {
		public LogoutTests(GameServerPairWithAdminFixture fixture)
			: base(fixture) {
		}

		/// <summary>A disconnected ordinary player stays visible during its delay; an elevated player leaves immediately.</summary>
		[Fact]
		public void GmDisconnectsImmediatelyButOrdinaryPlayerLingers() {
			this.Scope.SetLogoutDelay(15);
			var player = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Linger Player");
			var gm = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Linger GM");
			this.Scope.Ask(gm, ".TestPromoteToGM", "PROMOTE_TO_GM:");
			uint playerUid = this.Scope.Uid(player);
			uint gmUid = this.Scope.Uid(gm);

			// Observe exact socket detachments before comparing the two logout policies.
			this.Scope.Disconnect(player);
			this.Scope.Disconnect(gm);
			// The GM must leave well before an ordinary delay could expire; the player must still stand then.
			Assert.Contains("isLingering=False", this.Scope.WaitForLingerState(gmUid, "flagDisconnected=True", TimeSpan.FromSeconds(5)));
			Assert.Contains("flagDisconnected=False", this.Scope.WaitForLingerState(playerUid, "isLingering=True", TimeSpan.FromSeconds(1)));
		}

		/// <summary>The first character's delay still expires while its account plays a second character, without leaking messages.</summary>
		[Fact]
		public void ALoggedOutCharacterLeavesWhileItsAccountPlaysAnother() {
			this.Scope.SetLogoutDelay(8);
			string account = this.Scope.NewAccount();
			var first = this.Scope.CreateCharacter(account, "Linger First");
			uint firstUid = this.Scope.Uid(first);
			this.Scope.Disconnect(first);
			var second = this.Scope.CreateCharacter(account, "Linger Second");
			uint secondUid = this.Scope.Uid(second);

			// Account-level online status must not attach the abandoned character to the new client.
			this.Scope.WaitForLingerState(firstUid, "isLingering=False flagDisconnected=False");
			Assert.Contains("gameStateNull=True",
				this.Scope.Ask(this.Scope.Admin, ".TestTellCharacter " + firstUid, "TELL_TEST: uid=" + firstUid));
			this.Scope.AssertNoMessageBeforeFence(second, "Zprava pro odesleho");

			// The old timer must finish without severing the second character's live connection.
			this.Scope.WaitForLingerState(firstUid, "flagDisconnected=True");
			Assert.Equal(secondUid, this.Scope.Uid(second));
		}

		/// <summary>A standing character cannot be deleted from selection until its logout delay has finished.</summary>
		[Fact]
		public void AStandingCharacterCannotBeDeleted() {
			this.Scope.SetLogoutDelay(15);
			string account = this.Scope.NewAccount();
			var standing = this.Scope.CreateCharacter(account, "Linger Standing");
			uint standingUid = this.Scope.Uid(standing);
			this.Scope.Disconnect(standing);
			var (chooser, characters) = this.Scope.Connect(account);
			int slot = Array.IndexOf(characters, "Linger Standing");
			Assert.True(slot >= 0);

			// Character selection must refuse deletion while the old character is still in the world.
			chooser.SendDeleteCharacter(slot);
			byte[] refusal = chooser.ReadPacketPayload(0x85, TimeSpan.FromSeconds(10));
			Assert.Equal(2, refusal[0]); // Deny_CharacterIsBeingPlayedRightNow.
			this.Scope.WaitForLingerState(standingUid, "flagDisconnected=False");

			// After natural logout, the same request succeeds and returns the updated character list.
			this.Scope.WaitForLingerState(standingUid, "flagDisconnected=True");
			chooser.SendDeleteCharacter(slot);
			chooser.ReadPacketPayload(0x86, TimeSpan.FromSeconds(10));
		}

		/// <summary>Connected deletion is refused; disconnected account and character deletion succeeds.</summary>
		[Fact]
		public void ConnectedDeletionRequiresDisconnect() {
			// The permanent fixture administrator must never be the deletion subject.
			var subject = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Deletion Tester");
			this.Scope.Ask(subject, ".TestPromoteToGM", "PROMOTE_TO_GM:");
			var player = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Deletion Player");
			this.Scope.Ask(player, ".TestPlayerDeletionAuthorization", "PLAYER_DELETION_UNAUTHORIZED");

			// The helper verifies both guards, then logs out and deletes only its own elevated account.
			int mark = this.Servers.GameOutputSnapshot().Length;
			this.Scope.Ask(subject, ".TestConnectedDeletionGuards", "DISCONNECTED_ACCOUNT_AND_PLAYER_DELETED=True");
			Assert.Contains("CONNECTED_DELETION_REJECTED", this.Servers.GameOutputSnapshot().Substring(mark));
		}
	}
}
