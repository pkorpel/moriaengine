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
	public sealed class GameListenerServiceTests {
		/// <summary>The game host attaches a configured session and dispatches only packets allowed before login.</summary>
		[Fact]
		public void GameHostCreatesAndAttachesSession() {
			var gate = new object();
			var clients = new GameClientService();
			var host = new GameConnectionHostService(new GameHostGate(gate), clients,
				new ClientTextConfiguration { defaultLanguage = Language.Czech }, new RecordingLogger());
			using var connection = new TcpConnection<GameState>();
			connection.SetTransport(new StreamTransport(new MemoryStream(), () => true), new IPEndPoint(IPAddress.Loopback, 1));
			var state = host.CreateAndAttach(connection);
			var packet = new RecordingPacket();

			Assert.Same(gate, host.SyncRoot);
			Assert.Same(state, connection.State);
			Assert.Same(connection, state.Conn);
			Assert.Contains(state, clients.AllClients);
			Assert.Equal(Language.Czech, state.Language);
			host.Dispatch(0x00, null, state, packet);
			Assert.Equal(0, packet.Handled);
			host.Dispatch(0xbd, null, state, packet);
			Assert.Equal(1, packet.Handled);
			host.Detach(state, "test complete");
			Assert.Empty(clients.AllClients);
		}

		/// <summary>The service holds the game port only between StartListening and StopListening, and logs both.</summary>
		[Fact]
		public void ListensUntilStoppedThenReleasesThePort() {
			var log = new RecordingLogger();
			using var service = CreateListener(0, log, new RecordingHost());
			service.Init();
			Assert.Null(service.BoundEndpoint);

			service.StartListening();
			int port = service.BoundEndpoint.Port;
			Assert.False(CanBind(port));

			service.StopListening();
			Assert.Null(service.BoundEndpoint);
			Assert.True(CanBind(port));
			Assert.Equal(["Listening on port " + port, "Stopped listening on port " + port],
				log.Entries.Select(e => e.Message.ToString()));
		}

		/// <summary>A taken port fails the start without leaving a half-started transport, so a later start works.</summary>
		[Fact]
		public void FailedBindLeavesNothingRunning() {
			using var blocker = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
			blocker.Bind(new IPEndPoint(IPAddress.Any, 0));
			blocker.Listen(1);
			ushort port = (ushort) ((IPEndPoint) blocker.LocalEndPoint).Port;
			using var service = CreateListener(port, new RecordingLogger(), new RecordingHost());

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
			using var service = CreateListener(0, new RecordingLogger(), host);
			service.StartListening();

			// A matching game-login seed selects plaintext input; the recording host never runs the login handler.
			using (var client = new System.Net.Sockets.TcpClient()) {
				await client.ConnectAsync(IPAddress.Loopback, service.BoundEndpoint.Port, timeout.Token);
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

		private static GameListenerService CreateListener(ushort port, ILogger log,
				IConnectionHost<TcpConnection<GameState>, GameState, IPEndPoint> host) =>
			new(new GameListenerConfiguration { game = port }, log, new GameServerProtocol(), host);

		private sealed class RecordingHost : IConnectionHost<TcpConnection<GameState>, GameState, IPEndPoint> {
			public object SyncRoot { get; } = new();
			public readonly TaskCompletionSource<string> Version = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public readonly TaskCompletionSource Closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

			public GameState CreateAndAttach(TcpConnection<GameState> conn) {
				var state = new GameState(Language.English);
				conn.AttachState(state);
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
			protected override ReadPacketResult Read() => ReadPacketResult.Success;
			protected internal override void Handle(TcpConnection<GameState> conn, GameState state) => this.Handled++;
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
