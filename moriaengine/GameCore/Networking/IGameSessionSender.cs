using System.Net;
using SteamEngine.Communication;
using SteamEngine.Communication.TCP;

namespace SteamEngine.Networking {
	/// <summary>Game-facing operations on one connected client session.</summary>
	public interface IGameSessionSender {
		IPEndPoint EndPoint { get; }
		void SendPacketGroup(PacketGroup group);
		void SendSinglePacket(OutgoingPacket packet);
		void Close(string reason);
	}

	/// <summary>Adapts the TCP session to the game-facing sender contract.</summary>
	internal sealed class TcpGameSessionSender(TcpConnection<GameState> connection) : IGameSessionSender {
		internal TcpConnection<GameState> Connection => connection;
		public IPEndPoint EndPoint => connection.EndPoint;
		public void SendPacketGroup(PacketGroup group) => connection.SendPacketGroup(group);
		public void SendSinglePacket(OutgoingPacket packet) => connection.SendSinglePacket(packet);
		public void Close(string reason) => connection.Close(reason);
	}
}
