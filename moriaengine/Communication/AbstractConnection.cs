/*
	This program is free software; you can redistribute it and/or modify
	it under the terms of the GNU General Public License as published by
	the Free Software Foundation; either version 2 of the License, or
	(at your option) any later version.

	This program is distributed in the hope that it will be useful,
	but WITHOUT ANY WARRANTY; without even the implied warranty of
	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
	GNU General Public License for more details.

	You should have received a copy of the GNU General Public License
	along with this program; if not, write to the Free Software
	Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA  02111-1307  USA
	Or visit http://www.gnu.org/copyleft/gpl.html
*/

using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using SteamEngine.Common;

namespace SteamEngine.Communication {
	public abstract class AbstractConnection<TConnection, TState, TEndPoint> : Disposable
		where TConnection : AbstractConnection<TConnection, TState, TEndPoint>, new()
		where TState : class, IConnectionState<TConnection, TState, TEndPoint> {

		private AsyncCore<TConnection, TState, TEndPoint> core;
		private IDuplexTransport transport;
		private CancellationTokenSource stop;
		private readonly object outgoingGate = new();
		private readonly Channel<PreparedPacketGroup> outgoing = Channel.CreateUnbounded<PreparedPacketGroup>(
			new UnboundedChannelOptions { SingleReader = true, AllowSynchronousContinuations = false });
		private long pendingBytes;
		private bool accepting = true;
		private bool readerStarted;
		private int closing;
		private string closeReason;
		private bool detached;
		internal bool IsClosing => Volatile.Read(ref this.closing) != 0;
		internal bool IsDraining => Volatile.Read(ref this.draining) != 0;
		public Task Completion { get; private set; } = Task.CompletedTask;

		protected Buffer receivingBuffer;
		private Buffer decryptBuffer;
		private Buffer decompressBuffer;

		protected int receivedDataLength;

		private int decompressedDataOffset;
		private int decompressedDataLength;
		private enum EncryptionMode { Pending, Plaintext, Encrypted }
		private int encryptionMode;
		private TaskCompletionSource encryptionInitialization;

		private TState state;

		/// <summary>Allocates the reader's pooled buffers for a single-use connection of the declared self type.</summary>
		public AbstractConnection() {
			if (this.GetType() != typeof(TConnection)) {
				throw new SEException("The type must be the same as the TConnection generic parameter");
			}

			this.receivingBuffer = Pool<Buffer>.Acquire();
			this.decryptBuffer = Pool<Buffer>.Acquire();
			this.decompressBuffer = Pool<Buffer>.Acquire();
		}

		public AsyncCore<TConnection, TState, TEndPoint> Core {
			get {
				return this.core;
			}
		}

		public TState State {
			get {
				return this.state;
			}
		}

		public sealed override void Dispose() {
			this.Close("Dispose() called");
		}

		/// <summary>Cancels I/O and abandons queued payloads. The reader releases its buffers on exit.</summary>
		protected override void On_DisposeManagedResources() {
			// Complete admission before cancellation wakes either pump.
			lock (this.outgoingGate) {
				this.accepting = false;
				this.outgoing.Writer.TryComplete();
			}
			this.stop?.Cancel();
			// Before startup there is no reader finally block to return its buffers.
			if (!this.readerStarted) {
				this.ReleaseReceiveBuffers();
				this.stop?.Dispose();
			}
			base.On_DisposeManagedResources();
		}

		/// <summary>Closes the underlying transport, interrupting any outstanding I/O.</summary>
		protected override void On_DisposeUnmanagedResources() {
			this.transport?.Dispose();
			base.On_DisposeUnmanagedResources();
		}

		/// <summary>Detaches once under the host gate, then releases transport resources outside it.</summary>
		public void Close(string reason) {
			var owner = this.core;
			bool started = false;
			try {
				if (owner != null) {
					lock (owner.host.SyncRoot) {
						if (Interlocked.Exchange(ref this.closing, 1) != 0) return;
						started = true;
						this.closeReason = reason;
						if (this.state != null && !this.detached) {
							this.detached = true;
							owner.host.Detach(this.state, reason);
						}
					}
				} else {
					if (Interlocked.Exchange(ref this.closing, 1) != 0) return;
					started = true;
				}
			} finally {
				if (started) {
					// A failing callback must not leave the transport or owner registry alive.
					owner?.RemoveConnection((TConnection) this);
					base.Dispose();
				}
			}
		}

		/// <summary>Returns receive buffers only after the reader has stopped using them.</summary>
		private void ReleaseReceiveBuffers() {
			this.receivingBuffer?.Dispose();
			this.decryptBuffer?.Dispose();
			this.decompressBuffer?.Dispose();
			this.receivingBuffer = this.decryptBuffer = this.decompressBuffer = null;
		}

		public abstract bool IsConnected { get; }

		public abstract TEndPoint EndPoint { get; }


		/// <summary>Installs the connected duplex byte stream before the host attaches the session.</summary>
		internal void SetTransport(IDuplexTransport transport) {
			this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
		}

		protected IDuplexTransport Transport => this.transport;

		/// <summary>Initializes transport state before the owner publishes the connection.</summary>
		internal void Prepare(AsyncCore<TConnection, TState, TEndPoint> core) {
			this.core = core;
			this.stop = new CancellationTokenSource();
			this.PrepareTransport();
		}

		/// <summary>Initializes transport-specific state before host attachment.</summary>
		protected virtual void PrepareTransport() { }

		/// <summary>Attaches state under the host gate, then starts the independent I/O pumps.</summary>
		internal void Init() {
			lock (this.core.host.SyncRoot) {
				if (this.IsClosing) return;
				this.state = this.core.host.CreateAndAttach((TConnection) this);
				// A host may synchronously close the owner before it returns the attached state.
				if (this.state != null && this.IsClosing && !this.detached) {
					this.detached = true;
					this.core.host.Detach(this.state, this.closeReason);
				}
			}
			if (this.state == null) {
				this.Close("Connection refused");
				return;
			}
			// A concurrent close either prevents startup or finds a started reader to release buffers.
			lock (this) {
				if (this.IsClosing || this.IsDisposed) return;
				this.readerStarted = true;
				var reader = Task.Run(this.ReadPump);
				var writer = Task.Run(this.WritePump);
				this.Completion = this.CompletePumps(reader, writer);
			}
		}

		/// <summary>Observes both pumps and releases their shared cancellation source after they exit.</summary>
		private async Task CompletePumps(Task reader, Task writer) {
			try {
				await Task.WhenAll(reader, writer).ConfigureAwait(false);
			} catch (Exception e) {
				this.core.Log.WriteError("Connection pump shutdown failed", e);
			} finally {
				// Neither pump may still reference the shared cancellation source.
				this.stop.Dispose();
			}
		}

		/// <summary>Reads and frames bytes until EOF, cancellation, or failure.</summary>
		private async Task ReadPump() {
			try {
				// Retain the unread prefix across fragmented handshake reads.
				while (!this.stop.IsCancellationRequested) {
					int offset = this.receivedDataLength;
					int length = await this.transport.ReadAsync(this.receivingBuffer.bytes.AsMemory(offset), this.stop.Token).ConfigureAwait(false);
					if (length == 0) {
						// EOF belongs to the same teardown boundary as explicit local close.
						this.Close("Connection lost");
						break;
					}
					if (!this.stop.IsCancellationRequested) this.ProcessReceievedData(length);
				}
			} catch (OperationCanceledException) when (this.stop.IsCancellationRequested) {
			} catch (Exception e) {
				// Local close already accounts for the disposed/cancelled transport.
				if (Volatile.Read(ref this.closing) == 0) {
					this.LogPumpFailure(e);
					this.Close(e.Message);
				}
			} finally {
				try {
					if (Volatile.Read(ref this.closing) == 0) this.Close("Connection cancelled");
				} finally {
					// Only the reader can prove outstanding decode operations have released these buffers.
					this.ReleaseReceiveBuffers();
				}
			}
		}

		/// <summary>Distinguishes expected transport loss from a codec or pump programming failure.</summary>
		private void LogPumpFailure(Exception error) {
			if (error is IOException or SocketException or ObjectDisposedException) {
				this.core.Log.WriteDebug(error);
			} else {
				this.core.Log.WriteError("Connection pump failed", error);
			}
		}

		#region Receiving data
		protected void ProcessReceievedData(int length) {
			//ss.receievedDataLength += newBytesLength;
			byte[] bytes = this.receivingBuffer.bytes;
			length += this.receivedDataLength;
			int offset = 0;

			if (Volatile.Read(ref this.encryptionMode) == (int) EncryptionMode.Pending && this.State.Encryption != null) {
				// Raw, pre-decryption dump of the very first bytes on a new connection - the
				// only way to see exactly what a real client sent on the wire, since everything
				// after this point is either plaintext-by-design (no-encryption fast path) or
				// deliberately unreadable ciphertext.
				this.core.Log.WriteDebug(this.State + " raw bytes before first decryption attempt:");
				CommunicationUtils.OutputPacketLog(this.core.Log, bytes, offset, length);
			}

			bool decrypted = this.ProcessDecryption(ref length, ref bytes, ref offset);
			if (decrypted) {
				ICompression compression = this.State.Compression;
				if (compression != null) {
					length = compression.Decompress(bytes, offset, this.decompressBuffer.bytes,
						this.decompressedDataOffset + this.decompressedDataLength, length);
				} else {
					System.Buffer.BlockCopy(bytes, offset, this.decompressBuffer.bytes,
						this.decompressedDataOffset + this.decompressedDataLength, length);
				}

				bytes = this.decompressBuffer.bytes;
				offset = this.decompressedDataOffset;
				length += this.decompressedDataLength;


				//read all posible packets outa those data
				bool loop = true;
				while (loop && (length > 0)) {
					byte id = bytes[offset];
					using var packet = this.core.protocol.GetPacketImplementation(id);
					length--;
					offset++;

					int read;
					ReadPacketResult result;
					if (packet != null) {
						result = packet.Read(this.core.Log, bytes, offset, length, out read);
					} else {
						result = ReadPacketResult.DiscardAll;
						read = 0;
						this.core.Log.WriteDebug("Unknown packet 0x" + id.ToString("x"));

						CommunicationUtils.OutputPacketLog(this.core.Log, bytes, offset, length);
					}

					string packetLabel = "0x" + id.ToString("x") +
						(packet == null ? "" : " (" + packet.GetType().Name + ")");

					switch (result) {
						case ReadPacketResult.NeedMoreData:
							length++;
							offset--;
							loop = false;
							break;
						case ReadPacketResult.Success:
							this.core.HandlePacket(id, (TConnection) this, this.state, packet);
							// A handler may close this connection while the reader is processing its buffer.
							if (Volatile.Read(ref this.closing) != 0) return;
							goto default;
						case ReadPacketResult.DiscardAll:
							this.core.Log.WriteDebug("Discarding packet " + packetLabel + " (and all following)");
							read = length;
							goto default;
						case ReadPacketResult.DiscardSingle:
							this.core.Log.WriteDebug("Discarding packet " + packetLabel);
							goto default;
						default:
							Sanity.IfTrueThrow(read < 0, "read bytes can't be negative!");
							if (read > 0) {
								offset += read;
								length -= read;
							}
							break;
					}
				}

				this.decompressedDataOffset = offset;
				this.decompressedDataLength = length;

				RecycleBufferIfNeeded(bytes, ref this.decompressedDataOffset, ref this.decompressedDataLength);
			} //else init failed with not enough data, we queue the data
		}

		private static void RecycleBufferIfNeeded(byte[] bytes, ref int offset, ref int length) {
			if (length > 0) {
				//if over half the buffer, we copy to the start
				if (offset > (Buffer.bufferLen / 2)) {
					System.Buffer.BlockCopy(bytes, offset, bytes, 0, length);
					offset = 0;
				} else if ((offset + length) == Buffer.bufferLen) {
					throw new SEException("Incoming data buffer full. This is bad.");
				}
			} else {//we read exactly what we had, perfect.
				offset = 0;
				length = 0;
			}
		}

		/// <summary>Negotiates encryption on the reader and decrypts received bytes when enabled.</summary>
		private bool ProcessDecryption(ref int length, ref byte[] bytes, ref int offset) {
			IEncryption encryption = this.State.Encryption;
			if (encryption == null) return true;

			var mode = (EncryptionMode) Volatile.Read(ref this.encryptionMode);
			if (mode == EncryptionMode.Pending) {
				// A writer arriving during Init waits for this attempt, including an incomplete handshake.
				var initializing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
				Volatile.Write(ref this.encryptionInitialization, initializing);
				try {
					EncryptionInitResult result = encryption.Init(bytes, offset, length, out int read);
					switch (result) {
						case EncryptionInitResult.SuccessUseEncryption:
							this.core.Log.WriteDebug(this.State + " using " + encryption);
							mode = EncryptionMode.Encrypted;
							break;
						case EncryptionInitResult.SuccessNoEncryption:
							this.core.Log.WriteDebug(this.State + " using no encryption");
							mode = EncryptionMode.Plaintext;
							break;
						case EncryptionInitResult.InvalidData:
							throw new SEException("Encryption not recognised");
						case EncryptionInitResult.NotEnoughData:
							this.receivedDataLength = length;
							return false;
						default:
							throw new SEException("Unexpected encryption initialization result: " + result);
					}
					offset += read;
					length -= read;
					this.receivedDataLength = 0;
					// Publish the cipher's initialized state and selected mode together.
					Volatile.Write(ref this.encryptionMode, (int) mode);
				} finally {
					initializing.TrySetResult();
					Volatile.Write(ref this.encryptionInitialization, null);
				}
			}

			if (mode == EncryptionMode.Encrypted) {
				length = encryption.Decrypt(bytes, offset, this.decryptBuffer.bytes, 0, length);
				bytes = this.decryptBuffer.bytes;
				offset = 0;
			}
			return true;
		}
		#endregion Receiving data

		#region Sending data

		/// <summary>Prepares immutable wire bytes and queues them without waiting for a slow transport.</summary>
		public void SendPacketGroup(PacketGroup group) {
			this.ThrowIfDisposed();
			PreparedPacketGroup payload;
			try {
				// Preparation belongs to the session failure boundary even though it runs on the producer.
				payload = group.Prepare(this.state.Compression);
			} catch (Exception error) {
				this.core.Log.WriteError("Exception preparing outgoing packets", error);
				this.CloseAsynchronously(error.Message);
				return;
			}
			if (payload.Bytes.IsEmpty) {
				this.core.Log.WriteWarning("Sending an empty PacketGroup? Ignoring.");
				return;
			}
			bool overflow = false;
			lock (this.outgoingGate) {
				if (!this.accepting) return;
				if (this.pendingBytes + PendingCost(payload) > this.core.Options.MaxPendingBytes) {
					this.accepting = false;
					overflow = true;
				} else {
					this.pendingBytes += PendingCost(payload);
					this.outgoing.Writer.TryWrite(payload);
				}
			}
			// Detach outside the producer's game-lock call stack and preserve queued ordering until close.
			if (overflow) this.CloseAsynchronously("Outgoing queue exceeded " + this.core.Options.MaxPendingBytes + " bytes");
		}

		/// <summary>Closes outside the producer's lock stack and observes any host teardown failure.</summary>
		private void CloseAsynchronously(string reason) {
			System.Threading.ThreadPool.QueueUserWorkItem(_ => {
				try {
					this.Close(reason);
				} catch (Exception error) {
					this.core.Log.WriteError("Exception closing failed connection", error);
				}
			});
		}

		/// <summary>Queues one packet and releases its builder.</summary>
		public void SendSinglePacket(OutgoingPacket packet) {
			using var pg = PacketGroup.Create();
			pg.AddPacket(packet);
			this.SendPacketGroup(pg);
		}

		/// <summary>Stops accepting sends and closes after queued bytes have reached the transport.</summary>
		public void CloseAfterPendingSends(string reason) {
			CancellationToken cancellationToken;
			lock (this.outgoingGate) {
				if (!this.accepting) return;
				this.accepting = false;
				this.closeAfterSendReason = reason;
				Volatile.Write(ref this.draining, 1);
				cancellationToken = this.stop.Token;
				this.outgoing.Writer.TryComplete();
			}
			// Timeout teardown must not acquire the host gate while holding the outgoing gate.
			_ = this.EnforceDrainTimeout(cancellationToken);
		}

		/// <summary>Closes a connection whose queued output cannot drain within the configured timeout.</summary>
		private async Task EnforceDrainTimeout(CancellationToken cancellationToken) {
			try {
				await Task.Delay(this.core.Options.DrainTimeout, cancellationToken).ConfigureAwait(false);
				this.Close("Outgoing drain timed out");
			} catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) {
				// Normal close cancels the timeout.
			} catch (Exception error) {
				this.core.Log.WriteError("Exception closing timed-out connection", error);
			}
		}

		// Account for queue entries as well as payload bytes, including for one-byte packets.
		private static int PendingCost(PreparedPacketGroup payload) => payload.Bytes.Length + 64;

		private string closeAfterSendReason;
		private int draining;

		/// <summary>Encrypts and fully writes each prepared payload in queue order.</summary>
		private async Task WritePump() {
			try {
				while (await this.outgoing.Reader.WaitToReadAsync(this.stop.Token).ConfigureAwait(false)) {
					if (!this.outgoing.Reader.TryRead(out var payload)) continue;
					using var buffer = Pool<Buffer>.Acquire();
					int length = await this.PrepareSend(payload, buffer.bytes, 0).ConfigureAwait(false);
					long cost = PendingCost(payload);
					// A console batch flushes on size, deadline, or graceful channel completion, whichever comes first.
					if (this.core.Options.OutputBatchDelay > TimeSpan.Zero && length < Buffer.bufferLen / 2) {
						using var deadline = CancellationTokenSource.CreateLinkedTokenSource(this.stop.Token);
						deadline.CancelAfter(this.core.Options.OutputBatchDelay);
						try {
							while (length < Buffer.bufferLen / 2 &&
									await this.outgoing.Reader.WaitToReadAsync(deadline.Token).ConfigureAwait(false)) {
								if (!this.outgoing.Reader.TryPeek(out var next)) continue;
								if (next.Bytes.Length > Buffer.bufferLen - length) break;
								this.outgoing.Reader.TryRead(out next);
								length += await this.PrepareSend(next, buffer.bytes, length).ConfigureAwait(false);
								cost += PendingCost(next);
							}
						} catch (OperationCanceledException) when (!this.stop.IsCancellationRequested && deadline.IsCancellationRequested) {
							// Expiring the coalescing deadline flushes this batch; it does not cancel the connection.
						}
					}
					// A socket may accept only part of a payload; no later payload can overtake it.
					int offset = 0;
					while (offset < length) {
						int written = await this.transport.WriteAsync(buffer.bytes.AsMemory(offset, length - offset), this.stop.Token).ConfigureAwait(false);
						if (written <= 0 || written > length - offset) throw new SEException("Transport made no valid write progress");
						offset += written;
					}
					lock (this.outgoingGate) this.pendingBytes -= cost;
				}
				if (this.closeAfterSendReason != null) this.Close(this.closeAfterSendReason);
			} catch (OperationCanceledException) when (this.stop.IsCancellationRequested) {
			} catch (Exception e) {
				if (Volatile.Read(ref this.closing) == 0) {
					this.LogPumpFailure(e);
					this.Close(e.Message);
				}
			} finally {
				lock (this.outgoingGate) {
					this.accepting = false;
					this.outgoing.Writer.TryComplete();
					while (this.outgoing.Reader.TryRead(out _)) { }
					this.pendingBytes = 0;
				}
			}
		}

		/// <summary>Waits for an active initialization attempt, then prepares bytes for the negotiated mode.</summary>
		private async ValueTask<int> PrepareSend(PreparedPacketGroup payload, byte[] destination, int offset) {
			var encryption = this.state.Encryption;
			if (encryption != null) {
				var mode = (EncryptionMode) Volatile.Read(ref this.encryptionMode);
				if (mode == EncryptionMode.Pending) {
					var initializing = Volatile.Read(ref this.encryptionInitialization);
					if (initializing != null) await initializing.Task.WaitAsync(this.stop.Token).ConfigureAwait(false);
					mode = (EncryptionMode) Volatile.Read(ref this.encryptionMode);
				}
				if (mode == EncryptionMode.Pending) throw new SEException("Sending failed - encryption not initialised. Closing.");
				if (mode == EncryptionMode.Encrypted) return payload.Encrypt(encryption, destination, offset);
			}
			payload.Bytes.CopyTo(destination.AsMemory(offset));
			return payload.Bytes.Length;
		}

		#endregion Sending data
	}
}
