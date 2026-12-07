using System;
using System.Net;
using System.Threading;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.TCP;
using SteamEngine.Orchestration;

namespace SteamEngine.Networking {
	/// <summary>Supplies the synchronization gate used by game dispatch and session lifecycle.</summary>
	internal sealed record GameServerGate(object SyncRoot);

	/// <summary>A connection permission check for a remote IP address.</summary>
	public sealed class DenyClientAttachArgs(IPAddress address) : DenyTriggerArgs(DenyResultMessages.Allow, address) {
		public IPAddress Address => (IPAddress) this.Argv[1];
	}

	/// <summary>Accepts game client connections while the world is running.</summary>
	internal interface IGameServer {
		/// <summary>The bound local endpoint, or null when not listening.</summary>
		IPEndPoint BoundEndpoint { get; }

		/// <summary>Binds the game port. A failed bind leaves nothing running and throws.</summary>
		void StartListening();

		/// <summary>Closes the listener and cancels its connections. Does nothing when not listening.</summary>
		void StopListening();
	}

	/// <summary>Process-lifetime owner of the game client transport.</summary>
	internal sealed class GameServer(GameListenerConfiguration settings, ILogger log,
			IProtocol<TcpConnection<GameState>, GameState, IPEndPoint> protocol,
			GameServerGate gate, IGameClients clients, ClientTextConfiguration text)
			: ICoreService, IGameServer, IConnectionHost<TcpConnection<GameState>, GameState, IPEndPoint>, IDisposable {
		private TcpServer<GameState> server;
		private CancellationTokenSource stop;

		public IPEndPoint BoundEndpoint => server?.BoundTo;
		public object SyncRoot => gate.SyncRoot;

		// Binding waits for the loaded world, so Main calls StartListening later.
		public void Init() { }

		/// <summary>Binds the configured port and creates a cancellation scope for its connections.</summary>
		public void StartListening() {
			if (server != null) {
				throw new InvalidOperationException("The game listener is already listening.");
			}

			// The listener token cancels all connections created during this run.
			stop = new CancellationTokenSource();
			server = new TcpServer<GameState>(protocol, this, stop.Token, log,
				new ConnectionOptions { MaxPendingBytes = settings.maxPendingBytes });
			try {
				server.Bind(new IPEndPoint(IPAddress.Any, settings.game));
			} catch {
				StopListening();
				throw;
			}
			log.WriteLine("Listening on port " + server.BoundTo.Port);
		}

		/// <summary>Stops accepting connections and cancels the connections from this listener run.</summary>
		public void StopListening() {
			if (server == null) {
				return;
			}

			IPEndPoint bound = server.BoundTo;
			server.Dispose();
			stop.Cancel();
			stop.Dispose();
			server = null;
			stop = null;
			if (bound != null) {
				log.WriteLine("Stopped listening on port " + bound.Port);
			}
		}

		public void Dispose() => StopListening();

		/// <summary>
		/// Creates a game session for an allowed address, or returns null to refuse the connection.
		/// The connection has no state yet, so this method must not send or close it.
		/// </summary>
		public GameState CreateAndAttach(TcpConnection<GameState> connection) {
			if (!Globals.Instance.Trigger_DenyClientAttach(connection.EndPoint.Address).Allow) return null;
			var state = new GameState(text.defaultLanguage, connection, connection.EndPoint, log);
			clients.On_ClientInit(state);
			log.WriteLine(LogStr.Ident(state.ToString()) + (" connected from " + connection.EndPoint));
			return state;
		}

		/// <summary>Unregisters a disconnected session and logs out its character and account.</summary>
		public void Detach(GameState state, string reason) {
			log.WriteLine(LogStr.Ident(state.ToString()) + LogStr.Warning(" closed: ") + reason);
			clients.On_ClientClose(state);
			state.On_Close(reason);
		}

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
				Globals.SetSrc(state.Character);
				ConnectionHost<TcpConnection<GameState>, GameState, IPEndPoint>.DispatchPacket(id, connection, state, packet, log);
			} else {
				log.WriteDebug("Discarding packet 0x" + id.ToString("x") + " (" + packet.GetType().Name + ")");
			}
		}
	}
}
