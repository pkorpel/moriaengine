using System;
using SteamEngine.Communication.TCP;
using SteamEngine.Networking;

namespace SteamEngine.CompiledScripts {
	/// <summary>#1222 - what the game server's socket to the caller's client says about Nagle. Client side:
	/// Tests/Protocol/SocketNoDelayTests.cs.</summary>
	public static class SocketNoDelayTests {
		[SteamFunction]
		public static void TestSocketNoDelay(Character self) {
			GameState state = self.GameState;
			Console.WriteLine("SOCKET_NODELAY: " + (state?.Sender is TcpConnection<GameState> conn && conn.NoDelay));
		}
	}
}
