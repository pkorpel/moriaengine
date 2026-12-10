using System;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>Owns a server pair with an administrator and automatic account creation enabled.</summary>
	public sealed class GameServerPairWithAdminFixture : IDisposable {
		public const string AdminAccount = "testadmin";
		public const string AdminCharacter = "Test Admin";

		private readonly GameServerPairFixture servers;
		private readonly SharedTestHealth health = new();

		public GameServerPairFixture Servers {
			get {
				this.health.Check();
				return this.servers;
			}
		}

		/// <summary>Starts the pair, creates its first administrator, and enables account creation.</summary>
		public GameServerPairWithAdminFixture() {
			this.servers = new GameServerPairFixture();
			try {
				int port;
				int mark;
				using (var admin = TestCommands.Connect(AdminAccount, AdminCharacter)) {
					port = admin.LocalPort;
					TestCommands.Ask(this.Servers, admin, ".TestEnableAutoAccountCreation", "AUTO_ACCOUNT_TEST: ENABLED");
					mark = this.Servers.GameOutputSnapshot().Length;
				}

				// Do not return an admin account that is still attached to its setup client.
				if (!this.Servers.WaitForGameOutputSince("IP=127.0.0.1:" + port + ") closed:", mark, TimeSpan.FromSeconds(10))) {
					throw new TimeoutException("The administrator's setup connection did not disconnect.");
				}
			} catch {
				this.servers.Dispose();
				throw;
			}
		}

		/// <summary>Wraps a pair booted on a saved world that already holds the administrator.</summary>
		private GameServerPairWithAdminFixture(GameServerPairFixture servers) {
			this.servers = servers;
		}

		/// <summary>Boots the world a previous pair of this test saved, administrator included, without the auxiliary
		/// server: the caller starts it, after GameCore, the other start order.</summary>
		internal static GameServerPairWithAdminFixture BootSavedWorldWithoutAuxiliary() =>
			new(GameServerPairFixture.BootSavedWorldWithoutAuxiliary());

		/// <summary>Reconnects the fixture-owned administrator character, disposing a failed login.</summary>
		internal TestGameClient ConnectAdmin() {
			this.health.Check();
			var (admin, characters) = TestGameClient.Connect(AdminAccount, AdminAccount);
			try {
				TestCommands.Select(admin, characters, AdminCharacter);
				admin.ReadPacketPayload(0x55, TimeSpan.FromSeconds(30));
				return admin;
			} catch {
				admin.Dispose();
				throw;
			}
		}

		/// <summary>Creates a per-test session context, rejecting fixture reuse if setup fails.</summary>
		internal GameTestScope CreateScope() {
			this.health.Check();
			try {
				return new GameTestScope(this);
			} catch (Exception error) {
				// Failed administrator setup cannot leave an apparently usable shared fixture.
				this.MarkUnusable(error);
				throw;
			}
		}

		internal void MarkUnusable(Exception error) => this.health.Fail(error);

		/// <summary>Stops the owned server pair.</summary>
		public void Dispose() {
			this.servers.Dispose();
		}
	}
}
