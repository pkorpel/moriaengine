using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using SteamEngine.Common;
using SteamEngine.AuxiliaryServer.ConsoleServer;
using SteamEngine.AuxiliaryServer.LoginServer;
using SteamEngine.AuxiliaryServer.SEGameServers;
using SteamEngine.Communication;
using SteamEngine.Communication.NamedPipes;
using SteamEngine.Communication.TCP;

namespace SteamEngine.AuxiliaryServer {
	/// <summary>Owns the auxiliary listeners and their shared process registry.</summary>
	internal sealed class AuxiliaryServerHost : IDisposable {
		private readonly IPEndPoint loginEndpoint;
		private readonly IPEndPoint consoleEndpoint;
		private readonly string pipeName;
		private readonly object gate;
		private readonly Action startSphereConnections;
		private readonly IEnumerable<IGameServerSetup> gameSetups;
		private readonly List<SphereServerSetup> scheduledSpheres = new();
		private bool started;
		private bool disposed;
		private readonly LoginServer.LoginServer login;
		private readonly SEGameServerServer gameServer;
		internal GameServersManager GameServers { get; }
		internal ConsoleServer.ConsoleServer Consoles { get; }
		internal int TimeZone { get; }
		internal IPEndPoint LoginEndpoint => this.login.BoundTo;
		internal IPEndPoint ConsoleEndpoint => this.Consoles.BoundTo;

		/// <summary>Composes listeners without binding them; all three hosts share the supplied gate.</summary>
		internal AuxiliaryServerHost(object gate, CancellationToken stop, IPEndPoint loginEndpoint,
				IPEndPoint consoleEndpoint, string pipeName, int timeZone, Action startSphereConnections,
				IEnumerable<IGameServerSetup> gameSetups, ILogger log) {
			this.loginEndpoint = loginEndpoint;
			this.consoleEndpoint = consoleEndpoint;
			this.pipeName = pipeName;
			this.gate = gate;
			this.TimeZone = timeZone;
			this.startSphereConnections = startSphereConnections ?? throw new ArgumentNullException(nameof(startSphereConnections));
			this.gameSetups = gameSetups ?? throw new ArgumentNullException(nameof(gameSetups));
			this.GameServers = new GameServersManager(this);
			this.login = new LoginServer.LoginServer(new LoginServerProtocol(),
				new ConnectionHost<TcpConnection<LoginClient>, LoginClient, IPEndPoint>(gate,
					() => new LoginClient(this), (state, connection) => state.On_Init(connection), log), stop, log);
			this.Consoles = new ConsoleServer.ConsoleServer(new ConsoleServerProtocol(),
				new ConnectionHost<TcpConnection<ConsoleClient>, ConsoleClient, IPEndPoint>(gate,
					() => new ConsoleClient(this), (state, connection) => state.On_Init(connection), log),
				stop, log, new ConnectionOptions { OutputBatchDelay = TimeSpan.FromMilliseconds(333) }, this.GameServers);
			this.gameServer = new SEGameServerServer(new SEGameServerProtocol(),
				new ConnectionHost<NamedPipeConnection<SEGameServerClient>, SEGameServerClient, string>(gate,
					() => new SEGameServerClient(this), (state, connection) => state.On_Init(connection), log), stop, log);
		}

		/// <summary>Binds the listeners and starts the configured Sphere connections.</summary>
		internal void Start() {
			if (this.started || this.disposed) throw new InvalidOperationException("The auxiliary host cannot be started again.");
			this.started = true;
			try {
				Common.Logger.OnConsoleWrite += this.Consoles.WriteAsAux;
				Common.Logger.OnConsoleWriteLine += this.Consoles.WriteLineAsAux;
				// Bind in process startup order; a partial startup must not retain its earlier listeners.
				this.login.Start(this.loginEndpoint);
				this.Consoles.Start(this.consoleEndpoint);
				this.gameServer.Bind(this.pipeName);
				// Configured Sphere timers use this host's registry after the host has been published.
				foreach (IGameServerSetup setup in this.gameSetups) {
					if (setup is SphereServerSetup sphere) {
						this.scheduledSpheres.Add(sphere);
						sphere.StartExitlaterScheduler(this.GameServers, this.gate);
					}
				}
				this.startSphereConnections();
			} catch {
				this.Dispose();
				throw;
			}
		}

		/// <summary>Closes listeners and detaches their sessions while their registries remain available.</summary>
		public void Dispose() {
			if (this.disposed) return;
			this.disposed = true;
			try {
				// Stop timers before withdrawing the registry they use.
				foreach (SphereServerSetup sphere in this.scheduledSpheres) sphere.StopExitlaterScheduler();
				this.scheduledSpheres.Clear();
				// Console detachment can still send forwarding decisions to connected game servers.
				this.login.Stop();
				this.Consoles.Stop();
				this.gameServer.Dispose();
			} finally {
				Common.Logger.OnConsoleWrite -= this.Consoles.WriteAsAux;
				Common.Logger.OnConsoleWriteLine -= this.Consoles.WriteLineAsAux;
			}
		}
	}
}
