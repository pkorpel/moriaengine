namespace SteamEngine.Communication {
	/// <summary>Sends packets and closes a connection.</summary>
	public interface IConnectionSender {
		void SendPacketGroup(PacketGroup group);
		void SendSinglePacket(OutgoingPacket packet);
		void Close(string reason);
	}
}
