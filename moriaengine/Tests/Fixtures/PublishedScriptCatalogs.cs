using SteamEngine.Orchestration;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>
	/// Transitional test scope for code that resolves the catalogs through <see cref="Service{T}"/> without
	/// starting the core services. Use in the serialized <see cref="EngineCollection"/>; no scripts are loaded.
	/// </summary>
	public sealed class PublishedScriptCatalogs {
		private readonly ScriptCatalog scripts = new();
		private readonly TriggerGroupCatalog triggerGroups;

		private PublishedScriptCatalogs() => this.triggerGroups = new TriggerGroupCatalog(this.scripts);

		/// <summary>Publishes both empty catalogs and returns the scope that owns their registrations.</summary>
		public static PublishedScriptCatalogs PublishEmpty() {
			var catalogs = new PublishedScriptCatalogs();
			// Publish both interfaces so static callers share the same script name table.
			Service<IScriptCatalog>.Register(catalogs.scripts);
			Service<ITriggerGroupCatalog>.Register(catalogs.triggerGroups);
			return catalogs;
		}

		/// <summary>Withdraws both catalogs from the process-wide service slots and disposes them.</summary>
		public void Withdraw() {
			// Stop exposing the catalogs before clearing their contents.
			Service<ITriggerGroupCatalog>.Unregister(this.triggerGroups);
			Service<IScriptCatalog>.Unregister(this.scripts);

			// The trigger-group catalog removes its entries from the script catalog on disposal.
			this.triggerGroups.Dispose();
			this.scripts.Dispose();
		}
	}
}
