using System;
using SteamEngine.Common;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.LScript;
using SteamEngine.Tests.Fixtures;
using Xunit;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.Orchestration.Scripting {
	[Collection(EngineCollection.Name)]
	public sealed class LScriptFunctionsRegistrarTests {
		private const string Name = "di_spike_lscript";
		private static readonly Type[] Scripts = [typeof(ScriptSectionLoader), typeof(LScriptFunctionsRegistrar)];

		/// <summary>
		/// A loaded function is found by name; a resync of its file recompiles the same holder; unloading the scripts
		/// removes it.
		/// </summary>
		[Fact]
		public void FunctionsLoadKeepTheirHolderOnResyncAndGoOnUnload() {
			using var host = Host(out var registry, out _);
			var loader = Load(host);

			LoadParsed(loader, "a.scp", Parse("a.scp", $"[function {Name}]\nreturn 5\n"));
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
			LoadParsed(loader, "a.scp", Parse("a.scp", $"[function {Name}]\nreturn 5\n"));
			var first = registry.Find(Name);

			var sections = Parse("b.scp", $"\n\n[function {Name}]\nreturn 6\n");
			var duplicate = Assert.Single(sections, section => section.HeaderType == "function");
			Assert.True(duplicate.HeaderLine > 1);
			LoadParsed(loader, "b.scp", sections);

			Assert.Contains(logger.Entries, e => e.Kind == LogKind.Error && e.File == duplicate.Filename
				&& e.Line == duplicate.HeaderLine && e.Message.ToString().Contains("already exists"));
			Assert.Same(first, registry.Find(Name));
			Assert.Equal(5, Convert.ToInt32(first.Run(null)));
		}

		/// <summary>The section handler tells the parser to preserve a function body as LScript code.</summary>
		[Fact]
		public void ParserUsesTheFunctionHandlersScriptMode() {
			const string functionName = Name + "_parsed";
			using var host = Host(out var registry, out _);
			var loader = Load(host);
			string filename = Path.Combine(Path.GetTempPath(), "moria-script-section-" + Guid.NewGuid().ToString("N") + ".scp");
			try {
				File.WriteAllText(filename, $"[function {functionName}]\nreturn 13\n");
				var parsed = loader.ReadFile(filename);
				var section = Assert.Single(parsed.Sections);
				Assert.Contains("return 13", section.GetTrigger(0).Code.ToString());

				LoadParsed(loader, parsed.Filename, parsed.Sections);
				Assert.Equal(13, Convert.ToInt32(registry.Find(functionName).Run(null)));
			} finally {
				File.Delete(filename);
			}
		}

		[Fact]
		public void BuiltInConstantAliasRetainsItsKeyValueParserMode() {
			var context = new ScriptFilesLoadContext(Path.GetTempPath(),
				new Dictionary<string, LegacyScriptBinding>(StringComparer.OrdinalIgnoreCase));
			var handler = new LegacyScriptSectionHandler(context, new ScriptLoadingConfiguration());

			Assert.False(handler.StartsAsScript("constant"));
			Assert.True(handler.StartsAsScript("constants"));
		}

		/// <summary>Two handlers of one section type fail the script load.</summary>
		[Fact]
		public void TwoHandlersOfOneSectionTypeFailTheLoad() {
			using var host = Host(out _, out _);
			var result = host.LoadScripts<Root<IScriptSectionLoader>>([typeof(ScriptSectionLoader), typeof(LScriptFunctionsRegistrar), typeof(SecondFunctionHandler)],
				allCandidates: false);

			var error = Assert.Single(Assert.IsType<ScriptLoadResult<Root<IScriptSectionLoader>>.Failed>(result).Errors);
			Assert.Equal("ScriptSectionLoader.constructor", error.Source);
			Assert.Contains("two handlers", error.Exception.Message);
		}

		internal sealed class SecondFunctionHandler : IScriptService, IScriptSectionHandler {
			public System.Collections.Generic.IReadOnlyCollection<string> SectionTypes { get; } = ["FUNCTION"];
			public bool StartsAsScript(string sectionType) => true;
			public void Init() { }
			public void Load(string file, PropsSection section) { }
			public void LoadForRecovery(string file, PropsSection section) { }
			public void Unload(string file) { }
			public void LoadingStarted(ScriptLoadingRoute route) { }
			public void LoadingFinished(ScriptLoadingRoute route) { }
			public void Dispose() { }
		}

		private static ServiceOrchestrator Host(out IFunctionRegistry registry, out RecordingLogger logger) {
			logger = new RecordingLogger();
			var host = new ServiceOrchestrator([typeof(CoreClassManager), typeof(FunctionRegistry), typeof(CoreCompiledFunctionsRegistrar)],
				new CoreAssemblies([typeof(ScriptHolder).Assembly]), logger);
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			registry = Assert.IsType<StartupResult<Root<IFunctionRegistry>>.Running>(
				host.Start<Root<IFunctionRegistry>>(store, allCandidates: true)).Root.Service;
			return host;
		}

		private static IScriptSectionLoader Load(ServiceOrchestrator host) =>
			Assert.IsType<ScriptLoadResult<Root<IScriptSectionLoader>>.Loaded>(
				host.LoadScripts<Root<IScriptSectionLoader>>(Scripts, allCandidates: false)).Root.Service;

		/// <summary>Loads already parsed sections as one file of a full load.</summary>
		private static void LoadParsed(IScriptSectionLoader loader, string file, IReadOnlyList<PropsSection> sections) =>
			loader.LoadFiles([new ParsedScriptFile(file, sections)], ScriptLoadingRoute.FullLoad);

		private static PropsSection[] Parse(string file, string text) {
			using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(text)));
			return PropsFileParser.Load(file, reader, type => type == "function", false).ToArray();
		}
	}
}
