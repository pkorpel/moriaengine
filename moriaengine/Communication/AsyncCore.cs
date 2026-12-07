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
using System.Collections.Generic;
using System.Threading;
using SteamEngine.Common;

namespace SteamEngine.Communication {
	/// <summary>Associates a protocol and host with connections created by a listener or client factory.</summary>
	public abstract class AsyncCore<TConnection, TState, TEndPoint> : Disposable
		where TConnection : AbstractConnection<TConnection, TState, TEndPoint>, new()
		where TState : class, IConnectionState<TConnection, TState, TEndPoint> {
		internal readonly IProtocol<TConnection, TState, TEndPoint> protocol;
		internal readonly IConnectionHost<TConnection, TState, TEndPoint> host;
		internal readonly CancellationToken exitToken;
		internal ILogger Log { get; }
		private readonly CancellationTokenSource stop;
		private readonly HashSet<TConnection> connections = new();
		internal ConnectionOptions Options { get; }

		public AsyncCore(IProtocol<TConnection, TState, TEndPoint> protocol, object lockObject, CancellationToken exitToken,
				Func<TState> createState, Action<TState, TConnection> attach, ILogger log)
			: this(protocol, new ConnectionHost<TConnection, TState, TEndPoint>(lockObject, createState, attach, log), exitToken, log) { }

		/// <summary>Associates injected protocol/host policy with a cancellable owner and validated session options.</summary>
		public AsyncCore(IProtocol<TConnection, TState, TEndPoint> protocol,
				IConnectionHost<TConnection, TState, TEndPoint> host, CancellationToken exitToken, ILogger log, ConnectionOptions options = null) {
			this.protocol = protocol;
			this.host = host;
			this.Log = log ?? throw new ArgumentNullException(nameof(log));
			this.Options = options ?? new ConnectionOptions();
			this.Options.Validate();
			this.stop = CancellationTokenSource.CreateLinkedTokenSource(exitToken);
			this.exitToken = this.stop.Token;
		}

		public object LockObject => this.host.SyncRoot;

		/// <summary>Serializes owner disposal with connection attachment and host callbacks.</summary>
		public override void Dispose() {
			lock (this.LockObject) base.Dispose();
		}

		/// <summary>Stops all attached sessions without waiting on their host callbacks.</summary>
		protected override void On_DisposeManagedResources() {
			// Detach synchronously while the host and world are still available; I/O cancellation does not join tasks.
			foreach (var connection in new List<TConnection>(this.connections)) {
				try {
					connection.Close("Connection owner disposed");
				} catch (Exception e) {
					this.Log.WriteError("Connection shutdown failed", e);
				}
			}
			this.stop.Cancel();
			this.stop.Dispose();
			base.On_DisposeManagedResources();
		}

		/// <summary>Attaches a connection under the host gate, then starts its independent I/O pumps.</summary>
		protected void InitNewConnection(TConnection newConn) {
			try {
				lock (this.LockObject) {
					this.ThrowIfDisposed();
					this.connections.Add(newConn);
					newConn.Init(this);
				}
			} catch (Exception e) {
				this.Log.WriteError(e);
				newConn.Close(e.Message);
			}
		}

		/// <summary>Removes a closed session while its host gate is held.</summary>
		internal void RemoveConnection(TConnection connection) => this.connections.Remove(connection);

		/// <summary>Delivers a decoded packet under the same gate as attachment and teardown.</summary>
		internal void HandlePacket(byte id, TConnection conn, TState state, IncomingPacket<TConnection, TState, TEndPoint> packet) {
			long perfW0 = PerfCounters.Now();
			lock (this.LockObject) {
				if (conn.IsDisposed) return;
				long perfT0 = PerfCounters.Acquired(perfW0);
				try {
					this.host.Dispatch(id, conn, state, packet);
				} catch (FatalException) {
					throw;
				} catch (Exception e) {
					this.Log.WriteCritical("Exception while handling packet " + packet, e);
				}
				PerfCounters.Held(packet.GetType(), perfT0);
			}
		}
	}
}
