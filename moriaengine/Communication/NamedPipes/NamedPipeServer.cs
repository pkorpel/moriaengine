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
using System.IO.Pipes;
using System.Threading;
using SteamEngine.Common;

namespace SteamEngine.Communication.NamedPipes {
	// System.IO.Pipes has been cross-platform (Unix-domain-socket-backed on Linux/macOS)
	// since .NET Core 2.1, so this is a real named pipe implementation on every platform
	// .NET 8 runs on - no TCP-loopback workaround needed.
	public class NamedPipeServer<TState> :
		AsyncCore<NamedPipeConnection<TState>, TState, string>,
		IServer<NamedPipeConnection<TState>, TState, string>
		where TState : class, IConnectionState<NamedPipeConnection<TState>, TState, string> {

		private string pipeName;

		private AsyncCallback onAccept;
		private NamedPipeServerStream listener;

		public NamedPipeServer(IProtocol<NamedPipeConnection<TState>, TState, string> protocol, object lockObject,
				CancellationToken cancelToken, Func<TState> createState, Action<TState, NamedPipeConnection<TState>> attach, ILogger log)
			: this(protocol, new ConnectionHost<NamedPipeConnection<TState>, TState, string>(lockObject, createState, attach, log), cancelToken, log) { }

		public NamedPipeServer(IProtocol<NamedPipeConnection<TState>, TState, string> protocol,
				IConnectionHost<NamedPipeConnection<TState>, TState, string> host, CancellationToken cancelToken, ILogger log,
				ConnectionOptions options = null) : base(protocol, host, cancelToken, log, options) {
			this.onAccept = this.OnAccept;
		}

		/// <summary>Starts accepting sessions under the same gate as owner disposal.</summary>
		public void Bind(string pipeName) {
			lock (this.LifecycleGate) {
				this.ThrowIfStopping();
				if (this.IsBound) throw new SEException("Already bound");
				this.pipeName = pipeName;
				try {
					Console.WriteLine("Listening on named pipe " + pipeName);
					this.NewBeginWaitForConnection();
				} catch (Exception e) {
					throw new FatalException("Server socket bind failed.", e);
				}
			}
		}

		/// <summary>Creates one pending listener while the lifecycle gate protects its ownership.</summary>
		private void NewBeginWaitForConnection() {
			try {
				this.listener = new NamedPipeServerStream(this.pipeName, PipeDirection.InOut, 100, //why is there a maximum is beyond me
					PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
				this.listener.BeginWaitForConnection(this.onAccept, this.listener);
			} catch {
				this.listener?.Dispose();
				this.listener = null;
				throw;
			}
		}

		public string BoundTo {
			get {
				return this.pipeName;
			}
		}

		public bool IsBound {
			get {
				lock (this.LifecycleGate) return this.listener != null;
			}
		}

		/// <summary>Transfers an accepted stream to a session and rearms only while this listener still owns acceptance.</summary>
		private void OnAccept(IAsyncResult asyncResult) {
			NamedPipeServerStream accepted = (NamedPipeServerStream) asyncResult.AsyncState;

			try {
				accepted.EndWaitForConnection(asyncResult);
			} catch (ObjectDisposedException) {
				return;
			} catch (Exception e) {
				this.Log.WriteError(e);
				accepted.Dispose();
				return;
			}

			NamedPipeConnection<TState> connection;
			// Transfer the accepted stream and rearm before releasing listener ownership.
			lock (this.LifecycleGate) {
				if (this.IsStopping || this.listener != accepted) {
					accepted.Dispose();
					return;
				}
				NamedPipeConnection<TState> newConn = new NamedPipeConnection<TState>();
				newConn.SetFields(this.pipeName, accepted);
				this.listener = null;
				try {
					this.NewBeginWaitForConnection();
				} catch (ObjectDisposedException) {
				} catch (Exception e) {
					this.Log.WriteError(e);
				}
				connection = newConn;
			}
			// Attachment can call back into the owner and must not hold its lifecycle gate.
			this.InitNewConnection(connection);
		}

		/// <summary>Withdraws the pending listener and prevents its accept callback from rearming it.</summary>
		public void UnBind() {
			lock (this.LifecycleGate) {
				var pending = this.listener;
				if (pending == null) return;
				this.listener = null;
				Console.WriteLine("Stopped listening on named pipe " + this.pipeName);
				pending.Dispose();
			}
		}

		protected override void On_DisposeUnmanagedResources() {
			this.UnBind();

			base.On_DisposeUnmanagedResources();
		}
	}
}
