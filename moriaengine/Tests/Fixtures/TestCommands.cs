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

		/// <summary>Sends a command and returns its matching new output line, never an earlier occurrence.</summary>
		internal static string Ask(GameServerPairFixture servers, TestGameClient client, string command, string marker) {
			int mark = servers.GameOutputSnapshot().Length;
			client.SendSpeech(command);
			Assert.True(servers.WaitForGameOutputSince(marker, mark, Wait), "No '" + marker + "' after " + command);
			// Return just the matching line, without unrelated output following the response.
			string output = servers.GameOutputSnapshot();
			int index = output.LastIndexOf(marker, StringComparison.Ordinal);
			int end = output.IndexOf('\n', index);
			return end < 0 ? output.Substring(index) : output.Substring(index, end - index);
		}

		/// <summary>Closes an owned socket and waits for its exact server-side detachment after the supplied fence.</summary>
		internal static void Disconnect(GameServerPairFixture servers, IDisposable client, int port, int since) {
			client.Dispose();
			Assert.True(servers.WaitForGameOutputSince("IP=127.0.0.1:" + port + ") closed:", since, Wait),
				"No server-side disconnect for port " + port);
		}
	}
}
