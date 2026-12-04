
using System;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using SteamEngine.Communication.TCP;

namespace SteamEngine.AuxiliaryServer.LoginServer {
	[SuppressMessage("Microsoft.Naming", "CA1724:TypeNamesShouldNotMatchNamespaces")]
	public sealed class LoginServer : TcpServer<LoginClient> {
		private LoginServer()
			: base(LoginServerProtocol.instance, MainClass.GlobalLock, MainClass.ExitSignalToken) {

		}

		private static LoginServer instance = new LoginServer();

		internal static void Init() {
			instance.Bind(Settings.LoginServerEndpoint);
			Console.WriteLine("Listening on port " + instance.BoundTo.Port);
		}

		internal static void Exit() {
			IPEndPoint bound = instance.BoundTo;
			instance.Dispose();
			if (bound != null) {
				Console.WriteLine("Stopped listening on port " + bound.Port);
			}
		}
	}
}
