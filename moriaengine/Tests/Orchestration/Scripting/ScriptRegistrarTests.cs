using System;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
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
			registrar.TryAddTriggerGroup(new TestBootstrappedSpeech(First));
			registrar.TryAddTriggerGroup(new TestBootstrappedSpeech(Second));
		}

		protected override SpeechResult Handle(AbstractCharacter listener, SpeechArgs speechArgs) => SpeechResult.IgnoredOrActedUpon;

		protected override SpeechResult TryHandle(AbstractCharacter listener, SpeechArgs speechArgs) => this.Handle(listener, speechArgs);
	}

	public sealed class TestInheritedBootstrapSpeech : TestBootstrappedSpeech {
		private TestInheritedBootstrapSpeech() : base("spk_di_bootstrap_inherited") { }
	}

	[Collection(EngineCollection.Name)]
	public sealed class ScriptRegistrarTests {
		private static readonly Type[] Scripts = [typeof(ScriptsClassManager), typeof(ScriptRegistrar)];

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

		/// <summary>A taken name is logged and skipped; the earlier script stays and unload leaves it alone.</summary>
		[Fact]
		public void TakenNameIsLoggedAndKeepsTheEarlierScript() {
			using var host = Host(out var scripts, out var log);
			var earlier = new ScriptedTriggerGroup(TestBootstrappedSpeech.First);
			Assert.True(scripts.TryAdd(TestBootstrappedSpeech.First, earlier));

			Assert.IsType<ScriptLoadResult<object>.Loaded>(host.LoadScripts<object>(Scripts, allCandidates: true, ScriptsOfThisAssembly()));
			Assert.Contains(log.Entries, entry => entry.Kind == LogKind.Error
				&& entry.Display.Contains(TestBootstrappedSpeech.First) && entry.Display.Contains("already exists"));
			Assert.NotNull(AbstractSpeech.GetByDefname(TestBootstrappedSpeech.Second));

			host.UnloadScripts();
			Assert.Same(earlier, scripts.Find(TestBootstrappedSpeech.First));
			scripts.Remove(TestBootstrappedSpeech.First, earlier);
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
	}
}
