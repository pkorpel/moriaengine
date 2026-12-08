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

		/// <summary>Reconnects the fixture-owned administrator character, disposing a failed login.</summary>
		internal TestGameClient ConnectAdmin() {
			this.health.Check();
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

		/// <summary>Runs a session scenario with owned cleanup on both successful and failing paths.</summary>
		internal void Run(Action<GameTestScope> scenario) {
			this.health.Check();
			GameTestScope scope;
			try {
				scope = new GameTestScope(this);
			} catch (Exception error) {
				// Failed administrator setup cannot leave an apparently usable shared fixture.
				this.MarkUnusable(error);
				throw;
			}
			TestCleanup.Run(() => scenario(scope), scope.Dispose);
		}

		internal void MarkUnusable(Exception error) => this.health.Fail(error);

		/// <summary>Stops the owned server pair.</summary>
		public void Dispose() {
			this.servers.Dispose();
		}
	}
}
