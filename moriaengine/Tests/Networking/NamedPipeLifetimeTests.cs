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
		/// <summary>Managing the listener does not wait for the host's callback gate.</summary>
		[Fact]
		public async Task ListenerManagementDoesNotAcquireHostGate() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new DisposeOnAttachHost();
			using var server = new NamedPipeServer<PipeState>(new Protocol(), host, timeout.Token, new RecordingLogger());
			string name = "moria-gate-test-" + Guid.NewGuid().ToString("N");
			Task bindAndUnbind;
			bool completedWhileLocked;
			lock (host.SyncRoot) {
				bindAndUnbind = Task.Run(() => {
					server.Bind(name);
					Assert.True(server.IsBound);
					server.UnBind();
				});
				completedWhileLocked = bindAndUnbind.Wait(TimeSpan.FromSeconds(2));
			}
			await bindAndUnbind.WaitAsync(timeout.Token);
			Assert.True(completedWhileLocked);
		}

		/// <summary>A host requires a factory rather than constructing state without dependencies.</summary>
		[Fact]
		public void ConnectionHostRejectsMissingStateFactory() {
			Assert.Throws<ArgumentNullException>(() =>
				new ConnectionHost<NamedPipeConnection<PipeState>, PipeState, string>(new object(), null, (state, conn) => state.On_Init(conn), new RecordingLogger()));
		}

		/// <summary>The factory accepts a new named-pipe session after the previous connection closes.</summary>
		[Fact]
		public async Task CanConnectAgainAfterFirstConnectionCloses() {
			using var stop = new CancellationTokenSource();
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			string name = "moria-lifetime-test-" + Guid.NewGuid().ToString("N");
			int created = 0;
			object hostGate = new();
			using var factory = new NamedPipeClientFactory<PipeState>(new Protocol(), hostGate, stop.Token,
				() => new PipeState(++created), (state, connection) => state.On_Init(connection), new RecordingLogger());
			NamedPipeConnection<PipeState> second = null;
			try {
				NamedPipeConnection<PipeState> first;
				using (var peer = NewPeer(name)) {
					// Connect initializes synchronously on the lock-owning caller, rather than a blocked continuation.
					var connection = Task.Run(() => {
						lock (hostGate) return factory.Connect(name);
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
				Assert.Equal(1, first.State.Serial);
				Assert.Equal(2, second.State.Serial);
				second.SendSinglePacket(Pool<MarkerPacket>.Acquire());
				byte[] marker = new byte[1];
				await nextPeer.ReadExactlyAsync(marker, timeout.Token);
				Assert.Equal(0x55, marker[0]);
			} finally {
				second?.Close("test complete");
				stop.Cancel();
			}
		}

		/// <summary>Disposal during host attachment must not let the accept callback create another listener.</summary>
		[Fact]
		public async Task AcceptCallbackCannotRebindDisposedServer() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			var host = new DisposeOnAttachHost();
			using var server = new NamedPipeServer<PipeState>(new Protocol(), host, timeout.Token, new RecordingLogger());
			host.DisposeOwner = server.Dispose;
			string name = "moria-dispose-accept-" + Guid.NewGuid().ToString("N");
			server.Bind(name);

			// A lifecycle callback can synchronously stop its owner while accept initialization holds the host gate.
			using var first = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
			await first.ConnectAsync(timeout.Token);
			await host.Attached.Task.WaitAsync(timeout.Token);

			// A surviving/recreated listener would let the next peer connect despite disposal.
			using var next = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
			using var noListener = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
			await Assert.ThrowsAnyAsync<OperationCanceledException>(() => next.ConnectAsync(noListener.Token));
			Assert.False(server.IsBound);
		}

		private static NamedPipeServerStream NewPeer(string name) =>
			new(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

		public sealed class PipeState(int serial) : IConnectionState<NamedPipeConnection<PipeState>, PipeState, string> {
			public int Serial { get; } = serial;
			public void On_Init(NamedPipeConnection<PipeState> conn) { }
			public void On_Close(string reason) { }
			public IEncryption Encryption => null;
			public ICompression Compression => null;
		}

		private sealed class Protocol : IProtocol<NamedPipeConnection<PipeState>, PipeState, string> {
			public IncomingPacket<NamedPipeConnection<PipeState>, PipeState, string> GetPacketImplementation(byte id) => null;
		}

		private sealed class DisposeOnAttachHost : IConnectionHost<NamedPipeConnection<PipeState>, PipeState, string> {
			public object SyncRoot { get; } = new();
			public Action DisposeOwner { get; set; }
			public TaskCompletionSource Attached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			/// <summary>Stops the owner during its reentrant session attachment callback.</summary>
			public PipeState CreateAndAttach(NamedPipeConnection<PipeState> connection) {
				var state = new PipeState(1);
				this.DisposeOwner();
				this.Attached.TrySetResult();
				return state;
			}
			public void Detach(PipeState state, string reason) { }
			public void Dispatch(byte id, NamedPipeConnection<PipeState> connection, PipeState state,
				IncomingPacket<NamedPipeConnection<PipeState>, PipeState, string> packet) => throw new NotSupportedException();
		}

		public sealed class MarkerPacket : OutgoingPacket {
			public override byte Id => 0x55;
			protected override void Write() { }
		}
	}
}
