using System;
using System.Net;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.TCP;

namespace SteamEngine.Networking {
	/// <summary>Checks the session's login state before handing a decoded packet to the game.</summary>
	internal sealed class GamePacketDispatcher : ConnectionHost<TcpConnection<GameState>, GameState, IPEndPoint> {
		internal GamePacketDispatcher(object gate) : base(gate) { }
		internal GamePacketDispatcher(object gate, Func<GameState> createState) : base(gate, createState) { }

		/// <summary>Runs a packet handler only if its ID is allowed at this stage of character login.</summary>
		public override void Dispatch(byte id, TcpConnection<GameState> connection, GameState state,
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
				base.Dispatch(id, connection, state, packet);
			} else {
				Logger.WriteDebug("Discarding packet 0x" + id.ToString("x") + " (" + packet.GetType().Name + ")");
			}
		}
	}
}
