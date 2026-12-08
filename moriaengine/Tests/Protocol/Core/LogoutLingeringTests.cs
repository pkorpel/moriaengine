using System;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Checks ordinary logout delay, account switching and character-selection deletion guards.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class LogoutLingeringTests {
		private readonly GameServerPairWithAdminFixture fixture;

		public LogoutLingeringTests(GameServerPairWithAdminFixture fixture) {
			this.fixture = fixture;
		}

		/// <summary>A disconnected ordinary player stays visible during its delay; an elevated player leaves immediately.</summary>
		[Fact]
		public void GmDisconnectsImmediatelyButOrdinaryPlayerLingers() {
			this.fixture.Run(scope => {
				scope.SetLogoutDelay(15);
				var player = scope.CreateCharacter(scope.NewAccount(), "Linger Player");
				var gm = scope.CreateCharacter(scope.NewAccount(), "Linger GM");
				scope.Ask(gm, ".TestPromoteToGM", "PROMOTE_TO_GM:");
				uint playerUid = scope.Uid(player);
				uint gmUid = scope.Uid(gm);

				// Observe exact socket detachments before comparing the two logout policies.
				scope.Disconnect(player);
				scope.Disconnect(gm);
				// The GM must leave well before an ordinary delay could expire; the player must still stand then.
				Assert.Contains("isLingering=False", scope.WaitForLingerState(gmUid, "flagDisconnected=True", TimeSpan.FromSeconds(5)));
				Assert.Contains("flagDisconnected=False", scope.WaitForLingerState(playerUid, "isLingering=True", TimeSpan.FromSeconds(1)));
			});
		}

		/// <summary>The first character's delay still expires while its account plays a second character, without leaking messages.</summary>
		[Fact]
		public void ALoggedOutCharacterLeavesWhileItsAccountPlaysAnother() {
			this.fixture.Run(scope => {
				scope.SetLogoutDelay(8);
				string account = scope.NewAccount();
				var first = scope.CreateCharacter(account, "Linger First");
				uint firstUid = scope.Uid(first);
				scope.Disconnect(first);
				var second = scope.CreateCharacter(account, "Linger Second");
				uint secondUid = scope.Uid(second);

				// Account-level online status must not attach the abandoned character to the new client.
				scope.WaitForLingerState(firstUid, "isLingering=False flagDisconnected=False");
				Assert.Contains("gameStateNull=True",
					scope.Ask(scope.Admin, ".TestTellCharacter " + firstUid, "TELL_TEST: uid=" + firstUid));
				scope.AssertNoMessageBeforeFence(second, "Zprava pro odesleho");

				// The old timer must finish without severing the second character's live connection.
				scope.WaitForLingerState(firstUid, "flagDisconnected=True");
				Assert.Equal(secondUid, scope.Uid(second));
			});
		}

		/// <summary>A standing character cannot be deleted from selection until its logout delay has finished.</summary>
		[Fact]
		public void AStandingCharacterCannotBeDeleted() {
			this.fixture.Run(scope => {
				scope.SetLogoutDelay(15);
				string account = scope.NewAccount();
				var standing = scope.CreateCharacter(account, "Linger Standing");
				uint standingUid = scope.Uid(standing);
				scope.Disconnect(standing);
				var (chooser, characters) = scope.Connect(account);
				int slot = Array.IndexOf(characters, "Linger Standing");
				Assert.True(slot >= 0);

				// Character selection must refuse deletion while the old character is still in the world.
				chooser.SendDeleteCharacter(slot);
				byte[] refusal = chooser.ReadPacketPayload(0x85, TimeSpan.FromSeconds(10));
				Assert.Equal(2, refusal[0]); // Deny_CharacterIsBeingPlayedRightNow.
				scope.WaitForLingerState(standingUid, "flagDisconnected=False");

				// After natural logout, the same request succeeds and returns the updated character list.
				scope.WaitForLingerState(standingUid, "flagDisconnected=True");
				chooser.SendDeleteCharacter(slot);
				chooser.ReadPacketPayload(0x86, TimeSpan.FromSeconds(10));
			});
		}
	}
}
