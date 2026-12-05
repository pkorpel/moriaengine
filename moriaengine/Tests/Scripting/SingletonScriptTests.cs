using System;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Scripting {
	[Collection(EngineCollection.Name)]
	public sealed class SingletonScriptTests : IDisposable {
		private readonly PublishedScriptCatalogs catalogs = PublishedScriptCatalogs.PublishEmpty();

		public void Dispose() => this.catalogs.Withdraw();

		private sealed class RetrySingleton() : AbstractScript("ss_retry_singleton");

		private sealed class AliasedSingleton() : AbstractScript("ss_aliased_singleton");

		private sealed class DuplicateSingleton() : AbstractScript("ss_duplicate_singleton");

		/// <summary>A missing instance isn't cached, so a later access can find the registered script.</summary>
		[Fact]
		public void MissingInstanceIsRetriedAfterRegistration() {
			Assert.Throws<SEException>(() => SingletonScript<RetrySingleton>.Instance);

			var script = new RetrySingleton();
			Assert.True(Service<IScriptCatalog>.I.TryAdd(script.Defname, script));
			Assert.Same(script, SingletonScript<RetrySingleton>.Instance);
		}

		/// <summary>The same script registered under two names still represents one singleton instance.</summary>
		[Fact]
		public void AliasedNamesReferToOneSingleton() {
			var script = new AliasedSingleton();
			Assert.True(Service<IScriptCatalog>.I.TryAdd(script.Defname, script));
			Assert.True(Service<IScriptCatalog>.I.TryAdd("ss_aliased_singleton_alias", script));

			Assert.Same(script, SingletonScript<AliasedSingleton>.Instance);
		}

		/// <summary>Two distinct matching scripts violate the singleton contract.</summary>
		[Fact]
		public void DistinctMatchingInstancesAreRejected() {
			var first = new DuplicateSingleton();
			var second = new DuplicateSingleton();
			Assert.True(Service<IScriptCatalog>.I.TryAdd(first.Defname, first));
			Assert.True(Service<IScriptCatalog>.I.TryAdd("ss_duplicate_singleton_second", second));

			Assert.Throws<SEException>(() => SingletonScript<DuplicateSingleton>.Instance);
		}
	}
}
