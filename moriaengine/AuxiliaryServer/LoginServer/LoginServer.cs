using System;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Threading;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.TCP;

namespace SteamEngine.AuxiliaryServer.LoginServer {
	[SuppressMessage("Microsoft.Naming", "CA1724:TypeNamesShouldNotMatchNamespaces")]
	public sealed class LoginServer : TcpServer<LoginClient> {
		internal LoginServer(IProtocol<TcpConnection<LoginClient>, LoginClient, IPEndPoint> protocol,
				IConnectionHost<TcpConnection<LoginClient>, LoginClient, IPEndPoint> host, CancellationToken stop, ILogger log,
				ConnectionOptions options = null) : base(protocol, host, stop, log, options) { }

		/// <summary>Binds the login endpoint and reports the port.</summary>
		internal void Start(IPEndPoint endpoint) {
			this.Bind(endpoint);
			Console.WriteLine("Listening on port " + this.BoundTo.Port);
		}

		/// <summary>Closes the listener and reports its previously bound port.</summary>
		internal void Stop() {
			IPEndPoint bound = this.BoundTo;
			this.Dispose();
			if (bound != null) {
				Console.WriteLine("Stopped listening on port " + bound.Port);
			}
		}
	}
}
