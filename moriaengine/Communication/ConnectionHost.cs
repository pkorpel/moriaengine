using System;
using SteamEngine.Common;

namespace SteamEngine.Communication {
	/// <summary>Supplies session state and consumes decoded packets independently of the transport.</summary>
	public interface IConnectionHost<TConnection, TState, TEndPoint>
		where TConnection : AbstractConnection<TConnection, TState, TEndPoint>, new()
		where TState : class, IConnectionState<TConnection, TState, TEndPoint> {

		// The host gate serializes callbacks into host state, not transport bookkeeping.
		object SyncRoot { get; }
		/// <summary>Creates a session for the connection, or returns null to refuse it.</summary>
		// The connection has no state until this returns; do not send or close it here.
		TState CreateAndAttach(TConnection connection);
		/// <summary>Consumes a decoded packet. Copy any values needed after this call returns.</summary>
		void Dispatch(byte id, TConnection connection, TState state, IncomingPacket<TConnection, TState, TEndPoint> packet);
		void Detach(TState state, string reason);
	}

	/// <summary>Creates sessions and dispatches a protocol to the normal state and packet handlers.</summary>
	public sealed class ConnectionHost<TConnection, TState, TEndPoint>(
			object syncRoot, Func<TState> createState, Action<TState, TConnection> attach, ILogger log)
		: IConnectionHost<TConnection, TState, TEndPoint>
		where TConnection : AbstractConnection<TConnection, TState, TEndPoint>, new()
		where TState : class, IConnectionState<TConnection, TState, TEndPoint> {

		private readonly Func<TState> createState = createState ?? throw new ArgumentNullException(nameof(createState));
		private readonly Action<TState, TConnection> attach = attach ?? throw new ArgumentNullException(nameof(attach));

		public object SyncRoot => syncRoot;
		/// <summary>Creates a state and supplies its connection.</summary>
		public TState CreateAndAttach(TConnection connection) {
			TState state = this.createState();
			if (state == null) return null;
			this.attach(state, connection);
			return state;
		}
		public void Detach(TState state, string reason) => state.On_Close(reason);

		/// <summary>Runs the packet's handler while the host gate is held.</summary>
		public void Dispatch(byte id, TConnection connection, TState state,
				IncomingPacket<TConnection, TState, TEndPoint> packet) {
			DispatchPacket(id, connection, state, packet, log);
		}

		/// <summary>Invokes the decoded packet handler.</summary>
		public static void DispatchPacket(byte id, TConnection connection, TState state,
				IncomingPacket<TConnection, TState, TEndPoint> packet, ILogger log) {
			log.WriteDebug("Handling packet 0x" + id.ToString("x") + " (" + packet.GetType().Name + ")");
			packet.Handle(connection, state);
		}
	}
}
