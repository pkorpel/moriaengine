using System;
using Xunit;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>Connects protocol characters and reads command output after an explicit log fence.</summary>
	internal static class TestCommands {
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

		/// <summary>Creates a character through both login hops, disposing the client if world entry fails.</summary>
		internal static TestGameClient Connect(string account, string character) {
			var (client, _) = TestGameClient.Connect(account, account);
			try {
				// World entry must complete before callers send commands or inspect the scene.
				client.SendCreateCharacter(character);
				client.ReadPacketPayload(0x55, Wait);
				return client;
			} catch {
				// A failed creation never transfers socket ownership to the caller.
				client.Dispose();
				throw;
			}
		}

		/// <summary>Reconnects a saved character and returns its client after world entry.</summary>
		internal static TestGameClient ConnectExisting(string account, string character) {
			var (client, characters) = TestGameClient.Connect(account, account);
			try {
				Select(client, characters, character);
				client.ReadPacketPayload(0x55, Wait);
				return client;
			} catch {
				// A failed selection never transfers socket ownership to the caller.
				client.Dispose();
				throw;
			}
		}

		/// <summary>Selects an existing character by name. The caller reads the world-entry packets it needs.</summary>
		internal static void Select(TestGameClient client, string[] characters, string character) {
			int slot = Array.IndexOf(characters, character);
			Assert.True(slot >= 0, "No character '" + character + "' among: " + string.Join(", ", characters));
			client.SendSelectCharacter(slot);
		}

		/// <summary>Sends a command and returns its matching new output line, never an earlier occurrence. Uses the supplied
		/// timeout when present, otherwise the standard command wait.</summary>
		internal static string Ask(GameServerPairFixture servers, TestGameClient client, string command, string marker, TimeSpan? timeout = null) {
			int mark = servers.GameOutputSnapshot().Length;
			client.SendSpeech(command);
			Assert.True(servers.WaitForGameOutputSince(marker, mark, timeout ?? Wait), "No '" + marker + "' after " + command);
			// Return just the matching line, without unrelated output following the response.
			string output = servers.GameOutputSnapshot();
			int index = output.LastIndexOf(marker, StringComparison.Ordinal);
			return GameServerPairFixture.LineAt(output, index);
		}

		/// <summary>Closes an owned socket and waits for its exact server-side detachment after the supplied fence.</summary>
		internal static void Disconnect(GameServerPairFixture servers, IDisposable client, int port, int since) {
			client.Dispose();
			Assert.True(servers.WaitForGameOutputSince("IP=127.0.0.1:" + port + ") closed:", since, Wait),
				"No server-side disconnect for port " + port);
		}
	}
}
