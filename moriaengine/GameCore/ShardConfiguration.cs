using System.ComponentModel;
using SteamEngine.Orchestration;

namespace SteamEngine {
	[IniSection("setup")]
	internal sealed record ShardConfiguration : ICoreSettings {
		[Description("The name of your shard")]
		public string name { get; init; } = "Unnamed SteamEngine Shard";

		[Description("Your Email to be displayed in status web, etc.")]
		public string adminEmail { get; init; } = "admin@email.com";

		public void Validate() { }
	}

	[IniSection("temporary")]
	internal sealed record BootConfiguration : ICoreSettings {
		[Description("Skip the area-size tie-break when sorting regions at the same hierarchy level. For testing, not production.")]
		public bool fastStartUp { get; init; }

		[Description("If set to true, some parts of startup will run multi-threaded. Not recommended for production.")]
		public bool parallelStartUp { get; init; }

		public void Validate() { }
	}
}
