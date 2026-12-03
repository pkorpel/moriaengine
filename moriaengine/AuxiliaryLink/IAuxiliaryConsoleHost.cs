using System;
using System.Threading;
using System.Threading.Tasks;

namespace SteamEngine.AuxiliaryLink {
	/// <summary>The game-side console policy and execution boundary, independent of the pipe protocol.</summary>
	public interface IAuxiliaryConsoleHost {
		Task<bool> TryLoginAsync(string account, string password, CancellationToken cancellationToken);
		Task ExecuteAsync(int consoleId, string account, string password, string command,
			Action<string> writeLine, CancellationToken cancellationToken);
	}

	public interface IAuxiliaryLink {
		void AnnounceReady();
		void SendConsoleLine(int consoleId, string line);
	}
}
