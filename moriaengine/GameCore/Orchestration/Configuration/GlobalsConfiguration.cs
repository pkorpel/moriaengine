using SteamEngine.Common;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// The steamengine.ini sections that <see cref="Globals"/> serves to its callers. As a core service it receives the
	/// validated sections from the orchestrator and applies them to <see cref="Globals"/> in <see cref="Init"/>.
	/// </summary>
	internal sealed record GlobalsConfiguration(SetupConfiguration Setup, FilesConfiguration Files, LoginConfiguration Login,
			PortsConfiguration Ports, TextConfiguration Text, RangesConfiguration Ranges, PlevelsConfiguration Plevels,
			ScriptsConfiguration Scripts, FeaturesConfiguration Features, DiagnosticsConfiguration Diagnostics,
			TemporaryConfiguration Temporary) : ICoreService {

		/// <summary>Every section at its default value.</summary>
		internal static GlobalsConfiguration Defaults => new(new(), new(), new(), new(), new(), new(), new(), new(), new(), new(), new());

		public void Init() => Globals.ApplyConfiguration(this);

		/// <summary>
		/// Reads every section from the INI at <paramref name="path"/> without writing it: a missing file gives the defaults.
		/// An unreadable or invalid file also gives the defaults; the orchestrator's start reports that error.
		/// </summary>
		internal static GlobalsConfiguration ReadWithoutSaving(string path) {
			try {
				IConfigStore store = new SharpConfigStore(path);
				store.Load();
				return new(store.Read<SetupConfiguration>(), store.Read<FilesConfiguration>(), store.Read<LoginConfiguration>(),
					store.Read<PortsConfiguration>(), store.Read<TextConfiguration>(), store.Read<RangesConfiguration>(),
					store.Read<PlevelsConfiguration>(), store.Read<ScriptsConfiguration>(), store.Read<FeaturesConfiguration>(),
					store.Read<DiagnosticsConfiguration>(), store.Read<TemporaryConfiguration>());
			} catch (SEException e) {
				Logger.WriteDebug("Using default settings until steamengine.ini is loaded: " + e.Message);
				return Defaults;
			}
		}
	}
}
