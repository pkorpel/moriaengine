using System;
using SteamEngine.Orchestration;

namespace SteamEngine.AuxiliaryLink {
	internal sealed record AuxiliaryLinkEndpoint(string PipeName, string ShardDirectory);

	/// <summary>Process-lifetime ownership of the game-agnostic auxiliary client.</summary>
	internal sealed class AuxiliaryLinkService : ICoreService, IAuxiliaryLink, IDisposable {
		private readonly AuxiliaryLinkClient client;
		private readonly ConsoleLogRelay logs;
		private readonly AuxiliaryLinkConfiguration settings;

		public AuxiliaryLinkService(AuxiliaryLinkEndpoint endpoint, ConsoleLogRelay logs,
				IAuxiliaryConsoleHost host, AuxiliaryLinkConfiguration settings) {
			this.settings = settings;
			this.logs = logs;
			client = new AuxiliaryLinkClient(endpoint.PipeName, endpoint.ShardDirectory, logs, host);
		}

		/// <summary>Starts background connection attempts without delaying world initialization.</summary>
		public void Init() {
			logs.SetCapacity(settings.ConsoleLogEntries);
			client.Start();
			Service<IAuxiliaryLink>.Register(this);
		}

		public void AnnounceReady() => client.AnnounceReady();
		public void SendConsoleLine(int consoleId, string line) => client.SendConsoleLine(consoleId, line);

		/// <summary>Stops connection work and removes only this service's transitional registration.</summary>
		public void Dispose() {
			Service<IAuxiliaryLink>.Unregister(this);
			client.Dispose();
		}
	}
}
