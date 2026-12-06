using System.Collections.Generic;
using SteamEngine.AuxiliaryServer.ConsoleServer;
using SteamEngine.Common;

namespace SteamEngine.AuxiliaryServer {

	public sealed class GameServersManager {
		private readonly AuxiliaryServerHost host;

		internal GameServersManager(AuxiliaryServerHost host) => this.host = host;
		Dictionary<GameServer, LinkedList<ConsoleClient>> consoles =
			new Dictionary<GameServer, LinkedList<ConsoleClient>>();
		Dictionary<ConsoleClient, LinkedList<GameServer>> gameServers =
			new Dictionary<ConsoleClient, LinkedList<GameServer>>();



		SortedList<int, GameServer> gameServersByIniID = new SortedList<int, GameServer>();
		SortedList<GameUid, GameServer> gameServersByUid = new SortedList<GameUid, GameServer>();


		public ICollection<GameServer> AllRunningGameServers {
			get {
				return gameServersByUid.Values;
			}
		}

		public ICollection<GameServer> AllIdentifiedGameServers {
			get {
				return gameServersByIniID.Values;
			}
		}

		public GameServer GetInstanceByIniID(int iniID) {
			GameServer gsc;
			gameServersByIniID.TryGetValue(iniID, out gsc);
			return gsc;
		}

		public GameServer GetInstanceByUid(GameUid uid) {
			GameServer gsc;
			gameServersByUid.TryGetValue(uid, out gsc);
			return gsc;
		}

		internal void AddGameServer(GameServer gameServer) {
			gameServersByUid[gameServer.ServerUid] = gameServer;
			if (gameServer.Setup != null) {
				gameServersByIniID[gameServer.Setup.IniID] = gameServer;
			}
		}

		#region logged in state tracking
		internal void AddLoggedIn(ConsoleClient console, GameServer gameServer) {
			LinkedList<ConsoleClient> consoleList;
			if (!consoles.TryGetValue(gameServer, out consoleList)) {
				consoleList = new LinkedList<ConsoleClient>();
				consoles.Add(gameServer, consoleList);
			}
			if (!consoleList.Contains(console)) {
				consoleList.AddFirst(console);
			}

			LinkedList<GameServer> gameServerList;
			if (!gameServers.TryGetValue(console, out gameServerList)) {
				gameServerList = new LinkedList<GameServer>();
				gameServers.Add(console, gameServerList);
			}
			if (!gameServerList.Contains(gameServer)) {
				gameServerList.AddFirst(gameServer);
			}
		}

		internal void RemoveConsole(ConsoleClient console) {
			LinkedList<GameServer> gameServerList;
			if (gameServers.TryGetValue(console, out gameServerList)) {
				foreach (GameServer gameServer in gameServerList) {
					consoles[gameServer].Remove(console);
				}

				gameServers.Remove(console);
			}
		}

		internal void RemoveGameServer(GameServer gameServer) {
			LinkedList<ConsoleClient> consoleList;
			if (consoles.TryGetValue(gameServer, out consoleList)) {
				foreach (ConsoleClient console in consoleList) {
					gameServers[console].Remove(gameServer);
				}

				consoles.Remove(gameServer);
			}

			//not just logged in ones, because all consoles see gameservers at startup
			foreach (ConsoleClient console in this.host.Consoles.AllConsoles) {
				console.CloseCmdWindow(gameServer.ServerUid);
			}

			if (gameServer.Setup != null) {
				gameServersByIniID.Remove(gameServer.Setup.IniID);
			}
			gameServersByUid.Remove(gameServer.ServerUid);


			if (AllIdentifiedGameServers.Count == 0) { //it was the last server, we kick nonlogged consoles
				List<ConsoleClient> toKick = new List<ConsoleClient>();
				foreach (ConsoleClient console in this.host.Consoles.AllConsoles) {
					if (!console.IsLoggedInAux) {
						toKick.Add(console);
					}
				}
				foreach (ConsoleClient console in toKick) {
					console.Conn.Close("Failed to identify");
				}
			}
		}

		public bool IsLoggedIn(ConsoleClient console, GameServer gameServer) {
			LinkedList<ConsoleClient> consoleList;
			if (consoles.TryGetValue(gameServer, out consoleList)) {
				return consoleList.Contains(console);
			}
			return false;
		}

		public IEnumerable<ConsoleClient> AllConsolesIn(GameServer gameServer) {
			LinkedList<ConsoleClient> consoleList;
			if (consoles.TryGetValue(gameServer, out consoleList)) {
				return consoleList;
			}
			return EmptyReadOnlyGenericCollection<ConsoleClient>.instance;
		}

		public ICollection<GameServer> AllServersWhereLoggedIn(ConsoleClient console) {
			LinkedList<GameServer> serversList;
			if (gameServers.TryGetValue(console, out serversList)) {
				return serversList;
			}
			return EmptyReadOnlyGenericCollection<GameServer>.instance;
		}
		#endregion logged in state tracking

	}
}
