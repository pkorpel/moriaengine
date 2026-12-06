using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.Communication;

namespace SteamEngine.Networking {
	/// <summary>Tracks game sessions and sends packets to the appropriate clients.</summary>
	public interface IGameClients {
		ReadOnlyCollectionWrapper<GameState> AllClients { get; }
		IEnumerable<AbstractCharacter> GetAllPlayers();
		void On_ClientInit(GameState state);
		void On_ClientClose(GameState state);
		void SendToClientsWhoCanSee(Thing thing, OutgoingPacket packet);
		void SendToClientsWhoCanSee(AbstractCharacter character, OutgoingPacket packet);
		void SendToClientsWhoCanSee(AbstractItem item, OutgoingPacket packet);
		void SendToClientsInRange(IPoint4D point, int range, OutgoingPacket packet);
		void BackupLinksToCharacters();
		void ReLinkCharacters();
		void RemoveBackupLinks();
	}
}
