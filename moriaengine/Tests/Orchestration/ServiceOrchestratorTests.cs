using System;
using System.Collections.Generic;
using System.Linq;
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
				settingsCandidates: [typeof(StandaloneSettings), typeof(LoggerConfiguration)], trace, sink);
			Assert.Throws<SEBugException>(() => Conf<TrackedSettings>.I);
			// Service settings must be read with the phase-zero logger already initialized.
			store.BeforeRead = type => {
				if (type == typeof(TrackedSettings)) {
					Assert.Contains(sink.Entries, e => e.Message?.ToString() == "LoggerService phase-zero init completed");
				}
			};

			var root = Running(host.Start<Root<TrackedDependent<int>, ILogger>>(store, allCandidates));
			var dependent = root.First;
			Assert.Same(innerStore.Read(typeof(TrackedSettings)), dependent.Settings);
			Assert.Same(dependent.Settings, Conf<TrackedSettings>.Instance);
			Assert.Same(innerStore.Read(typeof(LoggerConfiguration)), Conf<LoggerConfiguration>.I);
			Assert.Same(root.Second, dependent.Logger);
			Assert.Contains(sink.Entries, e => e.Message?.ToString() == "Dependent initialized." && e.Indentation == "\t");
			var expected = new List<string> { "store.load", "store.read LoggerConfiguration" };
			if (allCandidates) expected.AddRange(["store.read UnrelatedSettings", "unrelated.validate"]);
			expected.AddRange(["store.read TrackedSettings", "settings.validate"]);
			// Logger settings stay with phase 0, even when they are also a settings candidate.
			if (allCandidates) expected.AddRange(["store.read StandaloneSettings", "standalone.validate"]);
			expected.Add("store.save");
			if (allCandidates) expected.Add("unrelated.construct");
			expected.AddRange(["dependency.construct", "dependency.init", "dependent.construct", "dependent.init"]);
			Assert.Equal(expected, trace.Events);
			if (allCandidates) {
				Assert.Same(innerStore.Read(typeof(StandaloneSettings)), Conf<StandaloneSettings>.I);
			} else {
				Assert.Throws<SEBugException>(() => Conf<StandaloneSettings>.I);
			}

			// A second start is refused, and repeated disposal must not dispose anything twice.
			Assert.Throws<InvalidOperationException>(() => host.Start<Root<TrackedDependent<int>>>(store, allCandidates: false));
			trace.Events.Clear();
			host.Dispose();
			host.Dispose();
			Assert.Equal(new[] { "dependent.dispose", "dependency.dispose" }, trace.Events);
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
				Assert.IsType<StartupResult<Root<TrackedDependent<int>>>.DefaultsWritten>(
					first.Start<Root<TrackedDependent<int>>>(new TrackingStore(store, trace), allCandidates: false));
				Assert.Equal(new[] { "store.load", "store.read LoggerConfiguration", "store.read TrackedSettings",
					"settings.validate", "store.save" }, trace.Events);
			}

			trace.Events.Clear();
			using var second = CreateHost(trace, new RecordingLogger());
			Running(second.Start<Root<TrackedDependent<int>>>(store, allCandidates: false));
			Assert.Contains("dependent.init", trace.Events);
		}

		/// <summary>A failed constructor has no instance to dispose; a failed Init does, and neither starts dependents.</summary>
		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void ConstructorOrInitFailureStopsStartupAndDisposesConstructedServices(bool inConstructor) {
			var trace = new StartupTrace { Failure = inConstructor ? Failure.Constructor : Failure.Init };
			var sink = new RecordingLogger();
			using var host = new ServiceOrchestrator(
				[typeof(Downstream<int>), typeof(TrackedDependent<int>), typeof(TrackedDependency<int>)], trace, sink);

			var error = Assert.Single(Failed(host.Start<Root<Downstream<int>>>(ConfiguredStore(trace), allCandidates: false)));
			// Only successfully constructed instances enter the disposal list; downstream never starts.
			var expected = inConstructor
				? new[] { "settings.validate", "dependency.construct", "dependency.init", "dependent.construct", "dependency.dispose" }
				: new[] { "settings.validate", "dependency.construct", "dependency.init", "dependent.construct",
					"dependent.init", "dependent.dispose", "dependency.dispose" };
			Assert.Equal(expected, trace.Events);
			Assert.Equal(inConstructor ? "TrackedDependent`1.constructor" : "TrackedDependent`1.Init", error.Source);
			Assert.Equal(inConstructor ? "constructor failure" : "init failure", error.Exception.Message);
			Assert.Contains(sink.Entries, e => e.Kind == LogKind.Error && e.Display.Contains(error.Exception.Message));
			Assert.Throws<SEBugException>(() => Conf<TrackedSettings>.I);
			Print(sink);
		}

		/// <summary>A rejected second owner cannot remove settings registered by the running host.</summary>
		[Fact]
		public void ConfRegistrationRejectsAnotherHostWithoutUnregisteringTheOwner() {
			var trace = new StartupTrace();
			using var first = CreateHost(trace, new RecordingLogger());
			var store = ConfiguredStore(trace);
			var settings = (TrackedSettings) store.Read(typeof(TrackedSettings));
			Running(first.Start<Root<TrackedSettings>>(store, allCandidates: false));
			Assert.Same(settings, Conf<TrackedSettings>.Instance);

			using var second = CreateHost(new StartupTrace(), new RecordingLogger());
			var result = second.Start<Root<TrackedSettings>>(ConfiguredStore(new StartupTrace()), allCandidates: false);
			var error = Assert.Single(Failed(result));
			Assert.Equal("settings registration", error.Source);
			Assert.Same(settings, Conf<TrackedSettings>.I);

			second.Dispose();
			Assert.Same(settings, Conf<TrackedSettings>.Instance);
		}

		/// <summary>Shutdown must continue through dependencies after logging a consumer's disposal failure.</summary>
		[Fact]
		public void DisposeFailureIsLoggedAndDoesNotPreventDependencyCleanup() {
			var trace = new StartupTrace { Failure = Failure.Dispose };
			var sink = new RecordingLogger();
			using var host = CreateHost(trace, sink);
			Running(host.Start<Root<TrackedDependent<int>>>(ConfiguredStore(trace), allCandidates: false));

			// The logger must remain available while the host reports the disposal failure.
			host.Dispose();

			Assert.Equal(new[] {
				"settings.validate", "dependency.construct", "dependency.init", "dependent.construct", "dependent.init",
				"dependent.dispose", "dependency.dispose"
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

			var error = Assert.Single(Failed(host.Start<Root<TrackedDependent<int>>>(
				new TrackingStore(store, trace), allCandidates: false)));
			Assert.Throws<SEBugException>(() => Conf<TrackedSettings>.I);
			Assert.Throws<SEBugException>(() => Conf<LoggerConfiguration>.I);
			Assert.Equal(duringSave ? "IConfigStore.Save" : nameof(TrackedSettings), error.Source);
			var expected = new List<string> { "store.load", "store.read LoggerConfiguration",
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

			var error = Assert.Single(Failed(host.Start<Root<TrackedDependent<int>>>(new TrackingStore(store, trace), allCandidates: false)));
			Assert.Equal(nameof(LoggerConfiguration), error.Source);
			Assert.Equal(new[] { "store.load", "store.read LoggerConfiguration" }, trace.Events);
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

			var error = Assert.Single(Failed(host.Start<Root<DependsOn<IBackend>>>(new TrackingStore(LoggerOnlyStore(), trace), allCandidates: false)));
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

			Assert.Same(external, Running(host.Start<Root<DependsOn<IBackend>>>(LoggerOnlyStore(), allCandidates: false)).Service.Dependency);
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
					typeof(UsesBothRoles<int>), typeof(MultiRoleService<int>)], trace, sink);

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
			Assert.Equal(new[] { "roles.construct", "roles.init" }, trace.Events);

			host.Dispose();
			Assert.Equal(new[] { "roles.construct", "roles.init", "roles.dispose" }, trace.Events);
			Print(sink);
		}

		private sealed record DependencyRoot(UsesBackends<int> Backends, IEnumerable<IBackend> BackendCollection,
			UsesBothRoles<int> Roles, IEnumerable<ISecondRole> RoleCollection);

		/// <summary>Only one external logger can be the phase-zero sink.</summary>
		[Fact]
		public void RejectsTwoExternalLoggers() {
			Assert.Throws<ArgumentException>(() => new ServiceOrchestrator([], new RecordingLogger(), new RecordingLogger()));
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

		private static ServiceOrchestrator CreateHost(StartupTrace trace, RecordingLogger sink) =>
			new([typeof(TrackedDependent<int>), typeof(TrackedDependency<int>)], trace, sink);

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
