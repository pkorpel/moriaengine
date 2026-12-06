using System;
using System.Threading.Tasks;
using SteamEngine.Communication;
using Xunit;

namespace SteamEngine.Tests.Networking {
	public sealed class PacketGroupTests {
		/// <summary>Recipients with the same profile share bytes that outlive the builder and packet.</summary>
		[Fact]
		public async Task FanOutKeepsOnePreparedPayloadAfterBuilderDisposal() {
			using var group = PacketGroup.AcquireMultiUsePG();
			var packet = new CountingPacket();
			group.AddPacket(packet);
			var profile = new MarkerCompression(0x10);

			// Prepare from independent recipients and drop the builder's reference before either sends.
			var payloads = await Task.WhenAll(Task.Run(() => group.Prepare(profile)), Task.Run(() => group.Prepare(profile)));
			group.Dispose();

			Assert.Equal(1, packet.Writes);
			Assert.True(packet.IsDisposed);
			Assert.Same(payloads[0], payloads[1]);
			Assert.Equal(new byte[] { 0x11, 0x02 }, payloads[1].Bytes.ToArray());
		}

		/// <summary>A group can supply independent wire encodings without writing its packets again.</summary>
		[Fact]
		public void DifferentProfilesUseDifferentBytesFromTheSameSerialization() {
			using var group = PacketGroup.AcquireMultiUsePG();
			var packet = new CountingPacket();
			group.AddPacket(packet);

			var first = group.Prepare(new MarkerCompression(0x10));
			var second = group.Prepare(new MarkerCompression(0x20));
			var plain = group.Prepare(null);

			Assert.Equal(new byte[] { 0x11, 0x02 }, first.Bytes.ToArray());
			Assert.Equal(new byte[] { 0x21, 0x02 }, second.Bytes.ToArray());
			Assert.Equal(new byte[] { 0x01, 0x02 }, plain.Bytes.ToArray());
			Assert.Equal(1, packet.Writes);
		}

		private sealed class CountingPacket : OutgoingPacket {
			public int Writes { get; private set; }
			public override byte Id => 0x01;

			/// <summary>Writes a marker byte and counts the number of serializations.</summary>
			protected override void Write() {
				Writes++;
				EncodeByte(0x02);
			}
		}

		private sealed class MarkerCompression(byte marker) : ICompression {
			/// <summary>Copies the packet bytes, marking the first byte to distinguish wire profiles.</summary>
			public int Compress(byte[] input, int offsetIn, byte[] output, int offsetOut, int length) {
				Array.Copy(input, offsetIn, output, offsetOut, length);
				output[offsetOut] |= marker;
				return length;
			}

			public int Decompress(byte[] input, int offsetIn, byte[] output, int offsetOut, int length) =>
				throw new NotSupportedException();
		}
	}
}
