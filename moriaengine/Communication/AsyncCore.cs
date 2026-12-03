/*
	This program is free software; you can redistribute it and/or modify
	it under the terms of the GNU General Public License as published by
	the Free Software Foundation; either version 2 of the License, or
	(at your option) any later version.

	This program is distributed in the hope that it will be useful,
	but WITHOUT ANY WARRANTY; without even the implied warranty of
	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
	GNU General Public License for more details.

	You should have received a copy of the GNU General Public License
	along with this program; if not, write to the Free Software
	Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA  02111-1307  USA
	Or visit http://www.gnu.org/copyleft/gpl.html
*/

using System;
using System.Collections.Concurrent;
using System.Threading;
using SteamEngine.Common;

namespace SteamEngine.Communication {
	public abstract class AsyncCore<TConnection, TState, TEndPoint> : Disposable//,
		//IAsyncCore<TConnection, TState, TEndPoint>
		where TConnection : AbstractConnection<TConnection, TState, TEndPoint>, new()
		where TState : IConnectionState<TConnection, TState, TEndPoint>, new() {



		private AutoResetEvent outgoingPacketEnqueued = new AutoResetEvent(false);
		private ManualResetEvent outgoingPacketsSentEvent = new ManualResetEvent(true);
		private readonly object outgoingStateGate = new object();


		private BlockingCollection<OutgoingMessage> outgoingPackets;

		internal readonly IProtocol<TConnection, TState, TEndPoint> protocol;

		private object lockObject;
		private CancellationToken exitToken;

		public AsyncCore(IProtocol<TConnection, TState, TEndPoint> protocol, object lockObject, CancellationToken exitToken) {
			this.protocol = protocol;
			this.lockObject = lockObject;
			this.exitToken = exitToken;

			this.outgoingPackets = new BlockingCollection<OutgoingMessage>(new ConcurrentQueue<OutgoingMessage>());

			string threadsName = Tools.TypeToString(this.GetType());
			this.CreateAndStartWorkerThread(threadsName + "_Worker");
		}

		private Thread CreateAndStartWorkerThread(string name) {
			Thread t = new Thread(this.WorkerThreadMethod);
			t.Name = name;
			t.IsBackground = true;
			t.Start();
			return t;
		}

		public object LockObject {
			get { return this.lockObject; }
		}

		/// <summary>Creates the state of one connection; factories may supply an owner-aware implementation.</summary>
		protected internal virtual TState CreateState() => new TState();

		internal class OutgoingMessage {
			internal readonly TConnection conn;
			internal readonly PacketGroup group;
			internal readonly int generation;

			internal OutgoingMessage(TConnection conn, PacketGroup group) {
				this.conn = conn;
				this.group = group;
				this.generation = conn.Generation;
			}
		}

		protected void InitNewConnection(TConnection newConn) {
			try {
				lock (this.lockObject) {
					newConn.Init(this);
				}
			} catch (Exception e) {
				Logger.WriteError(e);
				newConn.Close(e.Message);
			}
		}

		//from main loop
		internal void EnqueueOutgoing(TConnection conn, PacketGroup group) {
			group.Enqueued();
			lock (this.outgoingStateGate) {
				this.outgoingPacketsSentEvent.Reset();
				this.outgoingPackets.Add(new OutgoingMessage(conn, group));
				this.outgoingPacketEnqueued.Set();
			}
		}

		//from async background thread
		internal void HandlePacket(TConnection conn, TState state, IncomingPacket<TConnection, TState, TEndPoint> packet) {
			//lock (this.incomingPackets) {
			//    this.incomingPackets.Enqueue(new IncomingMessage(conn, packet));
			//}
			long perfW0 = PerfCounters.Now(); //#1179
			lock (this.lockObject) {
				long perfT0 = PerfCounters.Acquired(perfW0);
				try {
					state.On_PacketBeingHandled(packet);
					packet.Handle(conn, state);
				} catch (FatalException) {
					throw;
				} catch (Exception e) {
					Logger.WriteCritical("Exception while handling packet " + packet, e);
				}
				PerfCounters.Held(packet.GetType(), perfT0);
			}
			packet.Dispose();
		}

		public void WaitForAllSent() {
			this.outgoingPacketsSentEvent.WaitOne();
		}

		//outgoing packets
		private void WorkerThreadMethod() {
			try {

				foreach (var msg in this.outgoingPackets.GetConsumingEnumerable(this.exitToken)) {
					// A send's generation check and buffer use share the teardown/reset boundary.
					Exception failure = null;
					lock (msg.conn) {
						if ((msg.generation == msg.conn.Generation) && !msg.conn.IsDisposed) {
							failure = msg.conn.ProcessSending(msg.group);
						} else {
							msg.group.Dequeued(); //#100 - for a client that's gone, and the object may be the next client's now
						}
					}
					// Closing can take the factory lock; never take it while holding the connection monitor.
					if (failure != null) {
						Logger.WriteError("Exception while sending", failure);
						ThreadPool.QueueUserWorkItem(_ => {
							try {
								msg.conn.Close(failure.Message, msg.generation);
							} catch (Exception ex) {
								Logger.WriteError("Exception closing failed connection", ex);
							}
						});
					}

					lock (this.outgoingStateGate) {
						if (this.outgoingPackets.Count == 0) this.outgoingPacketsSentEvent.Set();
					}
				}
			} catch (OperationCanceledException) { }
			catch (Exception e) {
				//this is the ONE thread that sends every outgoing packet for every
				//connection - losing it silently would freeze every connected client at
				//once with nothing in the log to explain why.
				Logger.WriteFatal("Outgoing-packet worker thread dying", e);
				throw;
			}
		}
	}
}
