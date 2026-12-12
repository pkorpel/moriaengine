using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Xunit;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>Owns one test's administrator connection, disposable accounts and observed socket detachments.</summary>
	internal sealed class GameTestScope : IDisposable {
		private readonly GameServerPairWithAdminFixture fixture;
		private readonly GameServerPairFixture servers;
		private readonly int start;
		private readonly Dictionary<IDisposable, (int Port, bool Closed)> clients = new();
		private readonly HashSet<string> accounts = new(StringComparer.Ordinal);
		private readonly List<Action> ownedCleanup = new();
		private bool logoutDelayChanged;

		internal TestGameClient Admin { get; }

		/// <summary>Connects the permanent administrator without changing its account or character state.</summary>
		internal GameTestScope(GameServerPairWithAdminFixture fixture) {
			this.fixture = fixture;
			this.servers = fixture.Servers;
			this.start = this.servers.GameOutputSnapshot().Length;
			this.Admin = fixture.ConnectAdmin();
		}

		/// <summary>Registers a unique disposable account before any login can create it.</summary>
		internal string NewAccount() {
			string name = "disposable" + Guid.NewGuid().ToString("N").Substring(0, 12);
			this.accounts.Add(name);
			return name;
		}

		/// <summary>Authenticates an owned account and registers its socket before game login begins.</summary>
		internal (TestGameClient Client, string[] Characters) Connect(string account) {
			this.RequireOwned(account);
			return TestGameClient.Connect(account, account, client => this.clients.Add(client, (client.LocalPort, false)));
		}

		/// <summary>Registers owned-resource restoration, run last-in-first-out after sockets detach and before account deletion.</summary>
		internal void RegisterCleanup(Action cleanup) => this.ownedCleanup.Add(cleanup);

		/// <summary>Creates an ordinary character on an owned account and waits for completed world entry.</summary>
		internal TestGameClient CreateCharacter(string account, string name) {
			// Connect registers ownership before character creation can partially succeed.
			var (client, characters) = this.Connect(account);
			Assert.Contains(characters, character => character == null);
			client.SendCreateCharacter(name);
			client.ReadPacketPayload(0x55, TimeSpan.FromSeconds(30));
			return client;
		}

		/// <summary>Opens a tracked game socket without authenticating, for explicit denial assertions.</summary>
		internal TestGameClient OpenClient(string account) {
			this.RequireOwned(account);
			var (port, _) = TestGameClient.GetRedirect(account, account);
			var client = new TestGameClient("127.0.0.1", port);
			this.clients.Add(client, (client.LocalPort, false));
			return client;
		}

		/// <summary>Opens a tracked raw TCP socket and returns its seed for encrypted wire login.</summary>
		internal (TcpClient Client, byte[] Seed) OpenRawClient(string account) {
			this.RequireOwned(account);
			var (port, seed) = TestGameClient.GetRedirect(account, account);
			var client = new TcpClient();
			// Raw encryption tests need the same early socket ownership as the plaintext helper.
			try {
				client.Connect(IPAddress.Loopback, port);
				this.clients.Add(client, (((IPEndPoint) client.Client.LocalEndPoint).Port, false));
				return (client, seed);
			} catch {
				client.Dispose();
				throw;
			}
		}

		internal string Ask(TestGameClient client, string command, string marker) =>
			TestCommands.Ask(this.servers, client, command, marker);

		/// <summary>Closes an owned socket once and verifies its exact server-side detachment.</summary>
		internal void Disconnect(IDisposable client) {
			var registration = this.clients[client];
			if (!registration.Closed) {
				// Mark the registration closed only after the server confirms socket detachment.
				TestCommands.Disconnect(this.servers, client, registration.Port, this.start);
				this.clients[client] = (registration.Port, true);
			}
		}

		/// <summary>Returns the character UID reported through its live connection.</summary>
		internal uint Uid(TestGameClient client) {
			string line = this.Ask(client, ".TestReportMyUid", "MY_UID: ");
			return uint.Parse(line.Split(' ')[1], CultureInfo.InvariantCulture);
		}

		/// <summary>Overrides the logout delay and schedules restoration even if the command fails.</summary>
		internal void SetLogoutDelay(int seconds) {
			this.logoutDelayChanged = true;
			this.Ask(this.Admin, ".TestSetLogoutDelay " + seconds.ToString(CultureInfo.InvariantCulture), "LOGOUT_DELAY:");
		}

		/// <summary>Polls owned-character state without requiring a fixed logout sleep.</summary>
		internal string WaitForLingerState(uint uid, string expected, TimeSpan? timeout = null) {
			DateTime deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
			string line;
			// Re-query live state until the timer transition is visible or the bounded wait fails.
			do {
				line = this.Ask(this.Admin, ".TestReportLingerState " + uid, "LINGER_STATE: uid=" + uid);
				if (DateTime.UtcNow <= deadline && line.Contains(expected, StringComparison.Ordinal)) {
					return line;
				}
				Thread.Sleep(100);
			} while (DateTime.UtcNow < deadline);
			Assert.Fail("Expected '" + expected + "' in " + line);
			return line;
		}

		/// <summary>Rejects cross-account message delivery until a positive, ordered private-message fence arrives.</summary>
		internal void AssertNoMessageBeforeFence(TestGameClient client, string forbidden) {
			// This command's reply follows previously queued messages on this same connection.
			client.SendSpeech(".TestSessionFence");
			DateTime deadline = DateTime.UtcNow.AddSeconds(15);
			while (DateTime.UtcNow < deadline) {
				string message = client.ReadSystemMessage(deadline - DateTime.UtcNow);
				Assert.DoesNotContain(forbidden, message);
				if (message == "SESSION_FENCE") {
					return;
				}
			}
			Assert.Fail("The session message fence did not arrive.");
		}

		/// <summary>Closes sockets before account deletion, restores logout settings and reports every cleanup failure.</summary>
		public void Dispose() {
			var errors = new List<Exception>();
			// Materialize keys because observed disconnects update their registration values.
			foreach (IDisposable client in new List<IDisposable>(this.clients.Keys)) {
				CollectCleanupFailure(errors, () => this.Disconnect(client));
			}
			// Restore dependencies in reverse registration order while the administrator is available.
			for (int index = this.ownedCleanup.Count - 1; index >= 0; index--) {
				CollectCleanupFailure(errors, this.ownedCleanup[index]);
			}
			// Account deletion removes only our characters, including their lingering timers.
			foreach (string account in this.accounts) {
				CollectCleanupFailure(errors, () => Assert.Contains("removed=True", this.Ask(this.Admin,
					".TestSessionCleanupAccount \"" + account + "\"", "SESSION_ACCOUNT_CLEANED: " + account)));
			}
			// Keep the administrator connected until restoration has finished.
			if (this.logoutDelayChanged) {
				CollectCleanupFailure(errors, () => this.Ask(this.Admin, ".TestSetLogoutDelay restore", "LOGOUT_DELAY:"));
			}
			CollectCleanupFailure(errors, () => TestCommands.Disconnect(this.servers, this.Admin, this.Admin.LocalPort, this.start));

			// Never allow a later test to continue on a world whose restoration could not be established.
			if (errors.Count != 0) {
				var failure = new AggregateException("Shared-session cleanup failed.", errors);
				this.fixture.MarkUnusable(failure);
				throw failure;
			}
		}

		/// <summary>Collects a cleanup error without abandoning independent resource releases.</summary>
		private static void CollectCleanupFailure(List<Exception> errors, Action action) {
			try {
				action();
			} catch (Exception error) {
				// Retain the error for the final aggregate while allowing other cleanup steps to run.
				errors.Add(error);
			}
		}

		/// <summary>Refuses access to accounts that this scope did not register for cleanup.</summary>
		private void RequireOwned(string account) {
			if (!this.accounts.Contains(account)) {
				throw new InvalidOperationException("The account is not owned by this test scope.");
			}
		}
	}
}
