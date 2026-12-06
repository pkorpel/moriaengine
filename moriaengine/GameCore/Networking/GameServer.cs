using System.Collections.Generic;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Orchestration;

namespace SteamEngine.Networking {
	/// <summary>Forwards static callers to the client service without owning session state.</summary>
	public static class GameServer {
		public static ReadOnlyCollectionWrapper<GameState> AllClients => Service<IGameClients>.I.AllClients;
		public static IEnumerable<AbstractCharacter> GetAllPlayers() => Service<IGameClients>.I.GetAllPlayers();
		public static void SendToClientsWhoCanSee(Thing thing, OutgoingPacket packet) =>
			Service<IGameClients>.I.SendToClientsWhoCanSee(thing, packet);
		public static void SendToClientsWhoCanSee(AbstractCharacter character, OutgoingPacket packet) =>
			Service<IGameClients>.I.SendToClientsWhoCanSee(character, packet);
		public static void SendToClientsWhoCanSee(AbstractItem item, OutgoingPacket packet) =>
			Service<IGameClients>.I.SendToClientsWhoCanSee(item, packet);
		public static void SendToClientsInRange(IPoint4D point, int range, OutgoingPacket packet) =>
			Service<IGameClients>.I.SendToClientsInRange(point, range, packet);
	}
}
