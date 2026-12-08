using System;
using SteamEngine.Common;

namespace SteamEngine.CompiledScripts {
	public static class AccountDeletionTests {
		/// <summary>Checks deletion guards and deletes the account after logout.</summary>
		[SteamFunction]
		public static void TestConnectedDeletionGuards(Character self) {
			var account = self.Account;
			var state = self.GameState;
			AssertDisconnectRequired(() => self.DeletePlayer(), "Cannot delete a connected player. Disconnect the player first.");
			AssertDisconnectRequired(() => account.Delete(), "Cannot delete a connected account. Disconnect the account first.");
			if (self.IsDeleted || account.IsDeleted || self.GameState != state) {
				throw new InvalidOperationException("Connected deletion changed the player or account");
			}
			Console.WriteLine("CONNECTED_DELETION_REJECTED");
			self.LogoutFully();
			account.Delete();
			Console.WriteLine("DISCONNECTED_ACCOUNT_AND_PLAYER_DELETED=" + (account.IsDeleted && self.IsDeleted));
		}

		/// <summary>Checks that a regular player cannot invoke deletion through another command.</summary>
		[SteamFunction]
		public static void TestPlayerDeletionAuthorization(Character self) {
			AssertUnauthorized(() => self.DeletePlayer());
			AssertUnauthorized(() => self.Account.Delete());
			Console.WriteLine("PLAYER_DELETION_UNAUTHORIZED");
		}

		/// <summary>Checks that deletion requires command authorization.</summary>
		private static void AssertUnauthorized(Action delete) {
			try {
				delete();
			} catch (SEException e) when (e.Message == "No permission to run that command") {
				return;
			}
			throw new InvalidOperationException("Deletion was not denied by authorization");
		}

		/// <summary>Checks that connected deletion reports the required disconnect.</summary>
		private static void AssertDisconnectRequired(Action delete, string expectedMessage) {
			try {
				delete();
			} catch (InvalidOperationException e) when (e.Message == expectedMessage) {
				return;
			}
			throw new InvalidOperationException("Connected deletion was not rejected");
		}
	}
}
