using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.LScript;
using SteamEngine.Networking;
using SteamEngine.Persistence;
using SteamEngine.Regions;
using SteamEngine.UoData;

namespace SteamEngine.Orchestration {
	// Most settings are constructor dependencies only to put them in the activation plan and Conf<T> registry.
	/// <summary>
	/// Loads process settings that legacy static consumers obtain through <see cref="Conf{T}"/> and initializes
	/// the runtime-tunable NPC activity and performance counters.
	/// </summary>
#pragma warning disable CS9113
	internal sealed class ProcessSettingsBootstrap(
			ShardConfiguration shard,
			BootConfiguration boot,
			LoggerConfiguration logging,
			UoDataConfiguration uoData,
			WorldSaveConfiguration worldSave,
			AccountPasswordConfiguration accountPasswords,
			PrivilegeConfiguration privileges,
			CommandConfiguration commands,
			ClientEncryptionConfiguration clientEncryption,
			GameListenerConfiguration listener,
			GameLoginConfiguration login,
			ClientTextConfiguration clientText,
			ClientFeaturesConfiguration clientFeatures,
			ReachConfiguration reach,
			SpeechRangeConfiguration speech,
			ItemDropConfiguration itemDrop,
			ScriptLoadingConfiguration scriptLoading,
			LScriptConfiguration lscript,
			NpcActivityConfiguration npcActivity,
			PerformanceConfiguration performance,
			TracingConfiguration tracing) : ICoreService {

		public void Init() {
			ActivityGrid.AwakeSeconds = npcActivity.npcAreaAwakeSeconds;
			PerfCounters.Enabled = performance.perfCounters;
		}
	}
#pragma warning restore CS9113
}
