using System.ComponentModel;
using System.IO;

namespace SteamEngine.Orchestration {
	[IniSection("files")]
	internal sealed record LoggerConfiguration : ICoreSettings {
		[Description("Path to the log files")]
		public string LogPath { get; init; } = "./logs/";

		[Description("Whether to log console output to a file")]
		public bool LogToFiles { get; init; } = true;

		/// <summary>Returns the absolute log destination when file logging is enabled.</summary>
		internal string ResolvedLogPath => LogToFiles
			? Path.GetFullPath(LogPath)
			: throw new InvalidDataException("The log path is unavailable when file logging is disabled.");

		/// <summary>Checks that file logging, when enabled, has a writable destination.</summary>
		public void Validate() {
			if (!LogToFiles) return;
			if (string.IsNullOrWhiteSpace(LogPath)) {
				throw new InvalidDataException("LogPath is required when file logging is enabled.");
			}
			// Probe actual file creation rather than assuming an existing directory is writable.
			var directory = Directory.CreateDirectory(LogPath);
			var path = Path.Combine(directory.FullName, Path.GetRandomFileName());
			using var probe = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
			probe.WriteByte(0);
		}
	}
}
