using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Threading;
using SteamEngine.AuxiliaryServer.SEGameServers;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Communication.TCP;

namespace SteamEngine.AuxiliaryServer.ConsoleServer {
	[SuppressMessage("Microsoft.Naming", "CA1724:TypeNamesShouldNotMatchNamespaces")]
	public sealed class ConsoleServer : TcpServer<ConsoleClient> {
		private readonly GameServersManager gameServers;
		private readonly object consolesGate = new object();
		private readonly Dictionary<ConsoleId, ConsoleClient> consoles = new Dictionary<ConsoleId, ConsoleClient>();

		internal ConsoleServer(IProtocol<TcpConnection<ConsoleClient>, ConsoleClient, IPEndPoint> protocol,
				IConnectionHost<TcpConnection<ConsoleClient>, ConsoleClient, IPEndPoint> host, CancellationToken stop, ILogger log,
				ConnectionOptions options, GameServersManager gameServers) : base(protocol, host, stop, log, options) {
			this.gameServers = gameServers;
		}

		/// <summary>Binds the console endpoint and reports the port.</summary>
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

		/// <summary>Registers a console and enables shard log forwarding for the first session.</summary>
		internal void AddConnection(ConsoleClient client) {
			client.EnableAuxForwarding();
			int count;
			lock (this.consolesGate) {
				this.consoles.Add(client.ConsoleId, client);
				count = this.consoles.Count;
			}

			if (count == 1) {
				this.BroadcastLogForwarding(true);
			}
		}

		/// <summary>Withdraws a console before its connection closes and updates shard forwarding.</summary>
		internal void RemoveConnection(ConsoleClient client) {
			client.DisableAuxForwarding();
			int count;
			lock (this.consolesGate) {
				this.consoles.Remove(client.ConsoleId);
				count = this.consoles.Count;
			}

			if (count == 0) {
				this.BroadcastLogForwarding(false);

				//memory cleanup
				//PoolBase.ClearAll();
				GC.Collect();

			}
		}

		/// <summary>Requests log forwarding from each connected SteamEngine shard.</summary>
		private void BroadcastLogForwarding(bool enabled) {
			// Sphere connections do not use the SteamEngine forwarding protocol.
			foreach (GameServer gameServer in this.gameServers.AllRunningGameServers) {
				if (gameServer is SEGameServerClient seGameServer) {
					seGameServer.RequestSendingLogStr(enabled);
				}
			}
		}

		public ConsoleClient GetClientByUid(ConsoleId consoleId) {
			ConsoleClient retVal;
			if (consoles.TryGetValue(consoleId, out retVal)) {
				return retVal;
			}
			return null;
		}

		/// <summary>Forwards a complete auxiliary log line to attached consoles.</summary>
		public void WriteLineAsAux(string msg) => this.ForwardAux(msg, true);

		/// <summary>Forwards auxiliary log text to attached consoles.</summary>
		public void WriteAsAux(string msg) => this.ForwardAux(msg, false);

		/// <summary>Snapshots membership without the host gate, then sends through each session guard.</summary>
		private void ForwardAux(string msg, bool line) {
			ConsoleClient[] snapshot;
			lock (this.consolesGate) {
				snapshot = new ConsoleClient[this.consoles.Count];
				this.consoles.Values.CopyTo(snapshot, 0);
			}
			// Never hold the registry gate across packet preparation or a session lock.
			foreach (ConsoleClient client in snapshot) client.ForwardAux(msg, line);
		}

		public IEnumerable<ConsoleClient> AllConsoles {
			get {
				return consoles.Values;
			}
		}

		public int AllConsolesCount {
			get {
				return consoles.Count;
			}
		}
	}
}