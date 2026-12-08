using System;
using SteamEngine.Common;
using System.IO;
using System.Linq;
using System.Text;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.Orchestration.Scripting {
	[Collection(EngineCollection.Name)]
	public sealed class LScriptTriggerGroupsRegistrarTests {
		private const string Name = "e_di_tg_test_allthings";
		private static readonly Type[] Scripts = [typeof(ScriptSectionLoader), typeof(LScriptTriggerGroupsRegistrar)];
		private static readonly TriggerKey TestKey = TriggerKey.Acquire("ditgtest");

		/// <summary>
		/// A loaded group is found by name and, being named <c>*_allthings</c>, runs for every thing; a resync of its
		/// file fills the same group; unloading the scripts removes its name and its subscription.
		/// </summary>
		[Fact]
		public void GroupsLoadKeepTheirIdentityOnResyncAndGoOnUnload() {
			using var host = Host(out var scripts, out var catalog, out _);
			var loader = Load(host);

			LoadParsed(loader, "a.scp", Parse("a.scp", Group(5)));
			var group = Assert.IsType<ScriptedTriggerGroup>(scripts.Find(Name));
			Assert.Equal(5, Convert.ToInt32(group.Run(null, TestKey, new ScriptArgs())));
			Assert.Contains(group, catalog.ForAll(TriggerGroupScope.Things).ToArray());

			loader.Resync([new("a.scp", Parse("a.scp", Group(6)))], []);
			Assert.Same(group, scripts.Find(Name));
			Assert.Equal(6, Convert.ToInt32(group.Run(null, TestKey, new ScriptArgs())));

			host.UnloadScripts();
			Assert.Null(scripts.Find(Name));
			Assert.DoesNotContain(group, catalog.ForAll(TriggerGroupScope.Things).ToArray());
		}

		/// <summary>A second group of the same name is logged and skipped; the first keeps its triggers.</summary>
		[Fact]
		public void DuplicateGroupIsLoggedAndTheFirstStays() {
			using var host = Host(out var scripts, out _, out var logger);
			var loader = Load(host);
			LoadParsed(loader, "a.scp", Parse("a.scp", Group(5)));
			var first = scripts.Find(Name);

			LoadParsed(loader, "b.scp", Parse("b.scp", Group(6)));

			Assert.Contains(logger.Entries, e => e.Kind == LogKind.Error && e.File == "b.scp"
				&& e.Message.ToString().Contains("defined multiple times"));
			var group = Assert.IsType<ScriptedTriggerGroup>(scripts.Find(Name));
			Assert.Same(first, group);
			Assert.Equal(5, Convert.ToInt32(group.Run(null, TestKey, new ScriptArgs())));
		}

		/// <summary>A group whose name another script already holds is logged and not registered.</summary>
		[Fact]
		public void NameHeldByAnotherScriptIsLoggedAndKept() {
			using var host = Host(out var scripts, out _, out var logger);
			var other = new OtherScript(Name);
			Assert.True(scripts.TryAdd(Name, other));
			var loader = Load(host);

			LoadParsed(loader, "a.scp", Parse("a.scp", Group(5)));

			Assert.Contains(logger.Entries, e => e.Kind == LogKind.Error && e.Message.ToString().Contains("defined multiple times"));
			Assert.Same(other, scripts.Find(Name));
			scripts.Remove(Name, other);
		}

		private static string Group(int value) => $"[events {Name}]\nON=@ditgtest\nreturn {value}\n";

		private sealed class OtherScript(string defname) : AbstractScript(defname);

		private static ServiceOrchestrator Host(out IScriptCatalog scripts, out ITriggerGroupCatalog catalog, out RecordingLogger logger) {
			logger = new RecordingLogger();
			var host = new ServiceOrchestrator([typeof(CoreClassManager), typeof(ScriptCatalog), typeof(TriggerGroupCatalog)],
				new CoreAssemblies([]), logger);
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			var running = Assert.IsType<StartupResult<Root<ITriggerGroupCatalog>>.Running>(
				host.Start<Root<ITriggerGroupCatalog>>(store, allCandidates: true));
			catalog = running.Root.Service;
			scripts = Service<IScriptCatalog>.I;
			return host;
		}

		private static IScriptSectionLoader Load(ServiceOrchestrator host) =>
			Assert.IsType<ScriptLoadResult<Root<IScriptSectionLoader>>.Loaded>(
				host.LoadScripts<Root<IScriptSectionLoader>>(Scripts, allCandidates: false)).Root.Service;

		/// <summary>Loads already parsed sections as one file of a full load.</summary>
		private static void LoadParsed(IScriptSectionLoader loader, string file, PropsSection[] sections) =>
			loader.LoadFiles([new ParsedScriptFile(file, sections)], ScriptLoadingRoute.FullLoad);

		private static PropsSection[] Parse(string file, string text) {
			using var reader = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes(text)));
			return PropsFileParser.Load(file, reader, _ => false, false).ToArray();
		}
	}
}
