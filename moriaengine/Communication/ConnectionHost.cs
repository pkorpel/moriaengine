using System;
using SteamEngine.Common;

namespace SteamEngine.Communication {
	/// <summary>Supplies session state and consumes decoded packets independently of the transport.</summary>
	public interface IConnectionHost<TConnection, TState, TEndPoint>
		where TConnection : AbstractConnection<TConnection, TState, TEndPoint>, new()
		where TState : IConnectionState<TConnection, TState, TEndPoint>, new() {

		// The callback-based transports use the host's gate to serialize attachment and teardown.
		object SyncRoot { get; }
		TState CreateState();
		void Attach(TConnection connection, TState state);
		/// <summary>Consumes a decoded packet. Copy any values needed after this call returns.</summary>
		void Dispatch(byte id, TConnection connection, TState state, IncomingPacket<TConnection, TState, TEndPoint> packet);
		void Detach(TState state, string reason);
	}

	/// <summary>Dispatches a protocol to the normal connection-state and packet handlers.</summary>
	public class ConnectionHost<TConnection, TState, TEndPoint>(object syncRoot, Func<TState> createState = null)
		: IConnectionHost<TConnection, TState, TEndPoint>
		where TConnection : AbstractConnection<TConnection, TState, TEndPoint>, new()
		where TState : IConnectionState<TConnection, TState, TEndPoint>, new() {

		public object SyncRoot => syncRoot;
		public TState CreateState() => createState == null ? new TState() : createState();
		public void Attach(TConnection connection, TState state) => state.On_Init(connection);
		public void Detach(TState state, string reason) => state.On_Close(reason);

		/// <summary>Notifies the state and runs the packet's handler while the host gate is held.</summary>
		public virtual void Dispatch(byte id, TConnection connection, TState state,
				IncomingPacket<TConnection, TState, TEndPoint> packet) {
			Logger.WriteDebug("Handling packet 0x" + id.ToString("x") + " (" + packet.GetType().Name + ")");
			state.On_PacketBeingHandled(packet);
			packet.Handle(connection, state);
		}
	}
}
