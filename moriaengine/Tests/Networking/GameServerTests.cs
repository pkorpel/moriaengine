using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.TCP;
using SteamEngine.Networking;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Networking {
	[Collection(EngineCollection.Name)]
	public sealed class GameServerTests {
		/// <summary>The game server attaches a configured session and dispatches only packets allowed before login.</summary>
		[Fact]
		public void GameServerCreatesAndAttachesSession() {
			var gate = new object();
			var clients = new GameClients();
			var log = new RecordingLogger();
			using var host = new GameServer(new GameListenerConfiguration(), log,
				new GameServerProtocol(), new GameServerGate(gate), clients,
				new ClientTextConfiguration { defaultLanguage = Language.Czech });
			using var connection = new TcpConnection<GameState>();
			connection.SetTransport(new StreamTransport(new MemoryStream(), () => true), new IPEndPoint(IPAddress.Loopback, 1));
			var state = host.CreateAndAttach(connection);
			var packet = new RecordingPacket();

			Assert.Same(gate, host.SyncRoot);
			Assert.Same(connection, state.Sender);
			Assert.Contains(state, clients.AllClients);
			Assert.Contains("connected from 127.0.0.1:1", Assert.Single(log.Entries).Display);
			Assert.Equal(Language.Czech, state.Language);
			var previousSrc = Globals.Src;
			try {
				var otherSrc = new ConsoleDummy(null, _ => { });
				Globals.SetSrc(otherSrc);
				host.Dispatch(0x00, null, state, packet);
				Assert.Equal(0, packet.Handled);
				Assert.Same(otherSrc, Globals.Src);
				host.Dispatch(0xbd, null, state, packet);
				Assert.Equal(1, packet.Handled);
				Assert.Null(packet.Source);
			} finally {
				Globals.SetSrc(previousSrc);
			}
			host.Detach(state, "test complete");
			Assert.Empty(clients.AllClients);
			Assert.Contains("closed: test complete", log.Entries.Last().Display);
		}

		/// <summary>The service holds the game port only between StartListening and StopListening, and logs both.</summary>
		[Fact]
		public void ListensUntilStoppedThenReleasesThePort() {
			var log = new RecordingLogger();
			using var service = CreateListener(0, log);
			service.Init();
			Assert.Null(service.BoundEndpoint);

			service.StartListening();
			int port = service.BoundEndpoint.Port;
			Assert.False(CanBind(port));

			service.StopListening();
			Assert.Null(service.BoundEndpoint);
			Assert.True(CanBind(port));
			Assert.Equal(["Listening on port " + port, "Stopped listening on port " + port],
				log.Entries.Where(e => e.Kind == LogKind.Line).Select(e => e.Message.ToString()));
		}

		/// <summary>Stopping the listener detaches and closes its active clients, and it can start again.</summary>
		[Fact]
		public async Task StopClosesActiveClientsAndCanRestart() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var gate = new object();
			var clients = new GameClients();
			using var service = new GameServer(new GameListenerConfiguration { game = 0 }, new RecordingLogger(),
				new GameServerProtocol(), new GameServerGate(gate), clients, new ClientTextConfiguration());
			service.StartListening();
			using var client = new System.Net.Sockets.TcpClient();
			await client.ConnectAsync(IPAddress.Loopback, service.BoundEndpoint.Port, timeout.Token);

			// Wait for the accepted connection to attach before stopping the owner.
			Assert.True(SpinWait.SpinUntil(() => {
				lock (gate) return clients.AllClients.Count == 1;
			}, TimeSpan.FromSeconds(10)));
			service.StopListening();
			lock (gate) Assert.Empty(clients.AllClients);
			Assert.Equal(0, await client.GetStream().ReadAsync(new byte[1], timeout.Token));

			service.StartListening();
			Assert.NotNull(service.BoundEndpoint);
		}

		/// <summary>A taken port fails the start without leaving a half-started transport, so a later start works.</summary>
		[Fact]
		public void FailedBindLeavesNothingRunning() {
			using var blocker = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
			blocker.Bind(new IPEndPoint(IPAddress.Any, 0));
			blocker.Listen(1);
			ushort port = (ushort) ((IPEndPoint) blocker.LocalEndPoint).Port;
			using var service = CreateListener(port, new RecordingLogger());

			Assert.Throws<FatalException>(service.StartListening);
			Assert.Null(service.BoundEndpoint);

			blocker.Close();
			service.StartListening();
			Assert.Equal(port, service.BoundEndpoint.Port);
		}

		/// <summary>Exercises the game listener's wire protocol and codecs without dispatching to the game.</summary>
		[Fact]
		public async Task DecodesAndSendsPacketsOverTcpWithoutTheGame() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new RecordingHost();
			using var server = new TcpServer<GameState>(new GameServerProtocol(), host, new RecordingLogger());
			server.Bind(new IPEndPoint(IPAddress.Loopback, 0));

			// A matching game-login seed selects plaintext input; the recording host never runs the login handler.
			using (var client = new System.Net.Sockets.TcpClient()) {
				await client.ConnectAsync(IPAddress.Loopback, server.BoundTo.Port, timeout.Token);
				var stream = client.GetStream();
				byte[] login = new byte[69];
				login[3] = login[8] = 1;
				login[4] = 0x91;
				await stream.WriteAsync(login, timeout.Token);

				// Send a variable-length packet and verify the host captures its decoded field.
				byte[] version = Encoding.ASCII.GetBytes("3.0.6m\0");
				await stream.WriteAsync(new byte[] { 0xbd, 0, (byte) (version.Length + 3) }, timeout.Token);
				await stream.WriteAsync(version, timeout.Token);
				Assert.Equal("3.0.6m", await host.Version.Task.WaitAsync(timeout.Token));

				// The server-to-client path uses the production Huffman profile even with no world.
				byte[] wire = new byte[8];
				byte[] marker = [0x73, 0x5a];
				int length = GameCompression.instance.Compress(marker, 0, wire, 0, marker.Length);
				var received = new byte[length];
				await stream.ReadExactlyAsync(received, timeout.Token);
				Assert.Equal(marker, Protocol.HuffmanDecompressor.DecompressOneFrame(received, 0, received.Length).decoded);
			}

			await host.Closed.Task.WaitAsync(timeout.Token);
		}

		private static GameServer CreateListener(ushort port, ILogger log) =>
			new(new GameListenerConfiguration { game = port }, log, new GameServerProtocol(),
				new GameServerGate(new object()), new GameClients(), new ClientTextConfiguration());

		private sealed class RecordingHost : IConnectionHost<TcpConnection<GameState>, GameState, IPEndPoint> {
			public object SyncRoot { get; } = new();
			public readonly TaskCompletionSource<string> Version = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public readonly TaskCompletionSource Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

			public GameState CreateAndAttach(TcpConnection<GameState> conn) {
				var state = new GameState(Language.English);
				return state;
			}
			public void Detach(GameState state, string reason) => Closed.TrySetResult();

			/// <summary>Copies the version out of the pooled decoder and queues a reply without calling Handle.</summary>
			public void Dispatch(byte id, TcpConnection<GameState> conn, GameState state,
					IncomingPacket<TcpConnection<GameState>, GameState, IPEndPoint> packet) {
				if (packet is ClientVersionInPacket version) {
					Version.TrySetResult(version.VersionText);
					conn.SendSinglePacket(new ReplyMarker());
				}
			}
		}

		private sealed class ReplyMarker : OutgoingPacket {
			public override byte Id => 0x73;
			protected override void Write() => EncodeByte(0x5a);
		}

		private sealed class RecordingPacket : IncomingPacket<TcpConnection<GameState>, GameState, IPEndPoint> {
			public int Handled { get; private set; }
			public ISrc Source { get; private set; }
			protected override ReadPacketResult Read() => ReadPacketResult.Success;
			protected internal override void Handle(TcpConnection<GameState> conn, GameState state) {
				this.Source = Globals.Src;
				this.Handled++;
			}
		}

		/// <summary>Checks whether the wildcard TCP endpoint is available to another listener.</summary>
		private static bool CanBind(int port) {
			using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
			try {
				probe.Bind(new IPEndPoint(IPAddress.Any, port));
				return true;
			} catch (SocketException) {
				return false;
			}
		}
	}
}
