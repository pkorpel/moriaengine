using System;
using System.Collections.Generic;
using System.IO;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;
using static SteamEngine.Tests.Orchestration.GraphTestServices;

namespace SteamEngine.Tests.Orchestration.Examples {
	// Illustrative composition for a future Main, exercised by the runtime-style test below.
	internal static class ServiceCompositionExample {
		// The root names what the caller needs; a test starts only these services and their dependencies.
		internal sealed record ExampleRoot(ExampleConsumer Consumer, ExampleReport Report);

		/// <summary>
		/// Starts the root's closure (or every candidate) from the candidate types chosen by the caller and invokes
		/// <paramref name="use"/> with the result while the host and its services are still alive.
		/// </summary>
		internal static void Run(IConfigStore store, IEnumerable<Type> candidates, bool allCandidates,
				Action<StartupResult<ExampleRoot>> use) {
			using var host = new ServiceOrchestrator(candidates);
			use(host.Start<ExampleRoot>(store, allCandidates));
		}

		/// <summary>Shows test configuration with explicit service types and no assembly discovery.</summary>
		internal static void WithTestConfiguration(Action<StartupResult<ExampleRoot>> use) {
			// A fake store supplies only the settings this root's closure reads.
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			store.WriteDefaults(new ExampleCatalogConfiguration { EntryCount = 5 });
			store.WriteDefaults(new ExampleConfiguration { StartupMessage = "Starting with test configuration." });
			store.WriteDefaults(new ExampleReportConfiguration());
			// Tests opt into candidate types instead of scanning the test assembly.
			Run(store, [typeof(ExampleCatalog), typeof(ExampleConsumer), typeof(ExampleReport)], allCandidates: false, use);
		}

		/// <summary>
		/// Shows runtime-style composition in stages: discovers and starts every core service, then discovers and loads
		/// every discovered script service. <paramref name="use"/> gets both results while the host is still alive; the script
		/// result is null when core did not start.
		/// </summary>
		internal static void WithIni(string path, Action<StartupResult<ExampleRoot>, ScriptLoadResult<ExampleScriptRoot>> use) {
			var coreAssemblies = new[] { typeof(LoggerService).Assembly, typeof(ExampleConsumer).Assembly };
			using var host = new ServiceOrchestrator(ServiceOrchestrator.DiscoverCore(coreAssemblies),
				new CoreAssemblies(coreAssemblies));
			var core = host.Start<ExampleRoot>(new SharpConfigStore(path), allCandidates: true);
			// The scripts assembly is compiled only after core starts; the test assembly stands in for it here.
			var scripts = core is StartupResult<ExampleRoot>.Running
				? host.LoadScripts<ExampleScriptRoot>(ServiceOrchestrator.DiscoverScripts(typeof(ExampleScript).Assembly), allCandidates: true,
					new ScriptAssemblies([typeof(ExampleScript).Assembly]))
				: null;
			use(core, scripts);
		}

		internal sealed record ExampleScriptRoot(ExampleScript Script);
	}

	[Collection(EngineCollection.Name)]
	public sealed class ServiceCompositionTests {
		/// <summary>Discovers and starts all services from a real INI, using the root while its host is alive.</summary>
		[Fact]
		public void RuntimeCompositionStartsDiscoveredServices() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			string logs = Path.Combine(folder.Path, "logs");
			// Tile data is required; this INI disables the optional multi catalog.
			File.WriteAllText(path, $"[files]\nLogPath={logs}\nMulPath={ClientDataFiles.FindMulPath()}\nUseMultiItems=false\n"
				+ "[example]\nEntryCount=5\nStartupMessage=Demonstrator started.\n");
			var candidates = ServiceOrchestrator.DiscoverCore(
				typeof(LoggerService).Assembly, typeof(ExampleConsumer).Assembly);
			Assert.Contains(typeof(MultiDataCatalog), candidates);
			Assert.DoesNotContain(typeof(DependsOn<>), candidates);

			bool usedRoot = false;
			ServiceCompositionExample.WithIni(path, (core, scripts) => {
				var root = Assert.IsType<StartupResult<ServiceCompositionExample.ExampleRoot>.Running>(core).Root;
				Assert.NotNull(root.Consumer);
				Assert.NotNull(root.Report);
				Assert.NotNull(Assert.IsType<ScriptLoadResult<ServiceCompositionExample.ExampleScriptRoot>.Loaded>(scripts).Root.Script);
				usedRoot = true;
			});
			Assert.True(usedRoot);

			// The owned log proves services really initialized, including the catalogs outside the root's closure.
			string log = File.ReadAllText(Assert.Single(Directory.GetFiles(logs)));
			Assert.Contains("Ignoring multi.mul", log);
			Assert.Contains("Finished loading tiledata.mul", log);
			int catalog = log.IndexOf("Example catalog: 5 entries.", StringComparison.Ordinal);
			int consumer = log.IndexOf("Demonstrator started. Catalog has 5 entries.", StringComparison.Ordinal);
			int report = log.IndexOf("ExampleConsumer is ready; reporting 5 entries.", StringComparison.Ordinal);
			int script = log.IndexOf("Example script sees 5 entries.", StringComparison.Ordinal);
			Assert.True(catalog >= 0 && consumer > catalog && report > consumer && script > report, log);
			IConfigStore reloaded = new SharpConfigStore(path);
			Assert.True(reloaded.Load());
			Assert.Equal(5, reloaded.Read<ExampleCatalogConfiguration>().EntryCount);
			Assert.True(reloaded.Read<ExampleReportConfiguration>().Enabled);
		}
	}
}
