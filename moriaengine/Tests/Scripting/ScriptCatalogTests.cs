using System;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Scripting {
	[Collection(EngineCollection.Name)]
	public sealed class ScriptCatalogTests : IDisposable {
		/// <summary>Publishes the catalog used by both self-registering scripts and test assertions.</summary>
		private readonly PublishedScriptCatalogs catalogs = PublishedScriptCatalogs.PublishEmpty();

		public void Dispose() => this.catalogs.Withdraw();

		private sealed class TestScript(string defname) : AbstractScript(defname);

		/// <summary>ForgetAll unregisters the self-registered scripts and leaves the ones a service added.</summary>
		[Fact]
		public void ForgetAllForgetsOnlySelfRegisteredScripts() {
			var scripts = Service<IScriptCatalog>.I;
			var self = new TestScript("sc_test_self").Register();
			var owned = new TestScript("sc_test_owned");
			Assert.True(scripts.TryAdd("sc_test_owned", owned));
			Assert.Same(self, scripts.Find("SC_TEST_SELF"));

			scripts.ForgetAll();

			Assert.Null(scripts.Find("sc_test_self"));
			Assert.Same(owned, scripts.Find("sc_test_owned"));
		}

		/// <summary>Registering or unregistering a name another script holds throws and leaves that script registered.</summary>
		[Fact]
		public void NameHeldByAnotherScriptThrows() {
			var scripts = Service<IScriptCatalog>.I;
			var first = new TestScript("sc_test_taken").Register();
			var second = new TestScript("sc_test_taken");

			Assert.Throws<SEException>(() => second.Register());
			Assert.Throws<SEException>(() => scripts.Unregister("sc_test_taken", second));
			Assert.Same(first, scripts.Find("sc_test_taken"));
		}
	}
}
