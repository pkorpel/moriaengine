using System;
using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Scripting.TriggerGroups;
using SteamEngine.Tests.Fixtures;
using Xunit;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.Orchestration.Scripting {
	// Registers two named instances; its subclass inherits the implementation, which must not run again for it.
	public class TestBootstrappedSpeech : AbstractSpeech, IScriptBootstrap {
		internal const string First = "spk_di_bootstrap_first";
		internal const string Second = "spk_di_bootstrap_second";

		protected TestBootstrappedSpeech(string name) : base(name) { }

		public static void Bootstrap(IScriptRegistrar registrar) {
			registrar.Register(new TestBootstrappedSpeech(First));
			registrar.Register(new TestBootstrappedSpeech(Second));
		}

		protected override SpeechResult Handle(AbstractCharacter listener, SpeechArgs speechArgs) => SpeechResult.IgnoredOrActedUpon;

		protected override SpeechResult TryHandle(AbstractCharacter listener, SpeechArgs speechArgs) => this.Handle(listener, speechArgs);
	}

	public sealed class TestInheritedBootstrapSpeech : TestBootstrappedSpeech {
		private TestInheritedBootstrapSpeech() : base("spk_di_bootstrap_inherited") { }
	}

	[Collection(EngineCollection.Name)]
	public sealed class ScriptRegistrarTests {
		private static readonly Type[] Scripts = [typeof(ScriptsClassManager), typeof(CompiledTriggerGroupsRegistrar), typeof(ScriptRegistrar)];

		/// <summary>Trigger groups and speeches register through the injected compiled-group owner.</summary>
		[Fact]
		public void TriggerGroupRegistrationUsesInjectedOwner() {
			var owner = new RecordingGroupRegistrar();
			var registrar = new ScriptRegistrar(null, owner);
			var group = new TestCompiledTriggerGroup();
			var speech = new ScriptedSpeech("spk_registrar_test");

			registrar.Register(group);
			Assert.Same(group, owner.Group);
			registrar.Register(speech);
			Assert.Same(speech, owner.Group);
		}

		/// <summary>Bootstrap runs once per implementing type; what it registered goes when the scripts unload.</summary>
		[Fact]
		public void BootstrappedScriptsAreRegisteredAndRemovedOnUnload() {
			using var host = Host(out var scripts, out var log);

			Assert.IsType<ScriptLoadResult<object>.Loaded>(host.LoadScripts<object>(Scripts, allCandidates: true, ScriptsOfThisAssembly()));
			var first = Assert.IsType<TestBootstrappedSpeech>(AbstractSpeech.GetByDefname(TestBootstrappedSpeech.First));
			Assert.NotSame(first, AbstractSpeech.GetByDefname(TestBootstrappedSpeech.Second));
			Assert.DoesNotContain(log.Entries, entry => entry.Kind == LogKind.Error);

			host.UnloadScripts();
			Assert.Null(scripts.Find(TestBootstrappedSpeech.First));
			Assert.Null(scripts.Find(TestBootstrappedSpeech.Second));
		}

		/// <summary>Registering a compiled group with an occupied name throws and leaves its existing owner intact.</summary>
		[Fact]
		public void DuplicateCompiledGroupThrows() {
			using var host = Host(out var scripts, out _);
			var loaded = Assert.IsType<ScriptLoadResult<Root<ICompiledTriggerGroupsRegistrar>>.Loaded>(
				host.LoadScripts<Root<ICompiledTriggerGroupsRegistrar>>(Scripts, allCandidates: true, ScriptsOfThisAssembly()));
			var existing = scripts.Find(nameof(TestCompiledTriggerGroup));

			var error = Assert.Throws<InvalidOperationException>(() => loaded.Root.Service.Register(new TestCompiledTriggerGroup()));
			Assert.Contains(nameof(TestCompiledTriggerGroup), error.Message);
			Assert.IsType<TestCompiledTriggerGroup>(existing);
			Assert.Same(existing, scripts.Find(nameof(TestCompiledTriggerGroup)));
		}

		/// <summary>A duplicate fails the load, rolls back earlier additions, and keeps the preexisting script.</summary>
		[Fact]
		public void TakenNameFailsLoadAndRollsBackRegistrations() {
			using var host = Host(out var scripts, out var log);
			var earlier = new ScriptedTriggerGroup(TestBootstrappedSpeech.Second);
			Assert.True(scripts.TryAdd(TestBootstrappedSpeech.Second, earlier));

			var result = host.LoadScripts<object>(Scripts, allCandidates: true, ScriptsOfThisAssembly());
			var failed = Assert.IsType<ScriptLoadResult<object>.Failed>(result);
			Assert.Contains(failed.Errors, error => error.Exception is InvalidOperationException
				&& error.Exception.Message.Contains(TestBootstrappedSpeech.Second));
			Assert.Contains(log.Entries, entry => entry.Kind == LogKind.Error
				&& entry.Display.Contains(TestBootstrappedSpeech.Second));

			host.UnloadScripts();
			Assert.Null(scripts.Find(TestBootstrappedSpeech.First));
			Assert.Null(scripts.Find(nameof(TestCompiledTriggerGroup)));
			Assert.Same(earlier, scripts.Find(TestBootstrappedSpeech.Second));
			scripts.Remove(TestBootstrappedSpeech.Second, earlier);
		}

		private static ServiceOrchestrator Host(out IScriptCatalog scripts, out RecordingLogger logger) {
			logger = new RecordingLogger();
			var host = new ServiceOrchestrator([typeof(CoreClassManager), typeof(ScriptCatalog), typeof(TriggerGroupCatalog)],
				new CoreAssemblies([typeof(TriggerGroup).Assembly]), logger);
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			scripts = Assert.IsType<StartupResult<Root<IScriptCatalog>>.Running>(
				host.Start<Root<IScriptCatalog>>(store, allCandidates: true)).Root.Service;
			return host;
		}

		private static ScriptAssemblies ScriptsOfThisAssembly() => new([typeof(TestBootstrappedSpeech).Assembly]);

		private sealed class RecordingGroupRegistrar : ICompiledTriggerGroupsRegistrar {
			public TriggerGroup Group { get; private set; }
			public void Register(TriggerGroup group) => this.Group = group;
		}
	}
}
