using System;
using SteamEngine.Common;

namespace SteamEngine.Communication {
	/// <summary>Supplies session state and consumes decoded packets independently of the transport.</summary>
	public interface IConnectionHost<TConnection, TState, TEndPoint>
		where TConnection : AbstractConnection<TConnection, TState, TEndPoint>, new()
		where TState : class, IConnectionState<TConnection, TState, TEndPoint> {

		// The host gate serializes attachment, dispatch and teardown.
		object SyncRoot { get; }
		/// <summary>Creates and attaches a session, or returns null to refuse the connection.</summary>
		TState CreateAndAttach(TConnection connection);
		/// <summary>Consumes a decoded packet. Copy any values needed after this call returns.</summary>
		void Dispatch(byte id, TConnection connection, TState state, IncomingPacket<TConnection, TState, TEndPoint> packet);
		void Detach(TState state, string reason);
	}

	/// <summary>Creates sessions and dispatches a protocol to the normal state and packet handlers.</summary>
	public class ConnectionHost<TConnection, TState, TEndPoint>(
			object syncRoot, Func<TState> createState, Action<TState, TConnection> attach)
		: IConnectionHost<TConnection, TState, TEndPoint>
		where TConnection : AbstractConnection<TConnection, TState, TEndPoint>, new()
		where TState : class, IConnectionState<TConnection, TState, TEndPoint> {

		private readonly Func<TState> createState = createState ?? throw new ArgumentNullException(nameof(createState));
		private readonly Action<TState, TConnection> attach = attach ?? throw new ArgumentNullException(nameof(attach));

		public object SyncRoot => syncRoot;
		/// <summary>Publishes the state before invoking its attachment callback and returns it.</summary>
		public TState CreateAndAttach(TConnection connection) {
			TState state = this.createState();
			if (state == null) return state;
			connection.AttachState(state);
			this.attach(state, connection);
			return state;
		}
		public void Detach(TState state, string reason) => state.On_Close(reason);

		/// <summary>Notifies the state and runs the packet's handler while the host gate is held.</summary>
		public virtual void Dispatch(byte id, TConnection connection, TState state,
				IncomingPacket<TConnection, TState, TEndPoint> packet) {
			DispatchPacket(id, connection, state, packet);
		}

		/// <summary>Notifies the state and invokes the decoded packet handler.</summary>
		public static void DispatchPacket(byte id, TConnection connection, TState state,
				IncomingPacket<TConnection, TState, TEndPoint> packet) {
			Logger.WriteDebug("Handling packet 0x" + id.ToString("x") + " (" + packet.GetType().Name + ")");
			state.On_PacketBeingHandled(packet);
			packet.Handle(connection, state);
		}
	}
}
