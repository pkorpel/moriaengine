using System;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Networking;
using SteamEngine.Orchestration;
using SteamEngine.Persistence;
using SteamEngine.Regions;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;

namespace SteamEngine.Tests.Orchestration {
	[Collection(EngineCollection.Name)]
	public sealed class ProcessSettingsBootstrapTests {
		/// <summary>First boot writes defaults; process settings and runtime tunables persist across a world clear.</summary>
		[Fact]
		public void CoreStartupLoadsAndRetainsSettingsUntilShutdown() {
			using var folder = new TempDirectory();
			string previousDirectory = Environment.CurrentDirectory;
			double previousAwakeSeconds = ActivityGrid.AwakeSeconds;
			bool previousPerfCounters = PerfCounters.Enabled;
			try {
				Environment.CurrentDirectory = folder.Path;
				string path = Path.Combine(folder.Path, "steamengine.ini");
				Assert.IsType<StartupResult<MainClass.CoreRoot>.DefaultsWritten>(MainClass.StartCoreServices(path));
				MainClass.StopCoreServices();
				Assert.Throws<SEBugException>(() => Conf<LoggerConfiguration>.I);

				File.WriteAllText(path, $"[files]\nlogToFiles=off\nmulPath={ClientDataFiles.FindMulPath()}\n" +
					"savePath=custom-saves\nautosaveMinutes=-1\n[setup]\nname=ProcessSettingsTest\n" +
					"[login]\nautoAccountCreation=off\n[features]\nuseAosToolTips=off\nnpcAreaAwakeSeconds=37\n" +
					"[ranges]\nreachRange=3\n[diagnostics]\nperfCounters=on\n");
				PerfCounters.Enabled = false;
				var running = Assert.IsType<StartupResult<MainClass.CoreRoot>.Running>(MainClass.StartCoreServices(path));
				var world = Globals.Instance;
				var worldSave = Conf<WorldSaveConfiguration>.I;
				var uoData = Conf<UoDataConfiguration>.I;
				var multiData = Service<IMultiDataCatalog>.I;
				var mapData = Service<IMapDataCatalog>.I;

				Assert.Equal("ProcessSettingsTest", Globals.ServerName);
				Assert.Equal(Path.Combine(folder.Path, "custom-saves"), worldSave.GetResolvedSavePath());
				Assert.Equal(0, Globals.AutosaveMinutes);
				Assert.Equal(9, Conf<ReachConfiguration>.I.SquaredReachRange);
				Assert.Equal(0x2, Conf<ClientFeaturesConfiguration>.I.FeaturesFlags);
				Assert.Equal(37, ActivityGrid.AwakeSeconds);
				Assert.True(PerfCounters.Enabled);
				Assert.False(Globals.AutoAccountCreation);
				Assert.Same(worldSave, Conf<WorldSaveConfiguration>.Instance);
				Assert.Same(uoData, Conf<UoDataConfiguration>.Instance);

				Globals.AutoAccountCreation = true;
				ActivityGrid.AwakeSeconds = 13;
				PerfCounters.Enabled = false;
				Assert.True(Conf<GameLoginConfiguration>.I.autoAccountCreation);
				Assert.False(new IniFile(path).GetSection("login").GetValue<bool>("autoAccountCreation"));

				File.WriteAllText(path, "[setup]\nname=ShouldNotReload\n[ranges]\nreachRange=8\n");
				MainClass.ClearWorld();
				Assert.NotSame(world, Globals.Instance);
				Assert.Same(worldSave, Conf<WorldSaveConfiguration>.Instance);
				Assert.Equal("ProcessSettingsTest", Globals.ServerName);
				Assert.Equal(9, Conf<ReachConfiguration>.I.SquaredReachRange);
				Assert.True(Globals.AutoAccountCreation);
				Assert.Equal(13, ActivityGrid.AwakeSeconds);
				Assert.False(PerfCounters.Enabled);
				Assert.Same(running.Root.TileData, Service<ITileDataCatalog>.I);
				Assert.Same(running.Root.CharData, Service<ICharDataCatalog>.I);
				Assert.Same(multiData, Service<IMultiDataCatalog>.I);
				Assert.Same(mapData, Service<IMapDataCatalog>.I);

				MainClass.StopCoreServices();
				Environment.CurrentDirectory = previousDirectory;
				ActivityGrid.AwakeSeconds = previousAwakeSeconds;
				PerfCounters.Enabled = previousPerfCounters;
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
