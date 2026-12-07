using System;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.AuxiliaryLink {
	internal sealed record AuxiliaryLinkEndpoint(string PipeName, string ShardDirectory);

	/// <summary>Process-lifetime ownership of the game-agnostic auxiliary client.</summary>
	internal sealed class AuxiliaryLinkService : ICoreService, IAuxiliaryLink, IDisposable {
		private readonly AuxiliaryLinkClient client;
		private readonly ConsoleLogRelay logs;
		private readonly AuxiliaryLinkConfiguration settings;

		public AuxiliaryLinkService(AuxiliaryLinkEndpoint endpoint, ConsoleLogRelay logs,
				IAuxiliaryConsoleHost host, AuxiliaryLinkConfiguration settings, ILogger log) {
			this.settings = settings;
			this.logs = logs;
			client = new AuxiliaryLinkClient(endpoint.PipeName, endpoint.ShardDirectory, logs, host, log);
		}

		/// <summary>Starts background connection attempts without delaying world initialization.</summary>
		public void Init() {
			logs.SetCapacity(settings.ConsoleLogEntries);
			client.Start();
		}

		public void AnnounceReady() => client.AnnounceReady();
		public void SendConsoleLine(int consoleId, string line) => client.SendConsoleLine(consoleId, line);

		/// <summary>Stops background connection work.</summary>
		public void Dispose() => client.Dispose();
	}
}
