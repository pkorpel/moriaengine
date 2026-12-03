using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.LScript;
using SteamEngine.Networking;
using SteamEngine.Persistence;
using SteamEngine.Regions;
using SteamEngine.UoData;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// The process settings exposed by the <see cref="Globals"/> facade. The orchestrator supplies the same validated
	/// settings instances to the facade and any services that request them.
	/// </summary>
	internal sealed record GlobalsConfiguration(ShardConfiguration Shard, BootConfiguration Boot,
			LoggerConfiguration Logging, UoDataConfiguration UoData, WorldSaveConfiguration WorldSave,
			AccountPasswordConfiguration AccountPasswords, PrivilegeConfiguration Privileges,
			CommandConfiguration Commands, ClientEncryptionConfiguration ClientEncryption,
			GameListenerConfiguration Listener, GameLoginConfiguration Login, ClientTextConfiguration ClientText,
			ClientFeaturesConfiguration ClientFeatures, ReachConfiguration Reach, SpeechRangeConfiguration Speech,
			ItemDropConfiguration ItemDrop, ScriptLoadingConfiguration ScriptLoading, LScriptConfiguration LScript,
			NpcActivityConfiguration NpcActivity, PerformanceConfiguration Performance,
			TracingConfiguration Tracing) : ICoreService {

		internal string LogPath => Logging.ResolvedLogPath;
		internal string SavePath => WorldSave.ResolvedSavePath;
		internal string DocsPath => UoData.ResolvedDocsPath;

		/// <summary>Fresh settings at their defaults, including values that can be changed at runtime.</summary>
		internal static GlobalsConfiguration Defaults => new(new(), new(), new(), new(), new(),
			new(), new(), new(), new(), new(), new(), new(), new(), new(), new(), new(),
			new(), new(), new(), new(), new());

		public void Init() => Globals.ApplyConfiguration(this);

		/// <summary>
		/// Reads the settings from the INI at <paramref name="path"/> without writing it: a missing file gives the defaults.
		/// An unreadable or invalid file also gives the defaults; the orchestrator's start reports that error.
		/// </summary>
		internal static GlobalsConfiguration ReadWithoutSaving(string path) {
			try {
				IConfigStore store = new SharpConfigStore(path);
				store.Load();
				return new(store.Read<ShardConfiguration>(), store.Read<BootConfiguration>(),
					store.Read<LoggerConfiguration>(), store.Read<UoDataConfiguration>(), store.Read<WorldSaveConfiguration>(),
					store.Read<AccountPasswordConfiguration>(), store.Read<PrivilegeConfiguration>(),
					store.Read<CommandConfiguration>(), store.Read<ClientEncryptionConfiguration>(),
					store.Read<GameListenerConfiguration>(), store.Read<GameLoginConfiguration>(), store.Read<ClientTextConfiguration>(),
					store.Read<ClientFeaturesConfiguration>(), store.Read<ReachConfiguration>(), store.Read<SpeechRangeConfiguration>(),
					store.Read<ItemDropConfiguration>(), store.Read<ScriptLoadingConfiguration>(), store.Read<LScriptConfiguration>(),
					store.Read<NpcActivityConfiguration>(), store.Read<PerformanceConfiguration>(), store.Read<TracingConfiguration>());
			} catch (SEException e) {
				Logger.WriteDebug("Using default settings until steamengine.ini is loaded: " + e.Message);
				return Defaults;
			}
		}
	}
}
