using System;
using System.Net;
using System.Text;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Networking;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Networking {
	[Collection(EngineCollection.Name)]
	public sealed class GameClientsTests {
		/// <summary>Broadcast owns packet disposal even when visibility selects nobody.</summary>
		[Fact]
		public void BroadcastWithNoRecipientsReleasesItsPacket() {
			var packet = new MarkerPacket();
			GameClients.Broadcast(packet, []);
			Assert.True(packet.IsDisposed);
		}

		/// <summary>Session and gameplay packet helpers work with a non-TCP sender and retain the client's language.</summary>
		[Fact]
		public void GameplaySendsThroughSessionSender() {
			var sender = new Sender();
			var state = new GameState(Language.Czech, sender, new IPEndPoint(IPAddress.Loopback, 1), new RecordingLogger());
			state.ClientLanguage = "cze";
			var text = new ClientTextConfiguration();
			var features = new ClientFeaturesConfiguration();
			ConfigurationRegistry.Register(typeof(ClientTextConfiguration), text);
			ConfigurationRegistry.Register(typeof(ClientFeaturesConfiguration), features);
			try {
				// A denial uses the session's language even though the sender has no state.
				new DenyResult_StringSysMessage("denied").SendDenyMessage(null, state, sender);
				Assert.Equal(0xae, sender.Bytes[0]);
				Assert.Equal("cze", Encoding.ASCII.GetString(sender.Bytes, 14, 3));

				// Both individual gameplay packets and cached packet groups use the same sender.
				PacketSequences.SendRemoveFromView(state.Sender, 0x12345678);
				Assert.Equal(new byte[] { 0x1d, 0x12, 0x34, 0x56, 0x78 }, sender.Bytes);
				PreparedPacketGroups.SendWarMode(state.Sender, true);
				Assert.Equal(new byte[] { 0x72, 1, 0, 32, 0 }, sender.Bytes);
			} finally {
				ConfigurationRegistry.Unregister(typeof(ClientFeaturesConfiguration), features);
				ConfigurationRegistry.Unregister(typeof(ClientTextConfiguration), text);
			}
		}

		/// <summary>Broadcast sends through interchangeable senders and releases its builder after all recipients.</summary>
		[Fact]
		public void BroadcastUsesGameFacingSenders() {
			var first = new Sender();
			var second = new Sender();
			var packet = new MarkerPacket();
			GameClients.Broadcast(packet, [first, second]);
			Assert.Equal(new byte[] { 0x55, 1 }, first.Bytes);
			Assert.Equal(first.Bytes, second.Bytes);
			Assert.True(packet.IsDisposed);
		}

		private sealed class MarkerPacket : OutgoingPacket {
			public override byte Id => 0x55;
			protected override void Write() => EncodeByte(1);
		}

		private sealed class Sender : IConnectionSender {
			public byte[] Bytes { get; private set; }
			public void SendPacketGroup(PacketGroup group) => this.Bytes = group.Prepare(null).Bytes.ToArray();
			public void SendSinglePacket(OutgoingPacket packet) {
				using var group = PacketGroup.Create();
				group.AddPacket(packet);
				this.SendPacketGroup(group);
			}
			public void Close(string reason) => throw new NotSupportedException();
			public void CloseAfterPendingSends(string reason) => throw new NotSupportedException();
		}
	}
}
