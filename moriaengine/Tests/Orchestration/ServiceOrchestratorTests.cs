using System;
using System.Collections.Generic;
using System.Linq;
using SteamEngine.Common;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;
using Xunit.Abstractions;
using static SteamEngine.Tests.Orchestration.GraphTestServices;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.Orchestration {
	[Collection(EngineCollection.Name)]
	public sealed class ServiceOrchestratorTests {
		private readonly ITestOutputHelper output;

		public ServiceOrchestratorTests(ITestOutputHelper output) {
			this.output = output;
		}

		/// <summary>
		/// Starts the chosen scope after configuration, shares settings and the logger, and disposes in reverse order.
		/// A start with all candidates also loads settings no service needs; a start for one root ignores them.
		/// </summary>
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void StartsChosenScopeAndDisposesInReverseOrder(bool allCandidates) {
			var trace = new StartupTrace();
			var sink = new RecordingLogger();
			var innerStore = ConfiguredStore(trace);
			innerStore.WriteDefaults(new UnrelatedSettings(trace));
			innerStore.WriteDefaults(new StandaloneSettings(trace));
			var store = new TrackingStore(innerStore, trace);
			// The requested type order is deliberately backwards: the dependency must start first.
			using var host = new ServiceOrchestrator(
				[typeof(Unrelated<int>), typeof(TrackedDependent<int>), typeof(TrackedDependency<int>)],
				settingsCandidates: [typeof(StandaloneSettings), typeof(LoggerConfiguration)], trace, sink, new RecordingObserver(trace));
			Assert.Throws<SEBugException>(() => Conf<TrackedSettings>.I);

			var root = Running(host.Start<Root<ITrackedDependent<int>, ILogger>>(store, allCandidates));
			var dependent = root.First;
			Assert.Same(innerStore.Read(typeof(TrackedSettings)), dependent.Settings);
			Assert.Same(dependent.Settings, Conf<TrackedSettings>.Instance);
			Assert.Same(innerStore.Read(typeof(LoggerConfiguration)), Conf<LoggerConfiguration>.I);
			Assert.Same(root.Second, dependent.Logger);
			Assert.Contains(sink.Entries, e => e.Message?.ToString() == "Dependent initialized.");
			// Service settings are read only once the phase-zero logger is ready.
			var expected = new List<string> { "store.load", "store.read LoggerConfiguration", "logger.ready" };
			if (allCandidates) expected.AddRange(["store.read UnrelatedSettings", "unrelated.validate"]);
			expected.AddRange(["store.read TrackedSettings", "settings.validate"]);
			// Logger settings stay with phase 0, even when they are also a settings candidate.
			if (allCandidates) expected.AddRange(["store.read StandaloneSettings", "standalone.validate"]);
			expected.Add("store.save");
			if (allCandidates) expected.AddRange(["Unrelated.construct", "Unrelated.init"]);
			expected.AddRange(["TrackedDependency.construct", "TrackedDependency.init", "TrackedDependent.construct", "TrackedDependent.init"]);
			Assert.Equal(expected, trace.Events);
			if (allCandidates) {
				Assert.Same(innerStore.Read(typeof(StandaloneSettings)), Conf<StandaloneSettings>.I);
			} else {
				Assert.Throws<SEBugException>(() => Conf<StandaloneSettings>.I);
			}

			// A second start is refused, and repeated disposal must not dispose anything twice.
			Assert.Throws<InvalidOperationException>(() => host.Start<Root<ITrackedDependent<int>>>(store, allCandidates: false));
			trace.Events.Clear();
			host.Dispose();
			host.Dispose();
			Assert.Equal(new[] { "TrackedDependent.dispose", "TrackedDependency.dispose" }, trace.Events);
			Assert.Throws<SEBugException>(() => Conf<TrackedSettings>.I);
			Assert.Throws<SEBugException>(() => Conf<StandaloneSettings>.I);
			Assert.Throws<SEBugException>(() => Conf<LoggerConfiguration>.I);
			Print(sink);
		}

		/// <summary>A missing configuration is saved for review; only a subsequent start initializes services.</summary>
		[Fact]
		public void MissingConfigurationStopsOnlyTheFirstStartup() {
			var trace = new StartupTrace();
			var store = ConfiguredStore(trace);
			store.Exists = false;
			using (var first = CreateHost(trace, new RecordingLogger())) {
				Assert.IsType<StartupResult<Root<ITrackedDependent<int>>>.DefaultsWritten>(
					first.Start<Root<ITrackedDependent<int>>>(new TrackingStore(store, trace), allCandidates: false));
				Assert.Equal(new[] { "store.load", "store.read LoggerConfiguration", "logger.ready", "store.read TrackedSettings",
					"settings.validate", "store.save" }, trace.Events);
			}

			trace.Events.Clear();
			using var second = CreateHost(trace, new RecordingLogger());
			Running(second.Start<Root<ITrackedDependent<int>>>(store, allCandidates: false));
			Assert.Contains("TrackedDependent.init", trace.Events);
		}

		/// <summary>A failed constructor has no instance to dispose; a failed Init does, and neither starts dependents.</summary>
		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void ConstructorOrInitFailureStopsStartupAndDisposesConstructedServices(bool inConstructor) {
			var trace = new StartupTrace { Failure = inConstructor ? Failure.Constructor : Failure.Init };
			var sink = new RecordingLogger();
			using var host = new ServiceOrchestrator(
				[typeof(Downstream<int>), typeof(TrackedDependent<int>), typeof(TrackedDependency<int>)], trace, sink,
				new RecordingObserver(trace, phases: true));

			var error = Assert.Single(Failed(host.Start<Root<IDownstream<int>>>(ConfiguredStore(trace), allCandidates: false)));
			// The failed step and its phase are reported as failed; only successfully constructed instances are then
			// disposed, in reverse order, and downstream never starts.
			var expected = new List<string> { "logger.ready", "Planning starting", "Planning done", "Settings starting",
				"settings.validate", "Settings done", "Services starting", "TrackedDependency.construct", "TrackedDependency.init" };
			expected.AddRange(inConstructor
				? ["TrackedDependent.construct failed", "Services failed", "Shutdown starting"]
				: ["TrackedDependent.construct", "TrackedDependent.init failed", "Services failed", "Shutdown starting",
					"TrackedDependent.dispose"]);
			expected.AddRange(["TrackedDependency.dispose", "Shutdown done"]);
			Assert.Equal(expected, trace.Events);
			Assert.Equal(inConstructor ? "TrackedDependent`1.constructor" : "TrackedDependent`1.Init", error.Source);
			Assert.Equal(inConstructor ? "constructor failure" : "init failure", error.Exception.Message);
			Assert.Contains(sink.Entries, e => e.Kind == LogKind.Error && e.Display.Contains(error.Exception.Message));
			Assert.Throws<SEBugException>(() => Conf<TrackedSettings>.I);
			Print(sink);
		}

		/// <summary>The initialized bootstrap logger is published before planning and withdrawn at shutdown.</summary>
		[Fact]
		public void PublishesLoggerBeforeReportingItReady() {
			var observer = new LoggerPublicationObserver();
			using var host = new ServiceOrchestrator([], observer, new RecordingLogger());

			var root = Running(host.Start<Root<ILogger>>(LoggerOnlyStore(), allCandidates: false));
			Assert.Same(root.Service, observer.PublishedAtReady);
			host.Dispose();
			Assert.Throws<SEBugException>(() => Service<ILogger>.I);
		}

		private sealed class LoggerPublicationObserver : IOrchestrationObserver {
			internal ILogger PublishedAtReady { get; private set; }

			public void LoggerReady(ILogger logger) => PublishedAtReady = Service<ILogger>.I;
		}

		/// <summary>A startup that collides with an existing setting cannot withdraw that owner's setting.</summary>
		[Fact]
		public void ConfRegistrationPreservesTheExistingOwnerOnStartupFailure() {
			var trace = new StartupTrace();
			var settings = new TrackedSettings(trace);
			// Publish only the colliding setting so startup can get past logger publication.
			ConfigurationRegistry.Register(typeof(TrackedSettings), settings);
			try {
				using var host = CreateHost(trace, new RecordingLogger());
				var result = host.Start<Root<TrackedSettings>>(ConfiguredStore(trace), allCandidates: false);

				var error = Assert.Single(Failed(result));
				Assert.Equal("settings registration", error.Source);
				Assert.Same(settings, Conf<TrackedSettings>.I);
				Assert.Throws<SEBugException>(() => Service<ILogger>.I);
			} finally {
				ConfigurationRegistry.Unregister(typeof(TrackedSettings), settings);
			}
		}

		/// <summary>Shutdown must continue through dependencies after logging a consumer's disposal failure.</summary>
		[Fact]
		public void DisposeFailureIsLoggedAndDoesNotPreventDependencyCleanup() {
			var trace = new StartupTrace { Failure = Failure.Dispose };
			var sink = new RecordingLogger();
			using var host = CreateHost(trace, sink);
			Running(host.Start<Root<ITrackedDependent<int>>>(ConfiguredStore(trace), allCandidates: false));

			// The logger must remain available while the host reports the disposal failure.
			host.Dispose();

			Assert.Equal(new[] {
				"logger.ready", "settings.validate", "TrackedDependency.construct", "TrackedDependency.init",
				"TrackedDependent.construct", "TrackedDependent.init", "TrackedDependent.dispose failed", "TrackedDependency.dispose"
			}, trace.Events);
			Assert.Contains(sink.Entries, e => e.Kind == LogKind.Error && e.Display.Contains("dispose failure"));
			Print(sink);
		}

		/// <summary>Validation or persistence errors stop startup before constructing services.</summary>
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void ConfigurationFailureStopsServiceConstruction(bool duringSave) {
			var trace = new StartupTrace { Failure = duringSave ? Failure.None : Failure.Validation };
			var sink = new RecordingLogger();
			var store = new InMemoryConfigStore {
				SaveFailure = duringSave ? new InvalidOperationException("save failure") : null
			};
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			store.WriteDefaults(new TrackedSettings(trace));
			using var host = CreateHost(trace, sink);

			var error = Assert.Single(Failed(host.Start<Root<ITrackedDependent<int>>>(
				new TrackingStore(store, trace), allCandidates: false)));
			Assert.Throws<SEBugException>(() => Conf<TrackedSettings>.I);
			Assert.Throws<SEBugException>(() => Conf<LoggerConfiguration>.I);
			Assert.Equal(duringSave ? "IConfigStore.Save" : nameof(TrackedSettings), error.Source);
			var expected = new List<string> { "store.load", "store.read LoggerConfiguration", "logger.ready",
				"store.read TrackedSettings", "settings.validate" };
			if (duringSave) expected.Add("store.save");
			Assert.Equal(expected, trace.Events);
			Assert.Contains(sink.Entries, e => e.Kind == LogKind.Error
				&& e.Display.Contains(duringSave ? "save failure" : "invalid settings"));
			Print(sink);
		}

		/// <summary>A phase-zero failure is reported without reading or constructing other services.</summary>
		[Fact]
		public void LoggerFailureStopsBeforeServiceSettingsAreRead() {
			var trace = new StartupTrace();
			var store = new InMemoryConfigStore();
			// Fail phase zero itself, before the tracked service settings are read.
			store.WriteDefaults(new LoggerConfiguration { LogPath = "", LogToFiles = true });
			store.WriteDefaults(new TrackedSettings(trace));
			var sink = new RecordingLogger();
			using var host = CreateHost(trace, sink);

			var error = Assert.Single(Failed(host.Start<Root<ITrackedDependent<int>>>(new TrackingStore(store, trace), allCandidates: false)));
			Assert.Equal(nameof(LoggerConfiguration), error.Source);
			// The logger still writes to the console, so it is reported ready.
			Assert.Equal(new[] { "store.load", "store.read LoggerConfiguration", "logger.ready" }, trace.Events);
			Print(sink);
		}

		/// <summary>A closure that can't be planned fails after phase zero, before any settings are read or saved.</summary>
		[Fact]
		public void UnplannableRootFailsBeforeServiceSettingsAreRead() {
			var trace = new StartupTrace();
			var sink = new RecordingLogger();
			// Two candidates implement the single dependency, and nothing chooses between them.
			using var host = new ServiceOrchestrator(
				[typeof(DependsOn<IBackend>), typeof(FirstBackend<int>), typeof(SecondBackend<int>)], sink);

			var error = Assert.Single(Failed(host.Start<Root<IDependsOn<IBackend>>>(new TrackingStore(LoggerOnlyStore(), trace), allCandidates: false)));
			Assert.Equal("plan", error.Source);
			Assert.Contains("more than one", error.Exception.Message);
			Assert.Equal(new[] { "store.load", "store.read LoggerConfiguration" }, trace.Events);
			Assert.Contains(sink.Entries, e => e.Kind == LogKind.Error && e.Display.Contains("more than one"));
			Print(sink);
		}

		/// <summary>An external single dependency replaces candidates, stops traversal, and is not disposed by the host.</summary>
		[Fact]
		public void ExternalDependencyStopsTraversalAndIsNotOwned() {
			var sink = new RecordingLogger();
			var external = new ExternalBackend();
			// The two service types would otherwise be an ambiguous single dependency.
			using var host = new ServiceOrchestrator(
				[typeof(DependsOn<IBackend>), typeof(FirstBackend<int>), typeof(SecondBackend<int>)], external, sink);

			Assert.Same(external, Running(host.Start<Root<IDependsOn<IBackend>>>(LoggerOnlyStore(), allCandidates: false)).Service.Dependency);
			host.Dispose();
			Assert.False(external.Disposed);
			Print(sink);
		}

		/// <summary>Interface and collection dependencies reuse initialized service instances, owned and disposed once.</summary>
		[Fact]
		public void DependenciesReuseInitializedInstances() {
			var trace = new StartupTrace();
			var sink = new RecordingLogger();
			// Put the consumer first to prove every collection element is initialized before its constructor.
			using var host = new ServiceOrchestrator(
				[typeof(UsesBackends<int>), typeof(FirstBackend<int>), typeof(SecondBackend<int>),
					typeof(UsesBothRoles<int>), typeof(MultiRoleService<int>)], sink, new RecordingObserver(trace));

			var root = Running(host.Start<DependencyRoot>(LoggerOnlyStore(), allCandidates: false));
			var consumer = root.Backends;
			Assert.True(consumer.DependenciesWereInitialized);
			Assert.Equal(2, consumer.Dependencies.Length);
			Assert.Contains(consumer.Dependencies, d => d is FirstBackend<int> { InitCount: 1 });
			Assert.Contains(consumer.Dependencies, d => d is SecondBackend<int> { InitCount: 1 });
			// A second collection of the same element type reuses the same initialized services.
			Assert.Equal(consumer.Dependencies, root.BackendCollection);
			// Both constructor arguments and the collection must point to the same started object.
			var service = Assert.IsType<MultiRoleService<int>>(root.Roles.First);
			Assert.Same(service, root.Roles.Second);
			Assert.Same(service, Assert.Single(root.RoleCollection));
			Assert.True(service.UnpublishedInInit);
			Assert.Same(service, Service<IFirstRole>.I);
			Assert.Same(service, Service<ISecondRole>.I);
			Assert.Throws<SEBugException>(() => Service<IBackend>.I);
			Assert.Throws<SEBugException>(() => Service<ICoreService>.I);
			Assert.Throws<SEBugException>(() => Service<IDisposable>.I);
			Assert.Single(trace.Events, "MultiRoleService.construct");
			Assert.Single(trace.Events, "MultiRoleService.init");

			host.Dispose();
			Assert.True(service.UnpublishedInDispose);
			Assert.Throws<SEBugException>(() => Service<ISecondRole>.I);
			Assert.Single(trace.Events, "MultiRoleService.dispose");
			Print(sink);
		}

		private sealed record DependencyRoot(IUsesBackends Backends, IEnumerable<IBackend> BackendCollection,
			IUsesBothRoles Roles, IEnumerable<ISecondRole> RoleCollection);

		/// <summary>A concrete type is rejected as a locator argument, not treated as an inactive interface.</summary>
		[Fact]
		public void ServiceLocatorRequiresAnInterface() {
			var error = Assert.Throws<SEBugException>(() => Service<MultiRoleService<int>>.I);
			Assert.Contains("must be an interface", error.Message);
		}

		/// <summary>
		/// A faulty observer (a presentation bug, say) must not stop the server from starting, loading scripts or
		/// disposing its services: what the host does can't depend on whether watching it worked.
		/// </summary>
		[Fact]
		public void AThrowingObserverIsLoggedAndChangesNothing() {
			var trace = new StartupTrace();
			var sink = new RecordingLogger();
			using (var host = new ServiceOrchestrator([typeof(TrackedDependent<int>), typeof(TrackedDependency<int>)], trace, sink,
					new ThrowingObserver(trace))) {
				Running(host.Start<Root<ITrackedDependent<int>>>(ConfiguredStore(trace), allCandidates: false));
				Assert.IsType<ScriptLoadResult<Root<IScriptHelper<int>>>.Loaded>(
					host.LoadScripts<Root<IScriptHelper<int>>>([typeof(ScriptHelper<int>)], allCandidates: false));
			}

			Assert.Equal(new[] { "settings.validate", "TrackedDependency.construct", "TrackedDependency.init",
				"TrackedDependent.construct", "TrackedDependent.init", "ScriptHelper.construct", "ScriptHelper.init",
				"ScriptHelper.dispose", "TrackedDependent.dispose", "TrackedDependency.dispose" }, trace.Events);
			Assert.Contains(sink.Entries, e => e.Kind == LogKind.Error && e.Display.Contains("observer failure"));
		}

		// Throws from every call except the finished steps, which it records.
		private sealed class ThrowingObserver(StartupTrace trace) : IOrchestrationObserver {
			private readonly IOrchestrationObserver recorder = new RecordingObserver(trace);
			public void LoggerReady(ILogger logger) => throw new InvalidOperationException("observer failure");
			public void PhaseStarting(OrchestrationPhase phase) => throw new InvalidOperationException("observer failure");
			public void PhaseFinished(OrchestrationPhase phase, TimeSpan elapsed, bool succeeded) =>
				throw new InvalidOperationException("observer failure");
			public void StepStarting(Type service, ServiceStep step) => throw new InvalidOperationException("observer failure");
			public void StepFinished(Type service, ServiceStep step, TimeSpan elapsed, bool succeeded) =>
				recorder.StepFinished(service, step, elapsed, succeeded);
		}

		/// <summary>Only one external logger can be the phase-zero sink.</summary>
		[Fact]
		public void RejectsTwoExternalLoggers() {
			Assert.Throws<ArgumentException>(() => new ServiceOrchestrator([], new RecordingLogger(), new RecordingLogger()));
		}

		/// <summary>Only one external observer can observe the host.</summary>
		[Fact]
		public void RejectsTwoExternalObservers() {
			var trace = new StartupTrace();
			Assert.Throws<ArgumentException>(() => new ServiceOrchestrator([], new RecordingObserver(trace), new RecordingObserver(trace)));
		}

		/// <summary>A settings candidate must be a concrete, non-generic settings class.</summary>
		[Theory]
		[InlineData(typeof(TrackedDependency<int>))]
		[InlineData(typeof(ICoreSettings))]
		public void RejectsAnInvalidSettingsCandidate(Type candidate) {
			Assert.Throws<ArgumentException>(() => new ServiceOrchestrator([], settingsCandidates: [candidate]));
		}

		private static TRoot Running<TRoot>(StartupResult<TRoot> result) =>
			Assert.IsType<StartupResult<TRoot>.Running>(result).Root;

		private static IReadOnlyList<StartupError> Failed<TRoot>(StartupResult<TRoot> result) =>
			Assert.IsType<StartupResult<TRoot>.Failed>(result).Errors;

		private static IReadOnlyList<StartupError> Failed<TRoot>(ScriptLoadResult<TRoot> result) =>
			Assert.IsType<ScriptLoadResult<TRoot>.Failed>(result).Errors;

		private static ServiceOrchestrator CreateHost(StartupTrace trace, RecordingLogger sink) =>
			new([typeof(TrackedDependent<int>), typeof(TrackedDependency<int>)], trace, sink, new RecordingObserver(trace));

		private static InMemoryConfigStore LoggerOnlyStore() {
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			return store;
		}

		private static InMemoryConfigStore ConfiguredStore(StartupTrace trace) {
			var store = LoggerOnlyStore();
			store.WriteDefaults(new TrackedSettings(trace));
			return store;
		}

		private void Print(RecordingLogger sink) {
			foreach (var entry in sink.Entries) {
				output.WriteLine($"{entry.Kind}: {entry.Display}");
			}
		}
	}
}
