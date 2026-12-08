using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.TCP;
using SteamEngine.Networking;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Networking {
	public sealed class ConnectionPumpTests {
		/// <summary>Disposing an idle transport owner does not wait for the host's game gate.</summary>
		[Fact]
		public async Task DisposingIdleOwnerDoesNotAcquireHostGate() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new Host();
			using var core = new TestCore(host);
			Task dispose;
			bool completedWhileLocked;
			lock (host.SyncRoot) {
				dispose = Task.Run(core.Dispose);
				completedWhileLocked = dispose.Wait(TimeSpan.FromSeconds(2));
			}
			await dispose.WaitAsync(timeout.Token);
			Assert.True(completedWhileLocked);
		}

		/// <summary>Attachment and detachment use the host gate, but transport disposal does not.</summary>
		[Fact]
		public void ClosingSessionReleasesHostGateBeforeTransportDisposal() {
			var host = new Host();
			using var core = new TestCore(host);
			bool disposedUnderHostGate = true;
			var io = new FakeTransport(onDispose: () => disposedUnderHostGate = Monitor.IsEntered(host.SyncRoot));
			var conn = core.Connect(io);

			conn.Close("test complete");

			Assert.True(host.AttachedUnderGate);
			Assert.True(host.DetachedUnderGate);
			Assert.False(disposedUnderHostGate);
		}

		/// <summary>A state returned after reentrant owner disposal is detached exactly once.</summary>
		[Fact]
		public void DisposalDuringAttachmentDetachesReturnedState() {
			TestCore core = null;
			var host = new Host(() => {
				core.Dispose();
				return new State();
			});
			using (core = new TestCore(host)) {
				var io = new FakeTransport();
				var conn = core.Connect(io);
				Assert.True(conn.IsDisposed);
				Assert.True(io.Disposed);
				Assert.Equal(1, host.CloseCount);
				Assert.True(host.DetachedUnderGate);
			}
		}

		/// <summary>Concurrent shutdown waits for attachment without holding the transport lifecycle gate.</summary>
		[Fact]
		public async Task ShutdownDuringAttachmentDetachesTheSession() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			using var release = new ManualResetEventSlim();
			var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			var host = new Host(() => {
				entered.TrySetResult();
				if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Attachment not released");
				return new State();
			});
			using var core = new TestCore(host);
			var io = new FakeTransport();
			Task<TcpConnection<State>> connect = Task.Run(() => core.Connect(io));
			await entered.Task.WaitAsync(timeout.Token);
			Task dispose = Task.Run(core.Dispose);
			try {
				Task<bool> probe = Task.Run(() => SpinWait.SpinUntil(() => core.Stopping, TimeSpan.FromSeconds(2)));
				Assert.True(await probe.WaitAsync(timeout.Token));
			} finally {
				release.Set();
			}
			var conn = await connect.WaitAsync(timeout.Token);
			await dispose.WaitAsync(timeout.Token);
			Assert.Equal(1, host.CloseCount);
			Assert.True(host.DetachedUnderGate);
			Assert.True(conn.IsDisposed);
			Assert.True(io.Disposed);
		}

		/// <summary>A refused session closes without starting I/O or calling detach on absent state.</summary>
		[Fact]
		public async Task RefusedSessionClosesWithoutStartingPumps() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new Host(() => null);
			using var core = new TestCore(host);
			var io = new FakeTransport();
			var conn = core.Connect(io);

			await io.Disposal.Task.WaitAsync(timeout.Token);
			Assert.True(conn.IsDisposed);
			Assert.Null(conn.State);
			Assert.False(io.ReadStarted.Task.IsCompleted);
			Assert.Equal(0, host.CloseCount);
		}

		/// <summary>Fragmented input is framed before the recording host receives the decoded value.</summary>
		[Fact]
		public async Task FakeTransportFeedsProtocolAndDispatcher() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new Host();
			using var core = new TestCore(host);
			var io = new FakeTransport();
			var conn = core.Connect(io);
			try {
				Assert.NotNull(conn.State);
				io.Feed([0x42]);
				io.Feed([0x7a]);
				Assert.Equal(0x7a, await host.Value.Task.WaitAsync(timeout.Token));
			} finally {
				conn.Close("test complete");
			}
		}

		/// <summary>A blocked recipient cannot delay another, and partial writes retain fan-out order.</summary>
		[Fact]
		public async Task FanoutIsIndependentAndPartialWritesStayOrdered() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			using var core = new TestCore(new Host());
			var slow = new FakeTransport(blockWrites: true);
			var fast = new FakeTransport();
			var a = core.Connect(slow);
			var b = core.Connect(fast);
			try {
				var packet = new MarkerPacket(1);
				using (var group = PacketGroup.Create()) {
					group.AddPacket(packet);
					a.SendPacketGroup(group);
					b.SendPacketGroup(group);
				}
				a.SendSinglePacket(new MarkerPacket(2));
				b.SendSinglePacket(new MarkerPacket(2));
				await slow.WriteStarted.Task.WaitAsync(timeout.Token);
				await fast.WaitForBytes(4, timeout.Token);
				Assert.Equal(new byte[] { 0x55, 1, 0x55, 2 }, fast.Bytes);
				Assert.Empty(slow.Bytes);
				Assert.Equal(1, packet.Writes);
				slow.ReleaseWrites();
				await slow.WaitForBytes(4, timeout.Token);
				Assert.Equal(fast.Bytes, slow.Bytes);
			} finally {
				a.Close("test complete");
				b.Close("test complete");
			}
		}

		/// <summary>Outgoing encryption proceeds while the independent receive cipher is busy.</summary>
		[Fact]
		public async Task EncryptionCanRunWhileDecryptionIsInProgress() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			using var cipher = new BlockingCipher(blockInit: false);
			using var core = new TestCore(new Host(() => new State { Encryption = cipher }));
			var io = new FakeTransport();
			var conn = core.Connect(io);
			try {
				io.Feed([0, 0]);
				await cipher.Entered.Task.WaitAsync(timeout.Token);
				conn.SendSinglePacket(new MarkerPacket(7));
				await io.WaitForBytes(2, timeout.Token).WaitAsync(TimeSpan.FromSeconds(2));
				Assert.Equal(new byte[] { 0x55, 7 }, io.Bytes);
			} finally {
				cipher.Release();
				conn.Close("test complete");
				await conn.Completion.WaitAsync(timeout.Token);
			}
		}

		/// <summary>A writer waits for an initialization already in progress before encrypting.</summary>
		[Theory]
		[InlineData(EncryptionInitResult.SuccessUseEncryption)]
		[InlineData(EncryptionInitResult.SuccessNoEncryption)]
		public async Task WriterWaitsForEncryptionInitialization(EncryptionInitResult result) {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			using var cipher = new BlockingCipher(blockInit: true, result);
			using var core = new TestCore(new Host(() => new State { Encryption = cipher }));
			var io = new FakeTransport();
			var conn = core.Connect(io);
			try {
				io.Feed([0]);
				await cipher.Entered.Task.WaitAsync(timeout.Token);
				conn.SendSinglePacket(new MarkerPacket(7));
				await Task.Delay(100, timeout.Token);
				Assert.False(io.FirstWriteLength.Task.IsCompleted);
				Assert.False(conn.IsDisposed);
				cipher.Release();
				await io.WaitForBytes(2, timeout.Token);
				Assert.Equal(new byte[] { 0x55, 7 }, io.Bytes);
				Assert.Equal(result == EncryptionInitResult.SuccessUseEncryption ? 1 : 0, cipher.EncryptCalls);
			} finally {
				cipher.Release();
				conn.Close("test complete");
				await conn.Completion.WaitAsync(timeout.Token);
			}
		}

		/// <summary>Sending before encryption negotiation starts still closes the connection.</summary>
		[Fact]
		public async Task WriterBeforeEncryptionInitializationCloses() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			using var cipher = new BlockingCipher(blockInit: true);
			var host = new Host(() => new State { Encryption = cipher });
			using var core = new TestCore(host);
			var io = new FakeTransport();
			var conn = core.Connect(io);

			conn.SendSinglePacket(new MarkerPacket(7));

			Assert.Contains("encryption not initialised", await host.Closed.Task.WaitAsync(timeout.Token));
			await conn.Completion.WaitAsync(timeout.Token);
			Assert.Empty(io.Bytes);
			Assert.Equal(0, cipher.EncryptCalls);
		}

		/// <summary>Recipients advance their own cipher without changing the shared prepared bytes.</summary>
		[Fact]
		public async Task RecipientEncryptionKeepsIndependentState() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var firstCipher = new Cipher(1);
			var secondCipher = new Cipher(16);
			using var firstCore = new TestCore(new Host(() => new State { Encryption = firstCipher }));
			using var secondCore = new TestCore(new Host(() => new State { Encryption = secondCipher }));
			var firstIo = new FakeTransport();
			var secondIo = new FakeTransport();
			var first = firstCore.Connect(firstIo);
			var second = secondCore.Connect(secondIo);
			try {
				// Initialize each cipher on its reader before the same group reaches both writers.
				firstIo.Feed([0]);
				secondIo.Feed([0]);
				await Task.WhenAll(firstCipher.Ready.Task, secondCipher.Ready.Task).WaitAsync(timeout.Token);
				using var group = PacketGroup.Create();
				group.AddPacket(new MarkerPacket(1));
				first.SendPacketGroup(group);
				second.SendPacketGroup(group);
				first.SendPacketGroup(group);
				second.SendPacketGroup(group);
				await Task.WhenAll(firstIo.WaitForBytes(4, timeout.Token), secondIo.WaitForBytes(4, timeout.Token));
				Assert.Equal(new byte[] { 0x54, 3, 0x56, 5 }, firstIo.Bytes);
				Assert.Equal(new byte[] { 0x45, 0x10, 0x47, 0x12 }, secondIo.Bytes);
				Assert.Equal(new byte[] { 0x55, 1 }, group.Prepare(null).Bytes.ToArray());
			} finally {
				first.Close("test complete");
				second.Close("test complete");
				await Task.WhenAll(first.Completion, second.Completion).WaitAsync(timeout.Token);
			}
		}

		/// <summary>A failed write closes once, and closing while I/O is pending disposes the transport.</summary>
		[Fact]
		public async Task FailureAndCancellationReleaseTheSession() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new Host();
			using var core = new TestCore(host);
			var io = new FakeTransport(failWrites: true);
			var conn = core.Connect(io);
			conn.SendSinglePacket(new MarkerPacket(1));
			Assert.Equal("write failed", await host.Closed.Task.WaitAsync(timeout.Token));
			conn.Close("second close");
			Assert.Equal(1, host.CloseCount);
			await io.Disposal.Task.WaitAsync(timeout.Token);
		}

		/// <summary>Closing during pending read and write cancels both operations and disposes the transport.</summary>
		[Fact]
		public async Task CloseCancelsPendingOperations() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			using var core = new TestCore(new Host());
			var io = new FakeTransport(blockWrites: true);
			var conn = core.Connect(io);
			conn.SendSinglePacket(new MarkerPacket(1));
			await io.WriteStarted.Task.WaitAsync(timeout.Token);
			await io.ReadStarted.Task.WaitAsync(timeout.Token);
			conn.Close("test close");
			await io.ReadStopped.Task.WaitAsync(timeout.Token);
			await io.WriteStopped.Task.WaitAsync(timeout.Token);
			await conn.Completion.WaitAsync(timeout.Token);
			Assert.True(io.Disposed);
		}

		/// <summary>Graceful close waits for the connection's queued bytes without blocking the caller.</summary>
		[Fact]
		public async Task CloseAfterPendingSendsDrainsBeforeDetaching() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new Host();
			using var core = new TestCore(host);
			var io = new FakeTransport(blockWrites: true);
			var conn = core.Connect(io);
			conn.SendSinglePacket(new MarkerPacket(3));
			await io.WriteStarted.Task.WaitAsync(timeout.Token);
			conn.CloseAfterPendingSends("drained");
			Assert.False(host.Closed.Task.IsCompleted);
			core.HandlePacket(0x42, conn, conn.State, new MarkerInPacket());
			Assert.False(host.Value.Task.IsCompleted);
			io.ReleaseWrites();
			Assert.Equal("drained", await host.Closed.Task.WaitAsync(timeout.Token));
			Assert.Equal(new byte[] { 0x55, 3 }, io.Bytes);
		}

		/// <summary>A login refusal reaches the transport before the connection closes.</summary>
		[Fact]
		public async Task LoginDenialDrainsBeforeClosing() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new Host();
			using var core = new TestCore(host);
			var io = new FakeTransport(blockWrites: true);
			var conn = core.Connect(io);
			var features = new ClientFeaturesConfiguration();
			ConfigurationRegistry.Register(typeof(ClientFeaturesConfiguration), features);

			try {
				PreparedPacketGroups.SendLoginDeniedAndClose(conn, LoginDeniedReason.Blocked, "blocked");
				await io.WriteStarted.Task.WaitAsync(timeout.Token);
				Assert.False(host.Closed.Task.IsCompleted);
				io.ReleaseWrites();
				Assert.Equal("blocked", await host.Closed.Task.WaitAsync(timeout.Token));
				Assert.Equal(new byte[] { 0x82, (byte) LoginDeniedReason.Blocked }, io.Bytes);
			} finally {
				ConfigurationRegistry.Unregister(typeof(ClientFeaturesConfiguration), features);
			}
		}

		/// <summary>A stalled drain closes the session and cancels its pending write.</summary>
		[Fact]
		public async Task StalledDrainTimesOut() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			Assert.Throws<ArgumentOutOfRangeException>(() => new ConnectionOptions { DrainTimeout = TimeSpan.FromTicks(1) }.Validate());
			var host = new Host();
			using var core = new TestCore(host, new ConnectionOptions { DrainTimeout = TimeSpan.FromMilliseconds(1) });
			var io = new FakeTransport(blockWrites: true);
			var conn = core.Connect(io);
			conn.SendSinglePacket(new MarkerPacket(1));
			await io.WriteStarted.Task.WaitAsync(timeout.Token);
			conn.CloseAfterPendingSends("drain");

			Assert.Equal("Outgoing drain timed out", await host.Closed.Task.WaitAsync(timeout.Token));
			await conn.Completion.WaitAsync(timeout.Token);
			Assert.Empty(io.Bytes);
		}

		/// <summary>Disposing the owner closes an idle connection with a pending read.</summary>
		[Fact]
		public async Task DisposingOwnerClosesIdleConnection() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new Host();
			using var core = new TestCore(host);
			var io = new FakeTransport();
			var conn = core.Connect(io);
			await io.ReadStarted.Task.WaitAsync(timeout.Token);
			core.Dispose();
			Assert.True(host.Closed.Task.IsCompleted);
			Assert.Equal("Connection owner disposed", await host.Closed.Task.WaitAsync(timeout.Token));
			await io.Disposal.Task.WaitAsync(timeout.Token);
			await conn.Completion.WaitAsync(timeout.Token);
		}

		/// <summary>A client that stops reading is closed explicitly when its byte budget is exhausted.</summary>
		[Fact]
		public async Task OverflowClosesSlowClientWithoutBlockingProducer() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new Host();
			using var core = new TestCore(host, new ConnectionOptions { MaxPendingBytes = 66 });
			var io = new FakeTransport(blockWrites: true);
			var conn = core.Connect(io);
			var healthyIo = new FakeTransport();
			var healthy = core.Connect(healthyIo);
			conn.SendSinglePacket(new MarkerPacket(1));
			await io.WriteStarted.Task.WaitAsync(timeout.Token);
			conn.SendSinglePacket(new MarkerPacket(2));
			Assert.Equal("Outgoing queue exceeded 66 bytes", await host.Closed.Task.WaitAsync(timeout.Token));
			await io.Disposal.Task.WaitAsync(timeout.Token);

			// An existing healthy peer on the same owner continues to receive output after overflow closes its neighbor.
			healthy.SendSinglePacket(new MarkerPacket(3));
			await healthyIo.WaitForBytes(2, timeout.Token);
			Assert.Equal(new byte[] { 0x55, 3 }, healthyIo.Bytes);
			Assert.False(healthy.IsDisposed);
		}

		/// <summary>Packet serialization failure closes only its session without escaping to the producer.</summary>
		[Fact]
		public async Task PreparationFailureDoesNotEscapeTheProducer() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			var host = new Host();
			var log = new RecordingLogger();
			using var core = new TestCore(host, log: log);
			var conn = core.Connect(new FakeTransport());
			var packet = new FailingPacket();

			// Packet writers run on the calling thread, but their errors belong to the connection boundary.
			Assert.Null(Record.Exception(() => conn.SendSinglePacket(packet)));
			Assert.Contains("packet preparation failed", await host.Closed.Task.WaitAsync(timeout.Token));
			Assert.Contains(log.Entries, entry => entry.Kind == LogKind.Error && entry.Display.Contains("packet preparation failed"));
			await conn.Completion.WaitAsync(timeout.Token);
			Assert.True(packet.IsDisposed);
		}

		/// <summary>A full console batch is written without waiting for the configured deadline.</summary>
		[Fact]
		public async Task WriterFlushesFullBatchBeforeItsDeadline() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
			using var core = new TestCore(new Host(),
				new ConnectionOptions { OutputBatchDelay = TimeSpan.FromSeconds(30) });
			var io = new FakeTransport();
			var conn = core.Connect(io);

			// A small first group must not force a full batch to wait for the long deadline.
			conn.SendSinglePacket(new MarkerPacket(1));
			conn.SendSinglePacket(new PaddingPacket(25 * 1024));
			Assert.Equal(25 * 1024 + 3, await io.FirstWriteLength.Task.WaitAsync(timeout.Token));
			conn.Close("test complete");
			await conn.Completion.WaitAsync(timeout.Token);
		}

		/// <summary>Console-style batching joins prepared groups without changing their order.</summary>
		[Fact]
		public async Task WriterCoalescesQueuedGroups() {
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
			using var core = new TestCore(new Host(),
				new ConnectionOptions { OutputBatchDelay = TimeSpan.FromMilliseconds(50) });
			var io = new FakeTransport();
			var conn = core.Connect(io);
			try {
				conn.SendSinglePacket(new MarkerPacket(1));
				conn.SendSinglePacket(new MarkerPacket(2));
				await io.WaitForBytes(4, timeout.Token);
				Assert.Equal(4, await io.FirstWriteLength.Task.WaitAsync(timeout.Token));
				Assert.Equal(new byte[] { 0x55, 1, 0x55, 2 }, io.Bytes);
			} finally {
				conn.Close("test complete");
				await conn.Completion.WaitAsync(timeout.Token);
			}
		}

		private sealed class TestCore(IConnectionHost<TcpConnection<State>, State, IPEndPoint> host, ConnectionOptions options = null, ILogger log = null)
			: AsyncCore<TcpConnection<State>, State, IPEndPoint>(new Protocol(), host, log ?? new RecordingLogger(), options) {
			public bool Stopping { get { lock (this.LifecycleGate) return this.IsStopping; } }
			public TcpConnection<State> Connect(IDuplexTransport transport) {
				var conn = new TcpConnection<State>();
				conn.SetTransport(transport, new IPEndPoint(IPAddress.Loopback, 1));
				this.InitNewConnection(conn);
				return conn;
			}
		}

		public sealed class State : IConnectionState<TcpConnection<State>, State, IPEndPoint> {
			public IEncryption Encryption { get; init; }
			public ICompression Compression => null;
			public void On_Init(TcpConnection<State> conn) { }
			public void On_Close(string reason) { }
		}

		private sealed class Host(Func<State> create = null) : IConnectionHost<TcpConnection<State>, State, IPEndPoint> {
			public object SyncRoot { get; } = new();
			public TaskCompletionSource<byte> Value { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public TaskCompletionSource<string> Closed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public int CloseCount;
			public bool AttachedUnderGate;
			public bool DetachedUnderGate;
			public State CreateAndAttach(TcpConnection<State> connection) {
				AttachedUnderGate = Monitor.IsEntered(SyncRoot);
				return create == null ? new() : create();
			}
			public void Detach(State state, string reason) {
				DetachedUnderGate = Monitor.IsEntered(SyncRoot);
				Interlocked.Increment(ref CloseCount);
				Closed.TrySetResult(reason);
			}
			public void Dispatch(byte id, TcpConnection<State> connection, State state,
					IncomingPacket<TcpConnection<State>, State, IPEndPoint> packet) =>
				Value.TrySetResult(((MarkerInPacket) packet).Value);
		}

		private sealed class Protocol : IProtocol<TcpConnection<State>, State, IPEndPoint> {
			public IncomingPacket<TcpConnection<State>, State, IPEndPoint> GetPacketImplementation(byte id) =>
				id == 0x42 ? Pool<MarkerInPacket>.Acquire() : null;
		}

		public sealed class MarkerInPacket : IncomingPacket<TcpConnection<State>, State, IPEndPoint> {
			public byte Value { get; private set; }
			protected override ReadPacketResult Read() {
				if (LengthIn < 1) return ReadPacketResult.NeedMoreData;
				Value = DecodeByte();
				return ReadPacketResult.Success;
			}
			protected internal override void Handle(TcpConnection<State> conn, State state) => throw new NotSupportedException();
		}

		private sealed class MarkerPacket(byte value) : OutgoingPacket {
			public int Writes { get; private set; }
			public override byte Id => 0x55;
			protected override void Write() {
				Writes++;
				EncodeByte(value);
			}
		}

		private sealed class FailingPacket : OutgoingPacket {
			public override byte Id => 0x55;
			protected override void Write() => throw new InvalidOperationException("packet preparation failed");
		}

		private sealed class PaddingPacket(int length) : OutgoingPacket {
			public override byte Id => 0x56;
			protected override void Write() => EncodeZeros(length);
		}

		private sealed class Cipher(byte key) : IEncryption {
			private int position;
			public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public EncryptionInitResult Init(byte[] input, int offset, int length, out int used) {
				used = 1;
				Ready.TrySetResult();
				return EncryptionInitResult.SuccessUseEncryption;
			}
			public int Encrypt(byte[] input, int offsetIn, byte[] output, int offsetOut, int length) {
				for (int i = 0; i < length; i++) output[offsetOut + i] = (byte) (input[offsetIn + i] ^ (key + position++));
				return length;
			}
			public int Decrypt(byte[] input, int offsetIn, byte[] output, int offsetOut, int length) {
				Array.Copy(input, offsetIn, output, offsetOut, length);
				return length;
			}
		}

		private sealed class BlockingCipher(bool blockInit, EncryptionInitResult result = EncryptionInitResult.SuccessUseEncryption) : IEncryption, IDisposable {
			private readonly ManualResetEventSlim release = new();
			public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public int EncryptCalls;
			public void Release() => release.Set();
			public void Dispose() => release.Dispose();

			/// <summary>Optionally pauses initialization before publishing an encrypted mode.</summary>
			public EncryptionInitResult Init(byte[] input, int offset, int length, out int used) {
				if (blockInit) Wait();
				used = 1;
				return result;
			}

			public int Encrypt(byte[] input, int offsetIn, byte[] output, int offsetOut, int length) {
				Interlocked.Increment(ref EncryptCalls);
				Array.Copy(input, offsetIn, output, offsetOut, length);
				return length;
			}

			public int Decrypt(byte[] input, int offsetIn, byte[] output, int offsetOut, int length) {
				if (!blockInit) Wait();
				Array.Copy(input, offsetIn, output, offsetOut, length);
				return length;
			}

			private void Wait() {
				Entered.TrySetResult();
				if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Cipher not released");
			}
		}

		private sealed class FakeTransport(bool blockWrites = false, bool failWrites = false, Action onDispose = null) : IDuplexTransport {
			private readonly Channel<byte[]> input = Channel.CreateUnbounded<byte[]>();
			private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
			private readonly List<byte> bytes = new();
			public TaskCompletionSource WriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public TaskCompletionSource<int> FirstWriteLength { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public TaskCompletionSource ReadStopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public TaskCompletionSource WriteStopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public TaskCompletionSource Disposal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
			public bool Disposed { get; private set; }
			public bool IsConnected => !Disposed;
			public byte[] Bytes { get { lock (bytes) return bytes.ToArray(); } }
			public void Feed(byte[] chunk) => input.Writer.TryWrite(chunk);
			public void ReleaseWrites() => release.TrySetResult();

			/// <summary>Reads one fed chunk with cancellation and signals when the pending read exits.</summary>
			public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken) {
				try {
					// Expose the pending read before waiting for input or cancellation.
					ReadStarted.TrySetResult();
					byte[] chunk = await input.Reader.ReadAsync(cancellationToken);
					chunk.CopyTo(buffer);
					return chunk.Length;
				} finally {
					// Completion covers both delivered input and interrupted reads.
					ReadStopped.TrySetResult();
				}
			}

			/// <summary>Writes one byte per call, optionally blocking or failing, and signals write completion.</summary>
			public async ValueTask<int> WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken) {
				// Record the offered batch before an optional cancellable stall.
				FirstWriteLength.TrySetResult(buffer.Length);
				WriteStarted.TrySetResult();
				try {
					if (blockWrites) await release.Task.WaitAsync(cancellationToken);
					if (failWrites) throw new IOException("write failed");
					// Force the connection to finish partial writes before advancing its queue.
					lock (bytes) bytes.Add(buffer.Span[0]);
					return 1;
				} finally {
					// Signal every exit, including simulated failure and cancellation.
					WriteStopped.TrySetResult();
				}
			}

			public async Task WaitForBytes(int count, CancellationToken cancellationToken) {
				while (Bytes.Length < count) await Task.Delay(1, cancellationToken);
			}

			public void Dispose() {
				onDispose?.Invoke();
				Disposed = true;
				Disposal.TrySetResult();
			}
		}
	}
}
