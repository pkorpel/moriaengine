using System.Net;
using SteamEngine.Communication;
using SteamEngine.Communication.TCP;
using SteamEngine.Orchestration;

namespace SteamEngine.Networking {
	/// <summary>Supplies the synchronization gate used by game dispatch and session lifecycle.</summary>
	internal sealed record GameHostGate(object SyncRoot);

	/// <summary>Composes game session state and dispatch for the transport listener.</summary>
	internal sealed class GameConnectionHostService : ICoreService, IConnectionHost<TcpConnection<GameState>, GameState, IPEndPoint> {
		private readonly GamePacketDispatcher dispatcher;

		/// <summary>Creates the dispatcher with explicit session dependencies and the game's synchronization gate.</summary>
		public GameConnectionHostService(GameHostGate gate, IGameClients clients, ClientTextConfiguration text) {
			this.dispatcher = new GamePacketDispatcher(gate.SyncRoot, () => new GameState(text.defaultLanguage, clients));
		}

		public void Init() { }
		public object SyncRoot => this.dispatcher.SyncRoot;
		public GameState CreateState() => this.dispatcher.CreateState();
		public void Attach(TcpConnection<GameState> connection, GameState state) =>
			state.Attach(new TcpGameSessionSender(connection));
		public void Detach(GameState state, string reason) => this.dispatcher.Detach(state, reason);
		public void Dispatch(byte id, TcpConnection<GameState> connection, GameState state,
				IncomingPacket<TcpConnection<GameState>, GameState, IPEndPoint> packet) =>
			this.dispatcher.Dispatch(id, connection, state, packet);
	}
}
