using System;
using System.Net;
using SteamEngine.Communication;
using SteamEngine.Networking;
using Xunit;

namespace SteamEngine.Tests.Networking {
	public sealed class GameClientServiceTests {
		/// <summary>Broadcast owns packet disposal even when visibility selects nobody.</summary>
		[Fact]
		public void BroadcastWithNoRecipientsReleasesItsPacket() {
			var packet = new MarkerPacket();
			GameClientService.Broadcast(packet, []);
			Assert.True(packet.IsDisposed);
		}

		/// <summary>Broadcast sends through interchangeable senders and releases its builder after all recipients.</summary>
		[Fact]
		public void BroadcastUsesGameFacingSenders() {
			var first = new Sender();
			var second = new Sender();
			var packet = new MarkerPacket();
			GameClientService.Broadcast(packet, [first, second]);
			Assert.Equal(new byte[] { 0x55, 1 }, first.Bytes);
			Assert.Equal(first.Bytes, second.Bytes);
			Assert.True(packet.IsDisposed);
		}

		private sealed class MarkerPacket : OutgoingPacket {
			public override byte Id => 0x55;
			protected override void Write() => EncodeByte(1);
		}

		private sealed class Sender : IGameSessionSender {
			public IPEndPoint EndPoint => new(IPAddress.Loopback, 1);
			public byte[] Bytes { get; private set; }
			public void SendPacketGroup(PacketGroup group) => this.Bytes = group.Prepare(null).Bytes.ToArray();
			public void SendSinglePacket(OutgoingPacket packet) => throw new NotSupportedException();
			public void Close(string reason) => throw new NotSupportedException();
		}
	}
}
