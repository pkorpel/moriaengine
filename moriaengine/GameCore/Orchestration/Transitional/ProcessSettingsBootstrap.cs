using SteamEngine.Common;
using SteamEngine.Regions;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// Seeds the NPC activity window and the performance counters, which remain static values a GM can change at
	/// runtime, from their settings at startup.
	/// </summary>
	internal sealed class ProcessSettingsBootstrap(NpcActivityConfiguration npcActivity, PerformanceConfiguration performance) : ICoreService {
		public void Init() {
			ActivityGrid.AwakeSeconds = npcActivity.npcAreaAwakeSeconds;
			PerfCounters.Enabled = performance.perfCounters;
		}
	}
}
