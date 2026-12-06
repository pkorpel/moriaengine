using System.Net;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.TCP;
using SteamEngine.Orchestration;

namespace SteamEngine.Networking {
	/// <summary>Supplies the synchronization gate used by game dispatch and session lifecycle.</summary>
	internal sealed record GameHostGate(object SyncRoot);

	/// <summary>A connection permission check for a remote IP address.</summary>
	public sealed class DenyClientAttachArgs(IPAddress address) : DenyTriggerArgs(DenyResultMessages.Allow, address) {
		public IPAddress Address => (IPAddress) this.Argv[1];
	}

	/// <summary>Creates game sessions and dispatches their packets under the game host gate.</summary>
	internal sealed class GameConnectionHostService(
			GameHostGate gate, IGameClients clients, ClientTextConfiguration text, ILogger log)
			: IConnectionHost<TcpConnection<GameState>, GameState, IPEndPoint>, ICoreService {
		public object SyncRoot => gate.SyncRoot;

		public void Init() { }

		/// <summary>Checks the remote address and creates an attached game session if it is allowed.</summary>
		public GameState CreateAndAttach(TcpConnection<GameState> connection) {
			// A refused address never creates or registers a game session.
			if (!Globals.Instance.Trigger_DenyClientAttach(connection.EndPoint.Address).Allow) return null;
			var state = new GameState(text.defaultLanguage, clients, new TcpGameSessionSender(connection), log);
			connection.AttachState(state);
			state.Attach();
			return state;
		}

		public void Detach(GameState state, string reason) => state.On_Close(reason);

		/// <summary>Runs a packet handler only if its ID is allowed at this stage of character login.</summary>
		public void Dispatch(byte id, TcpConnection<GameState> connection, GameState state,
				IncomingPacket<TcpConnection<GameState>, GameState, IPEndPoint> packet) {
			// The host gate covers both the authorization check and any state change in the handler.
			bool allowed = id switch {
				0x00 or 0x5d => state.IsLoggedIn, // Create or select a character.
				0x01 or 0xbd => true, // Disconnect or report client version.
				0x83 => state.IsLoggedIn && state.Character == null, // Delete a character.
				0x91 => !state.IsLoggedIn, // Log in to the game server.
				_ => state.IsLoggedIn && state.Character != null
			};
			if (allowed) {
				ConnectionHost<TcpConnection<GameState>, GameState, IPEndPoint>.DispatchPacket(id, connection, state, packet);
			} else {
				Logger.WriteDebug("Discarding packet 0x" + id.ToString("x") + " (" + packet.GetType().Name + ")");
			}
		}
	}
}
