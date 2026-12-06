using System;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.NamedPipes;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Networking {
	[Collection(EngineCollection.Name)]
	public sealed class NamedPipeLifetimeTests {
		/// <summary>The factory accepts a new named-pipe session after the previous connection closes.</summary>
		[Fact]
		public async Task CanConnectAgainAfterFirstConnectionCloses() {
			using var stop = new CancellationTokenSource();
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			string name = "moria-lifetime-test-" + Guid.NewGuid().ToString("N");
			using var factory = new NamedPipeClientFactory<PipeState>(new Protocol(), new object(), stop.Token);
			NamedPipeConnection<PipeState> second = null;
			try {
				NamedPipeConnection<PipeState> first;
				using (var peer = NewPeer(name)) {
					// Connect initializes synchronously on the lock-owning caller, rather than a blocked continuation.
					var connection = Task.Run(() => {
						lock (factory.LockObject) return factory.Connect(name);
					});
					await peer.WaitForConnectionAsync(timeout.Token);
					first = await connection.WaitAsync(timeout.Token);
				}

				first.Close("first session complete");

				using var nextPeer = NewPeer(name);
				var next = factory.ConnectAsync(name, timeout.Token);
				await nextPeer.WaitForConnectionAsync(timeout.Token);
				second = await next;
				Assert.True(first.IsDisposed);
				Assert.True(second.IsConnected);
				second.SendSinglePacket(Pool<MarkerPacket>.Acquire());
				byte[] marker = new byte[1];
				await nextPeer.ReadExactlyAsync(marker, timeout.Token);
				Assert.Equal(0x55, marker[0]);
			} finally {
				second?.Close("test complete");
				stop.Cancel();
			}
		}

		private static NamedPipeServerStream NewPeer(string name) =>
			new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

		public sealed class PipeState : IConnectionState<NamedPipeConnection<PipeState>, PipeState, string> {
			public void On_Init(NamedPipeConnection<PipeState> conn) { }
			public void On_Close(string reason) { }
			public void On_PacketBeingHandled(IncomingPacket<NamedPipeConnection<PipeState>, PipeState, string> packet) { }
			public IEncryption Encryption => null;
			public ICompression Compression => null;
			public bool PacketGroupsJoiningAllowed => false;
		}

		private sealed class Protocol : IProtocol<NamedPipeConnection<PipeState>, PipeState, string> {
			public IncomingPacket<NamedPipeConnection<PipeState>, PipeState, string> GetPacketImplementation(
					byte id, NamedPipeConnection<PipeState> conn, PipeState state, out bool discardAfterReading) {
				discardAfterReading = true;
				return null;
			}
		}

		public sealed class MarkerPacket : OutgoingPacket {
			public override byte Id => 0x55;
			protected override void Write() { }
		}
	}
}
