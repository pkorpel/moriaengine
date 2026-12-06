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
using SteamEngine.Common;

namespace SteamEngine.Communication {
	public abstract class AbstractConnection<TConnection, TState, TEndPoint> : Disposable
		where TConnection : AbstractConnection<TConnection, TState, TEndPoint>, new()
		where TState : IConnectionState<TConnection, TState, TEndPoint>, new() {

		private AsyncCore<TConnection, TState, TEndPoint> core;

		protected Buffer receivingBuffer;
		private Buffer decryptBuffer;
		private Buffer decompressBuffer;

		protected int receivedDataLength;

		private int decompressedDataOffset;
		private int decompressedDataLength;
		private bool encryptionInitialised;
		private bool useEncryption;

		private TState state;

		public AbstractConnection() {
			if (this.GetType() != typeof(TConnection)) {
				throw new SEException("The type must be the same as the TConnection generic parameter");
			}

			this.receivingBuffer = Pool<Buffer>.Acquire();
			this.decryptBuffer = Pool<Buffer>.Acquire();
			this.decompressBuffer = Pool<Buffer>.Acquire();
			this.useEncryption = true;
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

		/// <summary>Releases the buffers and core association owned by this connection.</summary>
		protected override void On_DisposeManagedResources() {
			this.receivingBuffer.Dispose();
			this.receivingBuffer = null;
			this.decryptBuffer.Dispose();
			this.decryptBuffer = null;
			this.decompressBuffer.Dispose();
			this.decompressBuffer = null;

			// A disposed connection no longer participates in packet handling.
			this.core = null;

			base.On_DisposeManagedResources();
		}

		/// <summary>Closes this connection and releases its session state and transport resources.</summary>
		public void Close(string reason) {
			while (true) {
				var owner = this.core;
				lock (owner?.LockObject ?? this) {
					lock (this) {
						if (this.IsDisposed) return;
						// Retry if disposal changed the lock owner before both locks were acquired.
						if (owner != this.core) continue;
						if (owner != null) this.state.On_Close(reason);
						base.Dispose();
						return;
					}
				}
			}
		}

		//public virtual void On_Close(string reason) {

		//}

		public abstract bool IsConnected { get; }

		public abstract TEndPoint EndPoint { get; }


		internal void Init(AsyncCore<TConnection, TState, TEndPoint> core) {
			lock (this) {
				this.core = core;
				this.On_Init();
			}
		}

		protected virtual void On_Init() {
			this.state = this.core.CreateState();
			this.state.On_Init((TConnection) this);
		}

		#region Receiving data
		protected void ProcessReceievedData(int length) {
			//ss.receievedDataLength += newBytesLength;
			byte[] bytes = this.receivingBuffer.bytes;
			length += this.receivedDataLength;
			int offset = 0;

			if (this.useEncryption && !this.encryptionInitialised && this.State.Encryption != null) {
				// Raw, pre-decryption dump of the very first bytes on a new connection - the
				// only way to see exactly what a real client sent on the wire, since everything
				// after this point is either plaintext-by-design (no-encryption fast path) or
				// deliberately unreadable ciphertext.
				Logger.WriteDebug(this.State + " raw bytes before first decryption attempt:");
				CommunicationUtils.OutputPacketLog(bytes, offset, length);
			}

			if (this.ProcessDecryption(ref length, ref bytes, ref offset)) {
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
					bool discardAfterReading;
					IncomingPacket<TConnection, TState, TEndPoint> packet = this.core.protocol.GetPacketImplementation(id, (TConnection) this, this.state, out discardAfterReading);
					length--;
					offset++;

					int read;
					ReadPacketResult result;
					if (packet != null) {
						result = packet.Read(bytes, offset, length, out read);
					} else {
						result = ReadPacketResult.DiscardAll;
						read = 0;
						Logger.WriteDebug("Unknown packet 0x" + id.ToString("x"));

						CommunicationUtils.OutputPacketLog(bytes, offset, length);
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
							if (discardAfterReading) {
								Logger.WriteDebug("Discarding packet " + packetLabel);
							} else {
								Logger.WriteDebug("Handling packet " + packetLabel);
								this.core.HandlePacket((TConnection) this, this.state, packet);
								// A handler may close this connection while the receive callback is processing its buffer.
								lock (this) {
									if (this.IsDisposed || this.core == null) return;
								}
							}
							goto default;
						case ReadPacketResult.DiscardAll:
							Logger.WriteDebug("Discarding packet " + packetLabel + " (and all following)");
							read = length;
							goto default;
						case ReadPacketResult.DiscardSingle:
							Logger.WriteDebug("Discarding packet " + packetLabel);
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

		private bool ProcessDecryption(ref int length, ref byte[] bytes, ref int offset) {
			if (this.useEncryption) {
				IEncryption encryption = this.State.Encryption;
				if (encryption != null) {
					if (!this.encryptionInitialised) {
						int read;
						EncryptionInitResult result = encryption.Init(bytes, offset, length, out read);
						switch (result) {
							case EncryptionInitResult.SuccessUseEncryption:
								Logger.WriteDebug(this.State + " using " + encryption);
								offset += read;
								length -= read;
								this.receivedDataLength = 0;
								this.encryptionInitialised = true;
								break;
							case EncryptionInitResult.SuccessNoEncryption:
								Logger.WriteDebug(this.State + " using no encryption");
								offset += read;
								length -= read;
								this.receivedDataLength = 0;
								this.useEncryption = false;
								break;
							case EncryptionInitResult.InvalidData:
								throw new SEException("Encryption not recognised");
							case EncryptionInitResult.NotEnoughData:
								this.receivedDataLength = length;
								return false;
						}
					}

					if (this.useEncryption) {
						length = encryption.Decrypt(bytes, offset, this.decryptBuffer.bytes, 0, length);
						bytes = this.decryptBuffer.bytes;
						offset = 0;
					}
				}
			}
			return true;
		}
		#endregion Receiving data

		#region Sending data

		/// <summary>Prepares the group's wire bytes for this recipient and queues the immutable payload.</summary>
		public void SendPacketGroup(PacketGroup group) {
			this.ThrowIfDisposed();
			PreparedPacketGroup payload;
			try {
				// Preparation belongs to the session failure boundary even though it runs on the producer.
				payload = group.Prepare(this.state.Compression);
			} catch (Exception error) {
				Logger.WriteError("Exception preparing outgoing packets", error);
				this.CloseAsynchronously(error.Message);
				return;
			}
			if (payload.Bytes.IsEmpty) {
				Logger.WriteWarning("Sending an empty PacketGroup? Ignoring.");
				return;
			}
			this.core.EnqueueOutgoing((TConnection) this, payload);
		}

		/// <summary>Closes outside the producer's lock stack and observes any host teardown failure.</summary>
		private void CloseAsynchronously(string reason) {
			System.Threading.ThreadPool.QueueUserWorkItem(_ => {
				try {
					this.Close(reason);
				} catch (Exception error) {
					Logger.WriteError("Exception closing failed connection", error);
				}
			});
		}

		/// <summary>Queues one packet and releases its builder.</summary>
		public void SendSinglePacket(OutgoingPacket packet) {
			using var pg = PacketGroup.AcquireSingleUsePG();
			pg.AddPacket(packet);
			this.SendPacketGroup(pg);
		}

		protected class BufferToSend {
			public Buffer buffer;
			public int offset, len;

			internal BufferToSend(Buffer buffer, int offset, int len) {
				this.buffer = buffer;
				this.offset = offset;
				this.len = len;
			}
		}

		/// <summary>Transforms prepared bytes for this connection and gives the transport ownership of the send buffer.</summary>
		internal Exception ProcessSending(PreparedPacketGroup payload) {
			Buffer sendBuffer = null;
			try {
				// Only the send buffer is mutable, so encryption cannot affect other recipients.
				int length = payload.Bytes.Length;
				sendBuffer = Pool<Buffer>.Acquire();
				var encryption = this.useEncryption ? this.state.Encryption : null;
				if (encryption != null) {
					if (!this.encryptionInitialised) throw new SEException("Sending failed - encryption not initialised. Closing.");
					length = payload.Encrypt(encryption, sendBuffer.bytes);
				} else {
					payload.Bytes.CopyTo(sendBuffer.bytes);
				}

				this.BeginSend(new BufferToSend(sendBuffer, 0, length));
				sendBuffer = null;
				return null;
			} catch (Exception e) {
				return e;
			} finally {
				sendBuffer?.Dispose();
			}
		}

		protected abstract void BeginSend(BufferToSend toSend);

		#endregion Sending data
	}
}