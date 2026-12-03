using System;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Networking;
using SteamEngine.Orchestration;
using SteamEngine.Regions;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;

namespace SteamEngine.Tests.Orchestration {
	[Collection(EngineCollection.Name)]
	public sealed class CoreStartupTests {
		/// <summary>
		/// First boot writes the defaults of every setting, including settings no service takes. A full start publishes
		/// them through Conf and seeds the runtime tunables; clearing the world keeps the core services.
		/// </summary>
		[Fact]
		public void CoreStartupPublishesEverySettingAndKeepsServicesAcrossAWorldClear() {
			using var folder = new TempDirectory();
			string previousDirectory = Environment.CurrentDirectory;
			double previousAwakeSeconds = ActivityGrid.AwakeSeconds;
			bool previousPerfCounters = PerfCounters.Enabled;
			try {
				Environment.CurrentDirectory = folder.Path;
				string path = Path.Combine(folder.Path, "steamengine.ini");
				// First boot writes settings without activating any catalogs, even without client files.
				Assert.IsType<StartupResult<MainClass.CoreRoot>.DefaultsWritten>(MainClass.StartCoreServices(path));
				var ini = new IniFile(path);
				var files = ini.GetSection("files");
				Assert.Equal("../uo-files", files.GetValue<string>("mulPath"));
				Assert.False(files.GetValue<bool>("generateMissingDefs"));
				Assert.False(files.TryGetValue<string>("ScriptsPath", out _));
				// No service takes the reach settings; only settings discovery writes them.
				Assert.True(ini.GetSection("ranges").TryGetValue<int>("reachRange", out _));
				Assert.Throws<SEBugException>(() => Service<ITileDataCatalog>.I);
				MainClass.StopCoreServices();
				Assert.Throws<SEBugException>(() => Conf<LoggerConfiguration>.I);

				File.WriteAllText(path, $"[files]\nlogToFiles=off\nmulPath={ClientDataFiles.FindMulPath()}\n" +
					"[setup]\nname=CoreStartupTest\n[login]\nautoAccountCreation=off\n" +
					"[features]\nnpcAreaAwakeSeconds=37\n[ranges]\nreachRange=3\n[diagnostics]\nperfCounters=on\n");
				PerfCounters.Enabled = false;
				var running = Assert.IsType<StartupResult<MainClass.CoreRoot>.Running>(MainClass.StartCoreServices(path));
				var multiData = Service<IMultiDataCatalog>.I;
				var mapData = Service<IMapDataCatalog>.I;

				Assert.Equal("CoreStartupTest", Globals.ServerName);
				Assert.Equal(3, Conf<ReachConfiguration>.I.reachRange);
				Assert.Equal(37, ActivityGrid.AwakeSeconds);
				Assert.True(PerfCounters.Enabled);

				// A GM's live change updates the published settings, not the file.
				Assert.False(Globals.AutoAccountCreation);
				Globals.AutoAccountCreation = true;
				Assert.True(Conf<GameLoginConfiguration>.I.autoAccountCreation);
				Assert.False(new IniFile(path).GetSection("login").GetValue<bool>("autoAccountCreation"));

				// Script recompilation clears the world, not the core services.
				var world = Globals.Instance;
				MainClass.ClearWorld();
				Assert.NotSame(world, Globals.Instance);
				Assert.Same(running.Root.TileData, Service<ITileDataCatalog>.I);
				Assert.Same(running.Root.CharData, Service<ICharDataCatalog>.I);
				Assert.Same(multiData, Service<IMultiDataCatalog>.I);
				Assert.Same(mapData, Service<IMapDataCatalog>.I);
			} finally {
				MainClass.StopCoreServices();
				Environment.CurrentDirectory = previousDirectory;
				ActivityGrid.AwakeSeconds = previousAwakeSeconds;
				PerfCounters.Enabled = previousPerfCounters;
			}
			Assert.Throws<SEBugException>(() => Conf<LoggerConfiguration>.I);
			Assert.Throws<SEBugException>(() => Service<ITileDataCatalog>.I);
			Assert.Throws<SEBugException>(() => Service<ICharDataCatalog>.I);
			Assert.Throws<SEBugException>(() => Service<IMultiDataCatalog>.I);
			Assert.Throws<SEBugException>(() => Service<IMapDataCatalog>.I);
		}

		/// <summary>Startup does not require paths for disabled output; reading an unusable path still throws.</summary>
		[Theory]
		[InlineData("logPath", "", typeof(InvalidDataException))]
		[InlineData("docsPath", "", typeof(SEException))]
		public void DisabledOutputDoesNotRequireItsPath(string key, string value, Type errorType) {
			using var folder = new TempDirectory();
			double previousAwakeSeconds = ActivityGrid.AwakeSeconds;
			bool previousPerfCounters = PerfCounters.Enabled;
			string path = Path.Combine(folder.Path, "steamengine.ini");
			File.WriteAllText(path, $"[files]\nlogToFiles=off\nwriteMulDocsFiles=off\n{key}={value}\nmulPath={ClientDataFiles.FindMulPath()}\n");
			try {
				Assert.IsType<StartupResult<MainClass.CoreRoot>.Running>(MainClass.StartCoreServices(path));
				Assert.Throws(errorType, () => {
					if (key == "logPath") {
						_ = Conf<LoggerConfiguration>.I.ResolvedLogPath;
					} else {
						_ = Conf<UoDataConfiguration>.I.ResolvedDocsPath;
					}
				});
			} finally {
				MainClass.StopCoreServices();
				ActivityGrid.AwakeSeconds = previousAwakeSeconds;
				PerfCounters.Enabled = previousPerfCounters;
			}
		}

		/// <summary>Enabled MUL reports require a usable docs path before startup writes defaults.</summary>
		[Fact]
		public void EnabledMulReportsRequireDocsPath() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			const string content = "[files]\nlogToFiles=off\nwriteMulDocsFiles=on\ndocsPath=\n";
			File.WriteAllText(path, content);
			try {
				var failure = Assert.IsType<StartupResult<MainClass.CoreRoot>.Failed>(MainClass.StartCoreServices(path));
				Assert.Contains(failure.Errors, error => error.Source == nameof(UoDataConfiguration) &&
					error.Exception.Message == "The DocsPath setting cannot be empty when WriteMulDocsFiles is enabled.");
				Assert.Equal(content, File.ReadAllText(path));
			} finally {
				MainClass.StopCoreServices();
			}
		}
	}
}
