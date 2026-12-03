using System;
using System.Threading;
using System.Threading.Tasks;
using SteamEngine.AuxiliaryLink;

namespace SteamEngine.Orchestration {
	/// <summary>Adapts remote console requests to the static accounts, commands and host under the game lock.</summary>
	internal sealed class AuxiliaryConsoleHost : IAuxiliaryConsoleHost {
		private readonly object queueGate = new();
		private Task tail = Task.CompletedTask;

		public Task<bool> TryLoginAsync(string account, string password, CancellationToken cancellationToken) =>
			Schedule(() => AbstractAccount.HandleConsoleLoginAttempt(account, password) != null, cancellationToken);

		/// <summary>Schedules authenticated commands, or the host's AwaitingRetry exit/recompile controls.</summary>
		public Task ExecuteAsync(int consoleId, string account, string password, string command,
				Action<string> writeLine, CancellationToken cancellationToken) =>
			Schedule(() => {
				// Recovery controls remain available while compiled game content is unavailable.
				if (RunLevelManager.IsAwaitingRetry) {
					string typed = command.Trim();
					if (string.Equals(typed, "exit", StringComparison.OrdinalIgnoreCase) ||
							string.Equals(typed, "exitnosave", StringComparison.OrdinalIgnoreCase)) {
						MainClass.CommandExit();
					} else {
						MainClass.RetryRecompilingScripts();
					}
					return true;
				}

				// The output callback belongs to the originating pipe session, not a future reconnection.
				var authenticated = AbstractAccount.HandleConsoleLoginAttempt(account, password);
				if (authenticated != null) {
					Commands.ConsoleCommand(new ConsoleDummy(authenticated, writeLine), command);
				}
				return true;
			}, cancellationToken);

		/// <summary>Preserves request order without blocking pipe reception while waiting for the game lock.</summary>
		private Task<T> Schedule<T>(Func<T> work, CancellationToken cancellationToken) {
			lock (queueGate) {
				var next = tail.ContinueWith(_ => {
					lock (MainClass.globalLock) {
						cancellationToken.ThrowIfCancellationRequested();
						return work();
					}
				}, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
				tail = next;
				return next;
			}
		}
	}
}
