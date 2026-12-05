using System;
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
	public sealed class LScriptSpeechServiceTests {
		private const string Name = "spk_di_speech";
		private const string StubFile = "stub.def";
		private const string SpeechFile = "speech.scp";

		/// <summary>Both speech kinds keep their identity on edit and deletion, and unregister when their generation unloads.</summary>
		[Fact]
		public void TextSpeechKeepsItsIdentityOnResyncAndGoesOnUnload() {
			using var host = Start(out var loader, out _);
			const string stubName = Name + "_stub";
			loader.LoadFiles([
				Parse(SpeechFile, $"[Speech {Name}]\nON=*hello*\nreturn 1"),
				Parse(StubFile, $"[SpeechStub {stubName}]\nON=*hello*")
			], ScriptLoadingRoute.FullLoad);
			var speech = Assert.IsType<ScriptedSpeech>(AbstractSpeech.GetByDefname(Name));
			var stub = Assert.IsType<SpeechStub>(AbstractSpeech.GetByDefname(stubName));
			Assert.Equal("*hello*", stub.FindMatchingPattern("hello"));

			loader.Resync([
				Parse(SpeechFile, $"[SpeechDef {Name.ToUpperInvariant()}]\nON=*bye*\nreturn 0"),
				Parse(StubFile, $"[SpeechStub {stubName}]\nON=*bye*")
			], []);
			Assert.Same(speech, AbstractSpeech.GetByDefname(Name));
			Assert.False(speech.IsUnloaded);
			Assert.Same(stub, AbstractSpeech.GetByDefname(stubName));
			Assert.Null(stub.FindMatchingPattern("hello"));
			Assert.Equal("*bye*", stub.FindMatchingPattern("bye"));

			loader.Resync([], [SpeechFile, StubFile]);
			Assert.Same(speech, AbstractSpeech.GetByDefname(Name));
			Assert.Same(stub, AbstractSpeech.GetByDefname(stubName));
			Assert.True(speech.IsUnloaded);
			Assert.True(stub.IsUnloaded);
			Assert.Null(stub.FindMatchingPattern("bye"));

			host.UnloadScripts();
			Assert.Null(AbstractSpeech.GetByDefname(Name));
			Assert.Null(AbstractSpeech.GetByDefname(stubName));
		}

		/// <summary>Real text speech wins against a placeholder in either load order.</summary>
		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void RealSpeechWinsAgainstPlaceholder(bool stubFirst) {
			using var host = Start(out var loader, out var log);
			var stub = Parse(StubFile, $"[SpeechStub {Name}]\nON=*hello*");
			var speech = Parse(SpeechFile, $"[Speech {Name}]\nON=*hello*\nreturn 1");
			loader.LoadFiles(stubFirst ? [stub, speech] : [speech, stub], ScriptLoadingRoute.FullLoad);

			Assert.DoesNotContain(log.Entries, entry => entry.Kind == LogKind.Error);
			Assert.IsType<ScriptedSpeech>(AbstractSpeech.GetByDefname(Name));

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

		/// <summary>Starts the handler and the production placeholder loader with empty core catalogs.</summary>
		private static ServiceOrchestrator Start(out IScriptSectionLoader loader, out RecordingLogger log) {
			log = new RecordingLogger();
			var host = new ServiceOrchestrator([typeof(ScriptCatalog), typeof(TriggerGroupCatalog)], log);
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			Assert.IsType<StartupResult<object>.Running>(host.Start<object>(store, allCandidates: true));

			var candidates = ServiceOrchestrator.DiscoverScripts(typeof(SpeechStub).Assembly);
			loader = Assert.IsType<ScriptLoadResult<Root<IScriptSectionLoader>>.Loaded>(
				host.LoadScripts<Root<IScriptSectionLoader>>([typeof(ScriptSectionLoader), typeof(LScriptSpeechService), .. candidates],
					allCandidates: false)).Root.Service;
			return host;
		}

		private static ParsedScriptFile Parse(string file, string text) {
			using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(text)));
			return new ParsedScriptFile(file, PropsFileParser.Load(file, reader, _ => false, false).ToArray());
		}
	}
}
