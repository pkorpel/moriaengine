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
using System.Net;
using System.Net.Sockets;
using System.Threading;
using SteamEngine.Common;

namespace SteamEngine.Communication.TCP {
	public class TcpServer<TState> :
		AsyncCore<TcpConnection<TState>, TState, IPEndPoint>,
		IServer<TcpConnection<TState>, TState, IPEndPoint>
		where TState : class, IConnectionState<TcpConnection<TState>, TState, IPEndPoint> {

		private AsyncCallback onAccept;
		Socket listener;

		public TcpServer(IProtocol<TcpConnection<TState>, TState, IPEndPoint> protocol, object lockObject,
				CancellationToken cancelToken, Func<TState> createState, Action<TState, TcpConnection<TState>> attach, ILogger log)
			: this(protocol, new ConnectionHost<TcpConnection<TState>, TState, IPEndPoint>(lockObject, createState, attach, log), cancelToken, log) { }

		public TcpServer(IProtocol<TcpConnection<TState>, TState, IPEndPoint> protocol,
				IConnectionHost<TcpConnection<TState>, TState, IPEndPoint> host, CancellationToken cancelToken, ILogger log,
				ConnectionOptions options = null)
			: base(protocol, host, cancelToken, log, options) {
			this.onAccept = this.OnAccept;
		}

		internal static Socket CreateSocket(AddressFamily addressFamily) {
			return new Socket(addressFamily, SocketType.Stream, ProtocolType.Tcp);
		}

		public void Bind(IPEndPoint ipep) {
			if (this.IsBound) {
				throw new SEException("Already bound");
			}

			this.listener = CreateSocket(ipep.AddressFamily);

			try {
				this.listener.LingerState.Enabled = false;
				this.listener.ExclusiveAddressUse = false;

				this.listener.Bind(ipep);
				this.listener.Listen(8);

				this.listener.BeginAccept(this.onAccept, this.listener);
			} catch (Exception e) {
				throw new FatalException("Server socket bind failed.", e);
			}
		}

		public IPEndPoint BoundTo {
			get {
				try {
					return (IPEndPoint) this.listener.LocalEndPoint;
				} catch {
					return null;
				}
			}
		}

		public bool IsBound {
			get {
				return this.BoundTo != null;
			}
		}

		private void OnAccept(IAsyncResult asyncResult) {
			Socket listener = (Socket) asyncResult.AsyncState;

			Socket accepted = null;

			try {
				accepted = listener.EndAccept(asyncResult);
			} catch (ObjectDisposedException) {
				return;
			} catch (Exception e) {
				this.Log.WriteError(e);
			}

			if (accepted != null) {
				//#1222 - no Nagle: every packet group is its own send, and with Nagle a small one (a step's ack) waited for the
				//client's delayed ACK whenever earlier data was unacknowledged, as it always is in a crowd: ~40 ms on Linux,
				//up to 200 ms on Windows
				try {
					accepted.NoDelay = true;
				} catch (Exception e) { //a socket reset before it was accepted: expected churn (a port scanner), not worth a warning
					this.Log.WriteDebug("Could not switch Nagle off on an accepted socket: " + e.Message);
				}
				TcpConnection<TState> newConn = new TcpConnection<TState>();
				newConn.socket = accepted;
				this.InitNewConnection(newConn);
			}

			//continue in accepting
			try {
				listener.BeginAccept(this.onAccept, listener);
			} catch (ObjectDisposedException) {
			} catch (Exception e) {
				this.Log.WriteError(e);
			}
		}

		public void UnBind() {
			try {
				this.listener.Close();
			} catch { }
		}

		protected override void On_DisposeUnmanagedResources() {
			this.UnBind();

			base.On_DisposeUnmanagedResources();
		}
	}
}
