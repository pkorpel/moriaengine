using System;
using SteamEngine.Orchestration;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>
	/// Publishes an empty script catalog for tests that make scripts without starting the core services, and withdraws
	/// it on dispose.
	/// </summary>
	public sealed class PublishedScriptCatalogs : IDisposable {
		private readonly ScriptCatalog scripts = new();

		public PublishedScriptCatalogs() {
			Service<IScriptCatalog>.Register(this.scripts);
		}

		public void Dispose() {
			Service<IScriptCatalog>.Unregister(this.scripts);
			this.scripts.Dispose();
		}
	}
}
