using System.Threading;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.NamedPipes;

namespace SteamEngine.AuxiliaryServer.SEGameServers {
	public sealed class SEGameServerServer : NamedPipeServer<SEGameServerClient> {
		internal SEGameServerServer(IProtocol<NamedPipeConnection<SEGameServerClient>, SEGameServerClient, string> protocol,
				IConnectionHost<NamedPipeConnection<SEGameServerClient>, SEGameServerClient, string> host,
				CancellationToken stop, ILogger log, ConnectionOptions options = null) : base(protocol, host, stop, log, options) { }
	}
}
