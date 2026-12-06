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
using System.Collections.Generic;
using SteamEngine.Common;

namespace SteamEngine.Communication {
	/// <summary>Builds a set of packets, then supplies immutable wire bytes for each compression profile.</summary>
	public sealed class PacketGroup : IDisposable {
		private readonly object gate = new();
		private readonly List<OutgoingPacket> packets = new();
		private PreparedPacketGroup uncompressed;
		private Dictionary<ICompression, PreparedPacketGroup> compressed;
		private bool disposed;

		private PacketGroup() { }

		/// <summary>Transfers ownership of a packet to the group before its first send.</summary>
		public void AddPacket(OutgoingPacket packet) {
			lock (this.gate) {
				this.CheckCanAdd();
				this.packets.Add(packet);
			}
		}

		/// <summary>Adds and returns a pooled packet for the caller to populate before the first send.</summary>
		public T AcquirePacket<T>() where T : OutgoingPacket, new() {
			lock (this.gate) {
				this.CheckCanAdd();
				T packet = Pool<T>.Acquire();
				this.packets.Add(packet);
				return packet;
			}
		}

		/// <summary>Rejects mutation after preparation or disposal.</summary>
		private void CheckCanAdd() {
			ObjectDisposedException.ThrowIf(this.disposed, this);
			if (this.uncompressed != null) throw new InvalidOperationException("The packet group has already been prepared.");
		}

		/// <summary>Serializes once per group and shares the same immutable output for each compression instance.</summary>
		internal PreparedPacketGroup Prepare(ICompression compression) {
			lock (this.gate) {
				ObjectDisposedException.ThrowIf(this.disposed, this);
				// Serialize on the producer before any writer sees the bytes or the packets return to the pool.
				this.uncompressed ??= this.Serialize();
				if (compression == null || this.uncompressed.Bytes.IsEmpty) return this.uncompressed;

				// A connection can reuse another recipient's wire bytes only if they use the same compression instance.
				this.compressed ??= new(ReferenceEqualityComparer.Instance);
				if (!this.compressed.TryGetValue(compression, out var payload)) {
					payload = this.uncompressed.Compress(compression);
					this.compressed.Add(compression, payload);
				}
				return payload;
			}
		}

		/// <summary>Copies serialized packets out of the scratch buffer and releases the packet objects.</summary>
		private PreparedPacketGroup Serialize() {
			try {
				// Only the returned exact-size array survives preparation; nothing queued points to pooled storage.
				using var buffer = Pool<Buffer>.Acquire();
				int length = 0;
				foreach (var packet in this.packets) {
					length += packet.Write(buffer.bytes, length);
				}
				return new PreparedPacketGroup(buffer.bytes.AsSpan(0, length).ToArray());
			} catch {
				this.disposed = true;
				throw;
			} finally {
				this.ReleasePackets();
			}
		}

		/// <summary>Releases the builder's packets and payloads; queued payloads remain valid.</summary>
		public void Dispose() {
			lock (this.gate) {
				if (this.disposed) return;
				this.disposed = true;
				this.ReleasePackets();
				this.uncompressed = null;
				this.compressed = null;
			}
		}

		/// <summary>Returns the builder's packet objects to their pools.</summary>
		private void ReleasePackets() {
			foreach (var packet in this.packets) {
				packet.Dispose();
			}
			this.packets.Clear();
		}

		public static PacketGroup CreateFreePG() => new();
		public static PacketGroup AcquireMultiUsePG() => new();
		public static PacketGroup AcquireSingleUsePG() => new();

		public bool IsEmpty {
			get {
				lock (this.gate) return this.uncompressed?.Bytes.IsEmpty ?? this.packets.Count == 0;
			}
		}
	}

	/// <summary>Owns non-pooled, read-only wire bytes shared by recipients until their sends finish.</summary>
	internal sealed class PreparedPacketGroup(byte[] bytes) {
		internal ReadOnlyMemory<byte> Bytes => bytes;

		/// <summary>
		/// Creates a separate wire encoding without modifying the source bytes.
		/// For example, the game's Huffman profile maps { 0x00 } to { 0x34 } including its frame terminator.
		/// </summary>
		internal PreparedPacketGroup Compress(ICompression compression) {
			using var buffer = Pool<Buffer>.Acquire();
			int length = compression.Compress(bytes, 0, buffer.bytes, 0, bytes.Length);
			return new PreparedPacketGroup(buffer.bytes.AsSpan(0, length).ToArray());
		}

		internal int Encrypt(IEncryption encryption, byte[] destination, int offset = 0) =>
			encryption.Encrypt(bytes, 0, destination, offset, bytes.Length);
	}
}
