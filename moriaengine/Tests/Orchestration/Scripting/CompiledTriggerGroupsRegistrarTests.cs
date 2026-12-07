using System;
using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.Orchestration.Scripting {
	// The only CompiledTriggerGroup with a public parameterless constructor in the test assembly; its defname is its type name.
	public sealed class TestCompiledTriggerGroup : CompiledTriggerGroup {
		public override object Run(object self, TriggerKey tk, ScriptArgs sa) => "ran";
	}

	public sealed class TestCompiledSpeech : CompiledSpeech {
		protected override SpeechResult Handle(AbstractCharacter listener, SpeechArgs speechArgs) => SpeechResult.ActedUponExclusively;

		protected override SpeechResult TryHandle(AbstractCharacter listener, SpeechArgs speechArgs) => this.Handle(listener, speechArgs);
	}

	public sealed class TestHandWrittenSpeech() : AbstractSpeech(Name) {
		internal const string Name = "spk_di_compiled_speech";

		protected override SpeechResult Handle(AbstractCharacter listener, SpeechArgs speechArgs) => SpeechResult.IgnoredOrActedUpon;

		protected override SpeechResult TryHandle(AbstractCharacter listener, SpeechArgs speechArgs) => this.Handle(listener, speechArgs);
	}

	[Collection(EngineCollection.Name)]
	public sealed class CompiledTriggerGroupsRegistrarTests {
		private const string Name = nameof(TestCompiledTriggerGroup);
		private static readonly Type[] Scripts = [typeof(ScriptsClassManager), typeof(CompiledTriggerGroupsRegistrar)];

		/// <summary>A script load registers the scanned groups and speech; unloading removes them.</summary>
		[Fact]
		public void LoadedGroupsAreFoundAndRemovedOnUnload() {
			using var host = Host(out var scripts, out _);

			Assert.IsType<ScriptLoadResult<object>.Loaded>(host.LoadScripts<object>(Scripts, allCandidates: true, ScriptsOfThisAssembly()));
			var group = Assert.IsType<TestCompiledTriggerGroup>(scripts.Find(Name.ToUpperInvariant()));
			Assert.Equal("ran", group.Run(null, TriggerKey.Acquire("any"), null));
			Assert.IsType<TestCompiledSpeech>(AbstractSpeech.GetByDefname(nameof(TestCompiledSpeech)));
			Assert.IsType<TestHandWrittenSpeech>(AbstractSpeech.GetByDefname(TestHandWrittenSpeech.Name));

			host.UnloadScripts();
			Assert.Null(scripts.Find(Name));
			Assert.Null(AbstractSpeech.GetByDefname(nameof(TestCompiledSpeech)));
			Assert.Null(AbstractSpeech.GetByDefname(TestHandWrittenSpeech.Name));
		}

		/// <summary>The core's groups are registered at start, survive a script load and unload, and go when the core stops.</summary>
		[Fact]
		public void CoreGroupsStayAcrossScriptReloads() {
			// Here the test assembly is a core assembly, so its group belongs to the core scanner.
			using var host = Host(out var scripts, out _, typeof(TestCompiledTriggerGroup).Assembly);
			var group = Assert.IsType<TestCompiledTriggerGroup>(scripts.Find(Name));

			Assert.IsType<ScriptLoadResult<object>.Loaded>(host.LoadScripts<object>(Scripts, allCandidates: true, new ScriptAssemblies([])));
			host.UnloadScripts();
			Assert.Same(group, scripts.Find(Name));

			host.Dispose();
			Assert.Null(scripts.Find(Name));
		}

		/// <summary>A group whose name is taken is logged and skipped without failing the load or removing the earlier script.</summary>
		[Fact]
		public void TakenNameIsLoggedAndKeepsTheEarlierScript() {
			using var host = Host(out var scripts, out var logger);
			var earlier = new ScriptedTriggerGroup(Name);
			Assert.True(scripts.TryAdd(Name, earlier));

			Assert.IsType<ScriptLoadResult<object>.Loaded>(host.LoadScripts<object>(Scripts, allCandidates: true, ScriptsOfThisAssembly()));

			Assert.Contains(logger.Entries, entry => entry.Kind == LogKind.Error
				&& entry.Display.Contains(Name) && entry.Display.Contains("already exists"));
			host.UnloadScripts();
			Assert.Same(earlier, scripts.Find(Name));
			scripts.Remove(Name, earlier);
		}

		private static ServiceOrchestrator Host(out IScriptCatalog scripts, out RecordingLogger logger, params System.Reflection.Assembly[] core) {
			logger = new RecordingLogger();
			var host = new ServiceOrchestrator(
				[typeof(CoreClassManager), typeof(ScriptCatalog), typeof(TriggerGroupCatalog), typeof(CoreCompiledTriggerGroupsRegistrar)],
				new CoreAssemblies([typeof(TriggerGroup).Assembly, .. core]), logger);
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			scripts = Assert.IsType<StartupResult<Root<IScriptCatalog>>.Running>(
				host.Start<Root<IScriptCatalog>>(store, allCandidates: true)).Root.Service;
			return host;
		}

		private static ScriptAssemblies ScriptsOfThisAssembly() => new([typeof(TestCompiledTriggerGroup).Assembly]);
	}
}
