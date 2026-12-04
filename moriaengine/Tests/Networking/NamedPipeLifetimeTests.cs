using System;
using System.IO.Pipes;
using System.Reflection;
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
		/// <summary>Caller-locked synchronous initialization works; a delayed close cannot affect a reused pooled connection.</summary>
		[Fact]
		public async Task DelayedCloseOfAnOldGenerationLeavesTheReplacementUsable() {
			using var stop = new CancellationTokenSource();
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			string name = "moria-pool-test-" + Guid.NewGuid().ToString("N");
			using var factory = new NamedPipeClientFactory<PipeState>(new Protocol(), new object(), stop.Token);
			NamedPipeConnection<PipeState> replacement = null;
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

				var type = typeof(AbstractConnection<NamedPipeConnection<PipeState>, PipeState, string>);
				int generation = (int) type.GetProperty("Generation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(first);
				var close = type.GetMethod("Close", BindingFlags.Instance | BindingFlags.NonPublic, [typeof(string), typeof(int)]);
				first.Close("first session complete");

				// Resume the old generation's close only after the same pooled object belongs to a new pipe.
				using var nextPeer = NewPeer(name);
				var next = factory.ConnectAsync(name, timeout.Token);
				await nextPeer.WaitForConnectionAsync(timeout.Token);
				replacement = await next;
				Assert.Same(first, replacement);
				close.Invoke(first, ["delayed old callback", generation]);
				Assert.True(replacement.IsConnected);
				replacement.SendSinglePacket(Pool<MarkerPacket>.Acquire());
				byte[] marker = new byte[1];
				await nextPeer.ReadExactlyAsync(marker, timeout.Token);
				Assert.Equal(0x55, marker[0]);
			} finally {
				replacement?.Close("test complete");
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
