using System;
using System.IO;
using System.Linq;
using System.Text;
using SteamEngine.DIExperiment;
using SteamEngine.LScript;
using SteamEngine.Tests.Fixtures;
using Xunit;
using static SteamEngine.Tests.DIExperiment.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.DIExperiment.Scripting {
	[Collection(EngineCollection.Name)]
	public sealed class LScriptFunctionsServiceTests {
		private const string Name = "di_spike_lscript";
		private static readonly Type[] Scripts = [typeof(DraftScriptFileLoader), typeof(LScriptFunctionsService)];

		/// <summary>
		/// A loaded function is found by name; a resync of its file recompiles the same holder; unloading the scripts
		/// removes it.
		/// </summary>
		[Fact]
		public void FunctionsLoadKeepTheirHolderOnResyncAndGoOnUnload() {
			using var host = Host(out var registry, out _);
			var loader = Load(host);

			loader.LoadFile("a.scp", Parse("a.scp", $"[function {Name}]\nreturn 5\n"));
			var holder = Assert.IsType<LScriptHolder>(registry.Find(Name));
			Assert.Equal(5, Convert.ToInt32(holder.Run(null)));

			loader.Resync([new("a.scp", Parse("a.scp", $"[function {Name}]\nreturn 6\n"))], []);
			Assert.Same(holder, registry.Find(Name));
			Assert.Equal(6, Convert.ToInt32(holder.Run(null)));

			// Moving a function out of a deleted file reuses its holder too.
			loader.Resync([new("b.scp", Parse("b.scp", $"[function {Name}]\nreturn 7\n"))], ["a.scp"]);
			Assert.Same(holder, registry.Find(Name));
			Assert.Equal(7, Convert.ToInt32(holder.Run(null)));

			loader.Resync([], ["b.scp"]);
			Assert.True(holder.IsUnloaded);
			Assert.Same(holder, registry.Find(Name));

			host.UnloadScripts();
			Assert.Null(registry.Find(Name));
		}

		/// <summary>A second function of the same name is logged and skipped; the first stays loaded.</summary>
		[Fact]
		public void DuplicateFunctionIsLoggedAndTheFirstStays() {
			using var host = Host(out var registry, out var logger);
			var loader = Load(host);
			loader.LoadFile("a.scp", Parse("a.scp", $"[function {Name}]\nreturn 5\n"));
			var first = registry.Find(Name);

			var sections = Parse("b.scp", $"\n\n[function {Name}]\nreturn 6\n");
			var duplicate = Assert.Single(sections.Where(section => section.HeaderType == "function"));
			Assert.True(duplicate.HeaderLine > 1);
			loader.LoadFile("b.scp", sections);

			Assert.Contains(logger.Entries, e => e.Kind == LogKind.Error && e.File == duplicate.Filename
				&& e.Line == duplicate.HeaderLine && e.Message.ToString().Contains("already exists"));
			Assert.Same(first, registry.Find(Name));
			Assert.Equal(5, Convert.ToInt32(first.Run(null)));
		}

		/// <summary>Two handlers of one section type fail the script load.</summary>
		[Fact]
		public void TwoHandlersOfOneSectionTypeFailTheLoad() {
			using var host = Host(out _, out _);
			var result = host.LoadScripts<Root<DraftScriptFileLoader>>([typeof(DraftScriptFileLoader), typeof(LScriptFunctionsService), typeof(SecondFunctionHandler)],
				allCandidates: false);

			var error = Assert.Single(Assert.IsType<ScriptLoadResult<Root<DraftScriptFileLoader>>.Failed>(result).Errors);
			Assert.Equal("DraftScriptFileLoader.constructor", error.Source);
			Assert.Contains("two handlers", error.Exception.Message);
		}

		internal sealed class SecondFunctionHandler : IScriptService, IScriptSectionHandler {
			public System.Collections.Generic.IReadOnlyCollection<string> SectionTypes { get; } = ["FUNCTION"];
			public bool StartsAsScript => true;
			public void Init() { }
			public void Load(string file, PropsSection section) { }
			public void Unload(string file) { }
			public void LoadingFinished() { }
			public void Dispose() { }
		}

		private static ServiceOrchestrator Host(out FunctionRegistry registry, out RecordingLogger logger) {
			logger = new RecordingLogger();
			var host = new ServiceOrchestrator([typeof(CoreClassManager), typeof(FunctionRegistry)],
				new CoreAssemblies([typeof(ScriptHolder).Assembly]), logger);
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			registry = Assert.IsType<StartupResult<Root<FunctionRegistry>>.Running>(
				host.Start<Root<FunctionRegistry>>(store, allCandidates: true)).Root.Service;
			return host;
		}

		private static DraftScriptFileLoader Load(ServiceOrchestrator host) =>
			Assert.IsType<ScriptLoadResult<Root<DraftScriptFileLoader>>.Loaded>(
				host.LoadScripts<Root<DraftScriptFileLoader>>(Scripts, allCandidates: false)).Root.Service;

		private static PropsSection[] Parse(string file, string text) {
			using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(text)));
			return PropsFileParser.Load(file, reader, type => type == "function", false).ToArray();
		}
	}
}
