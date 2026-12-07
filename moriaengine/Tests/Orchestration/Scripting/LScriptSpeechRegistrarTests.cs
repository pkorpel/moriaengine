using System;
using SteamEngine.Common;
using System.IO;
using System.Linq;
using System.Text;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Scripting.Speech;
using SteamEngine.Tests.Fixtures;
using Xunit;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.Orchestration.Scripting {
	[Collection(EngineCollection.Name)]
	public sealed class LScriptSpeechRegistrarTests {
		private const string Name = "spk_di_speech";
		private const string SpeechFile = "speech.scp";

		/// <summary>Text speech keeps its identity on edit and deletion, and unregisters when its generation unloads.</summary>
		[Fact]
		public void TextSpeechKeepsItsIdentityOnResyncAndGoesOnUnload() {
			using var host = Start(out var loader, out _);
			loader.LoadFiles([Parse(SpeechFile, $"[Speech {Name}]\nON=*hello*\nreturn 1")], ScriptLoadingRoute.FullLoad);
			var speech = Assert.IsType<ScriptedSpeech>(AbstractSpeech.GetByDefname(Name));

			loader.Resync([Parse(SpeechFile, $"[SpeechDef {Name.ToUpperInvariant()}]\nON=*bye*\nreturn 0")], []);
			Assert.Same(speech, AbstractSpeech.GetByDefname(Name));
			Assert.False(speech.IsUnloaded);

			loader.Resync([], [SpeechFile]);
			Assert.Same(speech, AbstractSpeech.GetByDefname(Name));
			Assert.True(speech.IsUnloaded);

			host.UnloadScripts();
			Assert.Null(AbstractSpeech.GetByDefname(Name));
		}

		/// <summary>A text speech cannot replace a real compiled speech, and unload leaves that speech alone.</summary>
		[Fact]
		public void NameHeldByCompiledSpeechIsLoggedAndKept() {
			using var host = Start(out var loader, out var log);
			var compiled = new TestHandWrittenSpeech();
			Assert.True(Service<ITriggerGroupCatalog>.I.TryAdd(compiled));

			loader.LoadFiles([Parse(SpeechFile, $"[Speech {compiled.Defname}]\nON=*hello*\nreturn 1")], ScriptLoadingRoute.FullLoad);

			Assert.Contains(log.Entries, entry => entry.Kind == LogKind.Error && entry.File == SpeechFile
				&& entry.Display.Contains("already exists"));
			host.UnloadScripts();
			Assert.Same(compiled, AbstractSpeech.GetByDefname(compiled.Defname));
		}

		/// <summary>Starts the speech handler with empty core catalogs.</summary>
		private static ServiceOrchestrator Start(out IScriptSectionLoader loader, out RecordingLogger log) {
			log = new RecordingLogger();
			var host = new ServiceOrchestrator([typeof(ScriptCatalog), typeof(TriggerGroupCatalog)], log);
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			Assert.IsType<StartupResult<object>.Running>(host.Start<object>(store, allCandidates: true));

			loader = Assert.IsType<ScriptLoadResult<Root<IScriptSectionLoader>>.Loaded>(
				host.LoadScripts<Root<IScriptSectionLoader>>([typeof(ScriptSectionLoader), typeof(LScriptSpeechRegistrar)],
					allCandidates: false)).Root.Service;
			return host;
		}

		private static ParsedScriptFile Parse(string file, string text) {
			using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(text)));
			return new ParsedScriptFile(file, PropsFileParser.Load(file, reader, _ => false, false).ToArray());
		}
	}
}
