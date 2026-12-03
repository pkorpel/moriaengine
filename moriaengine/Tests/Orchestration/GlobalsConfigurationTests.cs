using System;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Orchestration;
using SteamEngine.Regions;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;

namespace SteamEngine.Tests.Orchestration {
	[Collection(EngineCollection.Name)]
	public sealed class GlobalsConfigurationTests {
		/// <summary>First boot writes defaults; a world clear keeps the process settings, live overrides and catalogs.</summary>
		[Fact]
		public void CoreStartupWritesDefaultsAndOwnsCatalogsUntilShutdown() {
			using var folder = new TempDirectory();
			string previousDirectory = Environment.CurrentDirectory;
			var previous = Globals.Configuration;
			double previousAwakeSeconds = ActivityGrid.AwakeSeconds;
			bool previousPerfCounters = PerfCounters.Enabled;
			try {
				Environment.CurrentDirectory = folder.Path;
				string path = Path.Combine(folder.Path, "steamengine.ini");
				// First boot writes settings without activating any catalogs, even without client files.
				Assert.IsType<StartupResult<MainClass.CoreRoot>.DefaultsWritten>(MainClass.StartCoreServices(path));
				var files = new IniFile(path).GetSection("files");
				Assert.Equal("../uo-files", files.GetValue<string>("mulPath"));
				Assert.False(files.GetValue<bool>("generateMissingDefs"));
				Assert.False(files.TryGetValue<string>("ScriptsPath", out _));
				Assert.Throws<SEBugException>(() => Service<ITileDataCatalog>.I);
				MainClass.StopCoreServices();

				// Script recompilation clears the world, not the process-wide settings or catalogs.
				File.WriteAllText(path, $"[files]\nlogToFiles=off\nmulPath={ClientDataFiles.FindMulPath()}\n" +
					"savePath=custom-saves\nautosaveMinutes=-1\n[setup]\nname=GlobalsConfigurationTest\n" +
					"[login]\nautoAccountCreation=off\n[features]\nuseAosToolTips=off\nnpcAreaAwakeSeconds=37\n" +
					"[ranges]\nreachRange=3\n[diagnostics]\nperfCounters=on\n");
				PerfCounters.Enabled = false;
				var running = Assert.IsType<StartupResult<MainClass.CoreRoot>.Running>(MainClass.StartCoreServices(path));
				var configuration = Globals.Configuration;
				var world = Globals.Instance;
				var multiData = Service<IMultiDataCatalog>.I;
				var mapData = Service<IMapDataCatalog>.I;

				Assert.Equal("GlobalsConfigurationTest", Globals.ServerName);
				Assert.Equal(Path.Combine(folder.Path, "custom-saves"), Globals.SavePath);
				Assert.Equal(0, Globals.AutosaveMinutes);
				Assert.Equal(9, Globals.SquaredReachRange);
				Assert.Equal(0x2, Globals.FeaturesFlags);
				Assert.Equal(37, ActivityGrid.AwakeSeconds);
				Assert.True(PerfCounters.Enabled);
				Assert.False(Globals.AutoAccountCreation);

				// A live change updates the settings the facade serves, not the startup file.
				Globals.AutoAccountCreation = true;
				ActivityGrid.AwakeSeconds = 13;
				PerfCounters.Enabled = false;
				Assert.True(Globals.Configuration.Login.autoAccountCreation);
				Assert.False(new IniFile(path).GetSection("login").GetValue<bool>("autoAccountCreation"));

				// Edits on disk take effect only at a new process startup.
				File.WriteAllText(path, "[setup]\nname=ShouldNotReload\n[ranges]\nreachRange=8\n");
				MainClass.ClearWorld();
				Assert.NotSame(world, Globals.Instance);
				Assert.Same(configuration, Globals.Configuration);
				Assert.Equal("GlobalsConfigurationTest", Globals.ServerName);
				Assert.Equal(9, Globals.SquaredReachRange);
				Assert.True(Globals.AutoAccountCreation);
				Assert.Equal(13, ActivityGrid.AwakeSeconds);
				Assert.False(PerfCounters.Enabled);
				Assert.Same(running.Root.TileData, Service<ITileDataCatalog>.I);
				Assert.Same(running.Root.CharData, Service<ICharDataCatalog>.I);
				Assert.Same(multiData, Service<IMultiDataCatalog>.I);
				Assert.Same(mapData, Service<IMapDataCatalog>.I);
			} finally {
				MainClass.StopCoreServices();
				Environment.CurrentDirectory = previousDirectory;
				previous.Init();
				ActivityGrid.AwakeSeconds = previousAwakeSeconds;
				PerfCounters.Enabled = previousPerfCounters;
			}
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
			var previous = Globals.Configuration;
			double previousAwakeSeconds = ActivityGrid.AwakeSeconds;
			bool previousPerfCounters = PerfCounters.Enabled;
			string path = Path.Combine(folder.Path, "steamengine.ini");
			File.WriteAllText(path, $"[files]\nlogToFiles=off\nwriteMulDocsFiles=off\n{key}={value}\nmulPath={ClientDataFiles.FindMulPath()}\n");
			try {
				Assert.IsType<StartupResult<MainClass.CoreRoot>.Running>(MainClass.StartCoreServices(path));
				Assert.Throws(errorType, () => { _ = key == "logPath" ? Globals.LogPath : Globals.DocsPath; });
			} finally {
				MainClass.StopCoreServices();
				previous.Init();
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
