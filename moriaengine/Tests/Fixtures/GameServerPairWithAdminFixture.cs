using System;
using SteamEngine.Tests.Protocol;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>Owns a server pair with an administrator and automatic account creation enabled.</summary>
	public sealed class GameServerPairWithAdminFixture : IDisposable {
		public const string AdminAccount = "testadmin";
		public const string AdminCharacter = "Test Admin";

		public GameServerPairFixture Servers { get; }

		/// <summary>Starts the pair, creates its first administrator, and enables account creation.</summary>
		public GameServerPairWithAdminFixture() {
			this.Servers = new GameServerPairFixture();
			try {
				int port;
				int mark;
				using (var admin = CommandPermissionTests.Connect(AdminAccount, AdminCharacter)) {
					port = admin.LocalPort;
					CommandPermissionTests.Ask(this.Servers, admin, ".TestEnableAutoAccountCreation", "AUTO_ACCOUNT_TEST: ENABLED");
					mark = this.Servers.GameOutputSnapshot().Length;
				}

				// Do not return an admin account that is still attached to its setup client.
				if (!this.Servers.WaitForGameOutputSince("IP=127.0.0.1:" + port + ") closed:", mark, TimeSpan.FromSeconds(10))) {
					throw new TimeoutException("The administrator's setup connection did not disconnect.");
				}
			} catch {
				this.Servers.Dispose();
				throw;
			}
		}

		/// <summary>Reconnects the fixture-owned administrator character, disposing a failed login.</summary>
		internal TestGameClient ConnectAdmin() {
			var (admin, characters) = TestGameClient.Connect(AdminAccount, AdminAccount);
			try {
				int slot = Array.IndexOf(characters, AdminCharacter);
				if (slot < 0) {
					throw new InvalidOperationException("The fixture's administrator character is missing.");
				}
				admin.SendSelectCharacter(slot);
				admin.ReadPacketPayload(0x55, TimeSpan.FromSeconds(30));
				return admin;
			} catch {
				admin.Dispose();
				throw;
			}
		}

		/// <summary>Stops the owned server pair.</summary>
		public void Dispose() {
			this.Servers.Dispose();
		}
	}
}
