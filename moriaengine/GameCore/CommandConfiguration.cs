using System.ComponentModel;
using SteamEngine.Orchestration;

namespace SteamEngine {
	[IniSection("text")]
	internal sealed record CommandConfiguration : ICoreSettings {
		[Description("The command prefix. You can make it 'Computer, ' if you really want.")]
		public string commandPrefix { get; init; } = ".";

		[Description("The command prefix. Defaults to [. In the god-client, . is treated as an internal client command, and anything starting with . is NOT sent to the server.")]
		public string alternateCommandPrefix { get; init; } = "[";

		public void Validate() { }
	}
}
