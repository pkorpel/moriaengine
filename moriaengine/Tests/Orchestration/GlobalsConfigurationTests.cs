using System;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;

namespace SteamEngine.Tests.Orchestration {
	[Collection(EngineCollection.Name)]
	public sealed class GlobalsConfigurationTests {
		/// <summary>The production composition stages a first boot and owns the same catalogs across a world clear.</summary>
		[Fact]
		public void CoreStartupWritesDefaultsAndOwnsCatalogsUntilShutdown() {
			using var folder = new TempDirectory();
			string previousDirectory = Environment.CurrentDirectory;
			var previous = Globals.Configuration;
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
					"[setup]\nname=GlobalsConfigurationTest\n[ranges]\nreachRange=3\n");
				var running = Assert.IsType<StartupResult<MainClass.CoreRoot>.Running>(MainClass.StartCoreServices(path));
				var multiData = Service<IMultiDataCatalog>.I;
				var mapData = Service<IMapDataCatalog>.I;

				Assert.Equal("GlobalsConfigurationTest", Globals.ServerName);
				Assert.Equal(9, Globals.SquaredReachRange);
				MainClass.ClearWorld();
				Assert.Equal("GlobalsConfigurationTest", Globals.ServerName);
				Assert.Equal(9, Globals.SquaredReachRange);
				Assert.Same(running.Root.TileData, Service<ITileDataCatalog>.I);
				Assert.Same(running.Root.CharData, Service<ICharDataCatalog>.I);
				Assert.Same(multiData, Service<IMultiDataCatalog>.I);
				Assert.Same(mapData, Service<IMapDataCatalog>.I);
			} finally {
				MainClass.StopCoreServices();
				Environment.CurrentDirectory = previousDirectory;
				previous.Init();
			}
			Assert.Throws<SEBugException>(() => Service<ITileDataCatalog>.I);
			Assert.Throws<SEBugException>(() => Service<ICharDataCatalog>.I);
			Assert.Throws<SEBugException>(() => Service<IMultiDataCatalog>.I);
			Assert.Throws<SEBugException>(() => Service<IMapDataCatalog>.I);
		}
	}
}
