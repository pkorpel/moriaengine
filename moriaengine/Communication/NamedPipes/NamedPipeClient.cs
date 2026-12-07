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
using System.Threading.Tasks;
using SteamEngine.Common;

namespace SteamEngine.Communication.NamedPipes {
	// System.IO.Pipes has been cross-platform (Unix-domain-socket-backed on Linux/macOS)
	// since .NET Core 2.1, so this is a real named pipe implementation on every platform
	// .NET 8 runs on - no TCP-loopback workaround needed.
	public sealed class NamedPipeClientFactory<TState> :
		AsyncCore<NamedPipeConnection<TState>, TState, string>,
		IClientFactory<NamedPipeConnection<TState>, TState, string>
		where TState : class, IConnectionState<NamedPipeConnection<TState>, TState, string> {

		public NamedPipeClientFactory(IProtocol<NamedPipeConnection<TState>, TState, string> protocol, object lockObject, CancellationToken exitToken,
				Func<TState> createState, Action<TState, NamedPipeConnection<TState>> attach, ILogger log)
			: this(protocol, new ConnectionHost<NamedPipeConnection<TState>, TState, string>(lockObject, createState, attach, log), exitToken, log) { }

		public NamedPipeClientFactory(IProtocol<NamedPipeConnection<TState>, TState, string> protocol,
				IConnectionHost<NamedPipeConnection<TState>, TState, string> host, CancellationToken exitToken, ILogger log,
				ConnectionOptions options = null) : base(protocol, host, exitToken, log, options) { }

		/// <summary>Connects and initializes on the caller thread, including callers holding the factory lock.</summary>
		public NamedPipeConnection<TState> Connect(string pipeName) {
			NamedPipeClientStream pipe = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
			try {
				pipe.Connect();
				var connection = this.Initialize(pipeName, pipe);
				pipe = null;
				return connection;
			} finally {
				pipe?.Dispose();
			}
		}

		/// <summary>Connects without blocking a caller thread; cancellation releases an unconnected stream.</summary>
		public async Task<NamedPipeConnection<TState>> ConnectAsync(string pipeName, CancellationToken cancellationToken) {
			NamedPipeClientStream pipe = new NamedPipeClientStream(".", pipeName,
				PipeDirection.InOut, PipeOptions.Asynchronous);
			try {
				await pipe.ConnectAsync(cancellationToken).ConfigureAwait(false);
				cancellationToken.ThrowIfCancellationRequested();
				var connection = this.Initialize(pipeName, pipe);
				pipe = null; // The connection owns the stream from here.
				return connection;
			} finally {
				pipe?.Dispose();
			}
		}

		private NamedPipeConnection<TState> Initialize(string pipeName, NamedPipeClientStream pipe) {
			var connection = new NamedPipeConnection<TState>();
			connection.SetFields(pipeName, pipe);
			this.InitNewConnection(connection);
			return connection;
		}
	}
}
