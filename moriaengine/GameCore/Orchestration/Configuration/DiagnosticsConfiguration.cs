using System.ComponentModel;

namespace SteamEngine.Orchestration {
	[IniSection("diagnostics")]
	internal sealed record PerformanceConfiguration : ICoreSettings {
		[Description("Whether to count from the start where the game's time goes: time spent holding the global lock, by what held it, and time spent waiting for it. An admin's .perfon/.perfoff switch it while running, .perf shows the counts. Costs a little while on, nothing while off.")]
		public bool perfCounters { get; init; }

		public void Validate() { }
	}

	[IniSection("temporary")]
	internal sealed record TracingConfiguration : ICoreSettings {
		[Description("Set this to true, and you'll be sent lots of spam when you walk. Yeah, this is temporary. I need to test tiledata stuff. -SL")]
		public bool sendTileDataSpam { get; init; }

		[Description("Networking.SyncQueue info messages")]
		public bool netSyncingTracingOn { get; init; }

		[Description("Regions.Map info messages")]
		public bool mapTracingOn { get; init; }

		public void Validate() { }
	}
}
