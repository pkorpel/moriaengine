using System.ComponentModel;
using System.IO;
using SteamEngine.Orchestration;

namespace SteamEngine.AuxiliaryLink {
	[IniSection("auxiliaryLink")]
	internal sealed record AuxiliaryLinkConfiguration : ICoreSettings {
		internal const int DefaultConsoleLogEntries = 10000;

		[Description("Number of recent GameCore console writes kept in memory for newly logged-in consoles; 0 disables history.")]
		public int ConsoleLogEntries { get; init; } = DefaultConsoleLogEntries;

		public void Validate() {
			if (ConsoleLogEntries < 0) throw new InvalidDataException("ConsoleLogEntries cannot be negative.");
		}
	}
}
