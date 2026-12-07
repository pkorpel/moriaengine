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

namespace SteamEngine.Communication.TCP {
	/// <summary>A TCP session backed by the common duplex connection pumps.</summary>
	public sealed class TcpConnection<TState> : AbstractConnection<TcpConnection<TState>, TState, IPEndPoint>, IConnectionSender
		where TState : class, IConnectionState<TcpConnection<TState>, TState, IPEndPoint> {
		internal Socket socket;
		private IPEndPoint endpoint;

		/// <summary>Installs a duplex transport and endpoint for an independently constructed session.</summary>
		internal void SetTransport(IDuplexTransport transport, IPEndPoint endpoint) {
			base.SetTransport(transport);
			this.endpoint = endpoint;
		}

		/// <summary>Adapts an accepted socket before attaching its state; explicitly installed test transports are retained.</summary>
		protected override void On_Init() {
			// Socket-backed sessions discover their remote endpoint only after the socket has connected.
			if (this.socket != null) {
				base.SetTransport(new SocketTransport(this.socket));
				this.endpoint = (IPEndPoint) this.socket.RemoteEndPoint;
			}
			base.On_Init();
		}

		public override IPEndPoint EndPoint => this.endpoint;
		public override bool IsConnected => !this.IsDisposed && this.Transport?.IsConnected == true;

		/// <summary>Releases an accepted socket even if owner shutdown prevented session initialization.</summary>
		protected override void On_DisposeUnmanagedResources() {
			if (this.Transport == null) this.socket?.Dispose();
			base.On_DisposeUnmanagedResources();
		}

		/// <summary>Whether the accepted socket has Nagle disabled.</summary>
		public bool NoDelay {
			get {
				try { return this.socket != null && this.socket.NoDelay; }
				catch (ObjectDisposedException) { return false; }
			}
		}
	}
}
