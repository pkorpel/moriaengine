using System;
using System.Collections.Generic;
using System.Linq;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;
using static SteamEngine.Tests.Orchestration.GraphTestServices;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.Orchestration {
	[Collection(EngineCollection.Name)]
	public sealed class ScriptLoadingTests {
		private static readonly Type[] Scripts = [typeof(ScriptConsumer<int>), typeof(ScriptHelper<int>)];

		/// <summary>
		/// Loaded scripts reuse running core services and settings; only one set is loaded at a time, unloading is
		/// idempotent, and host disposal unloads scripts before core.
		/// </summary>
		[Fact]
		public void ScriptsReuseCoreAndUnloadBeforeIt() {
			var trace = new StartupTrace();
			using var host = new ServiceOrchestrator([typeof(TrackedDependency<int>), typeof(FirstBackend<int>)], trace, new RecordingLogger(),
				new RecordingObserver(trace));
			var core = Running(host.Start<Root<ITrackedDependency<int>, IBackend>>(ConfiguredStore(trace), allCandidates: false));
			trace.Events.Clear();

			var first = Loaded(host.LoadScripts<Root<IScriptConsumer<int>, IEnumerable<IBackend>>>(Scripts, allCandidates: false));
			Assert.Same(core.First, first.First.Core);
			Assert.Same(core.First.Settings, first.First.Settings);
			Assert.Same(first.First.Helper, Service<IScriptHelper<int>>.I);
			Assert.Same(core.Second, Service<IBackend>.I);
			Assert.Throws<SEBugException>(() => Service<IScriptService>.I);
			// A collection holds running core services before the script services.
			Assert.Equal(new IBackend[] { core.Second, first.First.Helper }, first.Second);
			Assert.Equal(new[] { "ScriptHelper.construct", "ScriptHelper.init", "ScriptConsumer.construct", "ScriptConsumer.init" },
				trace.Events);

			// A second load while scripts are loaded is refused without touching them.
			Assert.Equal("load", Assert.Single(Failed(host.LoadScripts<Root<IScriptConsumer<int>>>(Scripts, allCandidates: false))).Source);
			Assert.Empty(trace.Events.Skip(4));
			trace.Events.Clear();
			host.UnloadScripts();
			host.UnloadScripts();
			Assert.Throws<SEBugException>(() => Service<IScriptHelper<int>>.I);
			Assert.Same(core.Second, Service<IBackend>.I);
			Assert.Equal(new[] { "ScriptConsumer.dispose", "ScriptHelper.dispose" }, trace.Events);

			var second = Loaded(host.LoadScripts<Root<IScriptConsumer<int>>>(Scripts, allCandidates: false));
			Assert.NotSame(first.First, second.Service);
			Assert.Same(core.First, second.Service.Core);
			trace.Events.Clear();
			host.Dispose();
			Assert.Equal(new[] { "ScriptConsumer.dispose", "ScriptHelper.dispose", "TrackedDependency.dispose" }, trace.Events);
		}

		/// <summary>A failed load disposes what it constructed, leaves core running and allows a retry.</summary>
		[Fact]
		public void FailedLoadCleansUpAndAllowsRetry() {
			var trace = new StartupTrace();
			using var host = new ServiceOrchestrator([typeof(TrackedDependency<int>)], trace, new RecordingLogger(), new RecordingObserver(trace));
			Assert.Throws<InvalidOperationException>(() => host.LoadScripts<Root<IScriptConsumer<int>>>(Scripts, allCandidates: false));
			Running(host.Start<Root<ITrackedDependency<int>>>(ConfiguredStore(trace), allCandidates: false));
			trace.Events.Clear();
			trace.Failure = Failure.Init;

			var error = Assert.Single(Failed(host.LoadScripts<Root<IScriptConsumer<int>>>(Scripts, allCandidates: false)));
			Assert.Equal("ScriptConsumer`1.Init", error.Source);
			Assert.Throws<SEBugException>(() => Service<IScriptHelper<int>>.I);
			Assert.Equal(new[] { "ScriptHelper.construct", "ScriptHelper.init", "ScriptConsumer.construct", "ScriptConsumer.init failed",
				"ScriptConsumer.dispose", "ScriptHelper.dispose" }, trace.Events);

			trace.Failure = Failure.None;
			Loaded(host.LoadScripts<Root<IScriptConsumer<int>>>(Scripts, allCandidates: false));
		}

		/// <summary>Core never depends on scripts; scripts can't read new settings; a service has exactly one marker.</summary>
		[Theory]
		[InlineData("core on script", "core never depends on script services")]
		[InlineData("new settings", "did not load")]
		[InlineData("both markers", "can't be both")]
		[InlineData("core as script", "is not an IScriptService")]
		public void RejectsInvalidScriptBoundaries(string scenario, string message) {
			var logger = new RecordingLogger();
			ServiceGraph Scripts(params Type[] candidates) =>
				ServiceGraph.ForScripts(candidates, logger, [], new Dictionary<Type, object>(), []);
			var error = Assert.ThrowsAny<Exception>(() => {
				switch (scenario) {
					case "core on script":
						new ServiceGraph([typeof(DependsOn<IScriptHelper<int>>)], logger, [])
							.PlanFor(typeof(Root<IDependsOn<IScriptHelper<int>>>), allCandidates: false);
						break;
					case "new settings":
						Scripts(typeof(ScriptNeedsSettings<int>)).PlanFor(typeof(Root<IScriptNeedsSettings<int>>), allCandidates: false);
						break;
					case "both markers":
						new ServiceGraph([typeof(DualMarker<int>)], logger, []);
						break;
					case "core as script":
						Scripts(typeof(FirstBackend<int>));
						break;
				}
			});
			Assert.Contains(message, error.Message);
		}

		private static TRoot Running<TRoot>(StartupResult<TRoot> result) =>
			Assert.IsType<StartupResult<TRoot>.Running>(result).Root;

		private static TRoot Loaded<TRoot>(ScriptLoadResult<TRoot> result) =>
			Assert.IsType<ScriptLoadResult<TRoot>.Loaded>(result).Root;

		private static IReadOnlyList<StartupError> Failed<TRoot>(ScriptLoadResult<TRoot> result) =>
			Assert.IsType<ScriptLoadResult<TRoot>.Failed>(result).Errors;

		private static InMemoryConfigStore ConfiguredStore(StartupTrace trace) {
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			store.WriteDefaults(new TrackedSettings(trace));
			return store;
		}
	}
}
