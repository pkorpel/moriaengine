using System;
using SteamEngine.Common;
using System.Collections.Generic;
using System.Linq;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;
using static SteamEngine.Tests.Orchestration.GraphTestServices;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.Orchestration {
	public sealed class ServiceGraphTests {
		/// <summary>
		/// Plans only the root's closure, dependencies before consumers whatever the input order.
		/// Broken candidates outside the closure (a cycle, two constructors) are never inspected.
		/// </summary>
		[Fact]
		public void PlansOnlyTheRootClosureInDependencyOrder() {
			var plan = Plan<Root<IDependsOn<IBackend>>>(
				typeof(CycleA<int>), typeof(CycleB<int>), typeof(MultipleConstructors<int>),
				typeof(DependsOn<IBackend>), typeof(FirstBackend<int>));

			Assert.Equal(new[] { typeof(FirstBackend<int>), typeof(DependsOn<IBackend>) }, plan);
		}

		/// <summary>Open generic service definitions cannot be activated and are skipped during assembly discovery.</summary>
		[Fact]
		public void DiscoverySkipsOpenGenericServices() {
			var candidates = ServiceOrchestrator.DiscoverCore(typeof(GraphTestServices).Assembly);

			Assert.DoesNotContain(typeof(DependsOn<>), candidates);
		}

		/// <summary>Shared settings are loaded once, while logger settings remain part of phase zero.</summary>
		[Fact]
		public void ListsEachClosureSettingsTypeOnceAndLeavesLoggerToPhaseZero() {
			var plan = Create(typeof(NeedsSettings<int>), typeof(NeedsSettings<string>), typeof(LoggerService))
				.PlanFor(typeof(Root<INeedsSettings<int>, INeedsSettings<string>>), allCandidates: false);

			Assert.Equal(new[] { typeof(SharedSettings) }, plan.SettingsTypes);
			Assert.DoesNotContain(plan.Services, service => service.Type == typeof(LoggerService));
		}

		/// <summary>Only an external collection replaces the candidate list; the logger can supply its own collection.</summary>
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void PlansCollectionsFromCandidatesOrAnExplicitCollection(bool supplyCollection) {
			var logger = new RecordingLogger();
			var external = new ExternalBackend();
			IEnumerable<IBackend> collection = new[] { external };
			var graph = new ServiceGraph(
				[typeof(UsesBackends<int>), typeof(SecondBackend<int>), typeof(FirstBackend<int>)],
				logger, [supplyCollection ? collection : external]);

			var plan = graph.PlanFor(typeof(Root<IUsesBackends, IEnumerable<ILogger>>), allCandidates: false);
			var consumer = plan.Services.Single(service => service.Type == typeof(UsesBackends<int>));
			if (supplyCollection) {
				Assert.Same(collection, Assert.IsType<InstanceDependency>(Assert.Single(consumer.Arguments)).Value);
				Assert.Single(plan.Services);
			} else {
				var dependencies = Assert.IsType<CollectionDependency>(Assert.Single(consumer.Arguments));
				Assert.Empty(dependencies.Instances);
				Assert.Equal(new[] { typeof(SecondBackend<int>), typeof(FirstBackend<int>) }, dependencies.Services);
				Assert.Equal(dependencies.Services.Append(typeof(UsesBackends<int>)),
					plan.Services.Select(service => service.Type));
			}
			var loggers = Assert.IsType<CollectionDependency>(plan.Root.Arguments[1]);
			Assert.Same(logger, Assert.Single(loggers.Instances));
			Assert.Empty(loggers.Services);
		}

		/// <summary>A supplied single dependency takes precedence and stops traversal into candidate services.</summary>
		[Fact]
		public void ExternalDependencyStopsTraversal() {
			var external = new ExternalBackend();
			var graph = new ServiceGraph(
				[typeof(DependsOn<IBackend>), typeof(FirstBackend<int>), typeof(SecondBackend<int>)],
				new RecordingLogger(), [external]);

			var plan = graph.PlanFor(typeof(Root<IDependsOn<IBackend>>), allCandidates: false);
			var consumer = Assert.Single(plan.Services);
			Assert.Equal(typeof(DependsOn<IBackend>), consumer.Type);
			Assert.Same(external, Assert.IsType<InstanceDependency>(Assert.Single(consumer.Arguments)).Value);
		}

		/// <summary>A missing single dependency or empty collection fails during planning.</summary>
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void RejectsMissingDependencies(bool collection) {
			var error = Assert.Throws<InvalidOperationException>(() => {
				if (collection) Plan<Root<IUsesBackends>>(typeof(UsesBackends<int>));
				else Plan<Root<IDependsOn<string>>>(typeof(DependsOn<string>));
			});
			Assert.Contains(collection ? "(dependencies), but no service implements" : "which no service implements",
				error.Message);
		}

		/// <summary>A singular dependency with several matching candidates or externals requires an explicit choice.</summary>
		[Fact]
		public void RejectsAmbiguousDependencies() {
			var services = Assert.Throws<InvalidOperationException>(() => Plan<Root<IDependsOn<IBackend>>>(
				typeof(DependsOn<IBackend>), typeof(FirstBackend<int>), typeof(SecondBackend<int>)));
			Assert.Contains("more than one of the services", services.Message);

			var externals = Assert.Throws<InvalidOperationException>(() =>
				new ServiceGraph([], new RecordingLogger(), [new ExternalBackend(), new ExternalBackend()])
					.PlanFor(typeof(Root<IBackend>), allCandidates: false));
			Assert.Contains("more than one of the externals", externals.Message);
		}

		/// <summary>The graph detects cycles through single dependencies or collections containing the consumer.</summary>
		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void RejectsCycles(bool throughCollection) {
			var error = Assert.Throws<InvalidOperationException>(() => {
				if (throughCollection) Plan<Root<IBackend>>(typeof(EnumerableCycle<int>));
				else Plan<Root<ICycleA<int>>>(typeof(CycleA<int>), typeof(CycleB<int>));
			});
			Assert.Contains("Dependency cycle", error.Message);
		}

		/// <summary>Planning rejects a needed service with no unique constructor, and a root that is itself a service.</summary>
		[Fact]
		public void RejectsServicesWithMultipleConstructorsAndServiceRoots() {
			var constructors = Assert.Throws<ArgumentException>(() =>
				Plan<Root<IMultipleConstructors>>(typeof(MultipleConstructors<int>)));
			Assert.Contains("exactly one constructor", constructors.Message);

			var root = Assert.Throws<ArgumentException>(() => Plan<FirstBackend<int>>(typeof(FirstBackend<int>)));
			Assert.Contains("not a root", root.Message);
		}

		/// <summary>Dependencies must name service interfaces, including when asking for a collection.</summary>
		[Theory]
		[InlineData(typeof(Root<FirstBackend<int>>))]
		[InlineData(typeof(Root<IEnumerable<FirstBackend<int>>>))]
		public void RejectsConcreteServiceDependencies(Type root) {
			var graph = Create(typeof(FirstBackend<int>));
			var error = Assert.Throws<InvalidOperationException>(() => graph.PlanFor(root, allCandidates: false));
			Assert.Contains("depend on a service interface", error.Message);
		}

		private static ServiceGraph Create(params Type[] candidates) => new(candidates, new RecordingLogger(), []);

		private static IReadOnlyList<Type> Plan<TRoot>(params Type[] candidates) =>
			Create(candidates).PlanFor(typeof(TRoot), allCandidates: false).Services.Select(service => service.Type).ToList();

		private sealed class SharedSettings : ICoreSettings {
			public void Validate() { }
		}

		// Closed types are supplied to the graph; assembly discovery skips these open generic definitions.
		private interface INeedsSettings<T> { }

		private sealed class NeedsSettings<T> : ICoreService, INeedsSettings<T> {
			public NeedsSettings(SharedSettings settings, LoggerConfiguration loggerSettings) { }
			public void Init() { }
		}

		private interface ICycleA<T> { }
		private interface ICycleB<T> { }

		private sealed class CycleA<T> : ICoreService, ICycleA<T> {
			public CycleA(ICycleB<T> dependency) { }
			public void Init() { }
		}

		private sealed class CycleB<T> : ICoreService, ICycleB<T> {
			public CycleB(ICycleA<T> dependency) { }
			public void Init() { }
		}

		private sealed class EnumerableCycle<T> : ICoreService, IBackend {
			public EnumerableCycle(IEnumerable<IBackend> dependencies) { }
			public bool Initialized => false;
			public void Init() { }
		}

		private interface IMultipleConstructors { }

		private sealed class MultipleConstructors<T> : ICoreService, IMultipleConstructors {
			public MultipleConstructors() { }
			public MultipleConstructors(int value) { }
			public void Init() { }
		}
	}

	// Shared with the host tests: open generic service definitions do not become discovered services.
	internal static class GraphTestServices {
		internal interface IBackend {
			bool Initialized { get; }
		}

		internal sealed class ExternalBackend : IBackend, IDisposable {
			internal bool Disposed { get; private set; }
			public bool Initialized => true;
			public void Dispose() => Disposed = true;
		}

		internal interface IDependsOn<T> {
			T Dependency { get; }
		}

		internal sealed class DependsOn<T> : ICoreService, IDependsOn<T> {
			public T Dependency { get; }
			public DependsOn(T dependency) => Dependency = dependency;
			public void Init() { }
		}

		internal interface IUsesBackends {
			IBackend[] Dependencies { get; }
			bool DependenciesWereInitialized { get; }
		}

		internal sealed class UsesBackends<T> : ICoreService, IUsesBackends {
			public IBackend[] Dependencies { get; }
			public bool DependenciesWereInitialized { get; }

			/// <summary>Captures dependency readiness during construction, before this consumer starts.</summary>
			public UsesBackends(IEnumerable<IBackend> dependencies) {
				Dependencies = dependencies.ToArray();
				DependenciesWereInitialized = Dependencies.All(dependency => dependency.Initialized);
			}

			public void Init() { }
		}

		internal sealed class FirstBackend<T> : ICoreService, IBackend {
			internal int InitCount { get; private set; }
			public bool Initialized => InitCount > 0;
			public void Init() => InitCount++;
		}

		internal sealed class SecondBackend<T> : ICoreService, IBackend {
			internal int InitCount { get; private set; }
			public bool Initialized => InitCount > 0;
			public void Init() => InitCount++;
		}
	}
}
