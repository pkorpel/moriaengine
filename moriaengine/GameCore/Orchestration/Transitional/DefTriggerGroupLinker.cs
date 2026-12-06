using SteamEngine.Scripting;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// Links the defs' trigger group names (<c>TEVENTS</c>, <c>TSPEECH</c>...) to the loaded groups once the script
	/// files' full load is done. Depending on <see cref="IScriptFilesService"/> makes it start after that load, so it
	/// sees the groups every section handler registered, the scripts' speech stubs included. A resync relinks them
	/// in <see cref="LegacyScriptSectionHandler"/>.
	/// </summary>
	internal sealed class DefTriggerGroupLinker : IScriptService {
		/// <summary>Takes the script files only to start after them.</summary>
		public DefTriggerGroupLinker(IScriptFilesService files) {
		}

		public void Init() => AbstractDefTriggerGroupHolder.LoadingFinished();

		public void Dispose() { }
	}
}
