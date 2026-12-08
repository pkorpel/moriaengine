using System;
using SteamEngine.Common;
using System.IO;
using SteamEngine.Orchestration;
using SteamEngine.Regions;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;

namespace SteamEngine.Tests.UoData {
	[Collection(EngineCollection.Name)]
	public sealed class MapDataCatalogTests {
		/// <summary>Loads facets on demand, shares their sectors across planes and world clears, and releases the catalog at shutdown.</summary>
		[Fact]
		public void LoadsFacetsLazilyAndKeepsSectorsUntilDisposed() {
			using var folder = new TempDirectory();
			File.Copy(Path.Combine(ClientDataFiles.FindMulPath(), "tiledata.mul"), Path.Combine(folder.Path, "tiledata.mul"));
			var settings = new UoDataConfiguration { MulPath = folder.Path, UseMap = true };

			// No facet files exist at Init; they are first needed by a lookup.
			using var host = StartCatalogs(settings, new RecordingLogger(), out var catalog);
			WriteFacet(folder.Path, 0, 0xa8, -5);
			WriteFacet(folder.Path, 2, 0xa9, 12);
			var sector = catalog.GetStaticSector(0, 0, 0);
			Assert.Equal(0xa8, sector.GetTileId(15, 15));
			Assert.Equal(-5, sector.GetTileZ(15, 15));
			Assert.Same(sector, Service<IMapDataCatalog>.I.GetStaticSector(0, 0, 1));
			var otherFacet = catalog.GetStaticSector(0, 0, 2);
			Assert.NotSame(sector, otherFacet);
			Assert.Equal(0xa9, otherFacet.GetTileId(15, 15));
			Assert.Equal(12, otherFacet.GetTileZ(15, 15));
			var gold = Assert.Single(sector.statics);
			Assert.Equal((0xeed, 10, 11, 7, 0x456), (gold.Id, gold.X, gold.Y, gold.Z, gold.Color));

			// The existing Map API and its world-clear boundary retain the catalog's data.
			var map = Map.GetMap(0);
			Assert.Equal(0xa8, map.GetTileId(15, 15));
			Assert.Same(gold, map.GetStatic(10, 11, 7, 0xeed));
			Map.ClearAllDynamicStuff();
			Map.ForgetScripts();
			Assert.Same(sector, catalog.GetStaticSector(0, 0, 0));
			Assert.Same(gold, map.GetStatic(10, 11, 7, 0xeed));

			host.Dispose();
			Assert.Throws<ObjectDisposedException>(() => catalog.GetStaticSector(0, 0, 0));
			Assert.Throws<SEBugException>(() => Service<IMapDataCatalog>.I);
			using var replacementHost = StartCatalogs(settings, new RecordingLogger(), out var replacement);
			Assert.NotSame(sector, replacement.GetStaticSector(0, 0, 0));
		}

		/// <summary>A failed sector is cached once, while a different facet can still load.</summary>
		[Fact]
		public void FailedSectorIsCachedAndOtherFacetStillLoads() {
			using var folder = new TempDirectory();
			File.Copy(Path.Combine(ClientDataFiles.FindMulPath(), "tiledata.mul"), Path.Combine(folder.Path, "tiledata.mul"));
			var logger = new RecordingLogger();
			using var host = StartCatalogs(new UoDataConfiguration { MulPath = folder.Path, UseMap = true }, logger, out var catalog);
			Assert.DoesNotContain(logger.Entries, entry => entry.Kind == LogKind.Critical);

			var sector = catalog.GetStaticSector(0, 0, 0);
			Assert.Same(sector, catalog.GetStaticSector(0, 0, 0));
			Assert.Empty(sector.statics);
			Assert.Equal(0, sector.GetTileId(0, 0));
			Assert.Contains(logger.Entries, entry => entry.Kind == LogKind.Critical
				&& entry.Display.Contains("Unable to locate statics0.mul or staidx0.mul", StringComparison.Ordinal));
			WriteFacet(folder.Path, 2, 0xa9, 12);
			var otherFacet = catalog.GetStaticSector(0, 0, 2);
			Assert.Equal(0xa9, otherFacet.GetTileId(15, 15));
			Assert.Equal(12, otherFacet.GetTileZ(15, 15));
			Assert.Single(logger.Entries, entry => entry.Kind == LogKind.Critical);
		}

		/// <summary>Disabled map configuration skips facet reads and returns empty sector data.</summary>
		[Fact]
		public void DisabledMapConfigurationDoesNotReadFacetFiles() {
			using var folder = new TempDirectory();
			var logger = new RecordingLogger();
			using var catalog = new MapDataCatalog(new UoDataConfiguration { MulPath = folder.Path, UseMap = false }, logger);
			catalog.Init();

			var sector = catalog.GetStaticSector(0, 0, 0);
			Assert.Empty(logger.Entries);
			Assert.Empty(sector.statics);
			Assert.Equal(0, sector.GetTileId(0, 0));
			Assert.Equal(0, sector.GetTileZ(0, 0));
		}

		/// <summary>An incomplete index entry is rejected before the failed sector is cached as empty.</summary>
		[Fact]
		public void TruncatedIndexCachesAnEmptySectorAndReportsTheReadFailure() {
			using var folder = new TempDirectory();
			File.WriteAllBytes(Path.Combine(folder.Path, "map0.mul"), []);
			File.WriteAllBytes(Path.Combine(folder.Path, "statics0.mul"), []);
			File.WriteAllBytes(Path.Combine(folder.Path, "staidx0.mul"), [0]);
			var logger = new RecordingLogger();
			using var catalog = new MapDataCatalog(new UoDataConfiguration { MulPath = folder.Path, UseMap = true }, logger);
			catalog.Init();

			var sector = catalog.GetStaticSector(0, 0, 0);
			Assert.Same(sector, catalog.GetStaticSector(0, 0, 0));
			Assert.Empty(sector.statics);
			Assert.Equal(0, sector.GetTileZ(0, 0));
			Assert.Contains(logger.Entries, entry => entry.Kind == LogKind.Critical
				&& entry.Display.Contains("past the end of staidx0.mul", StringComparison.Ordinal));
		}

		/// <summary>Starts the catalogs together so map statics can look up their display information.</summary>
		private static ServiceOrchestrator StartCatalogs(UoDataConfiguration settings, ILogger logger, out IMapDataCatalog map) {
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			store.WriteDefaults(settings);
			var host = new ServiceOrchestrator([typeof(TileDataCatalog), typeof(MapDataCatalog)], logger);
			map = Assert.IsType<StartupResult<MapRoot>.Running>(host.Start<MapRoot>(store, allCandidates: true)).Root.Map;
			return host;
		}

		private sealed record MapRoot(IMapDataCatalog Map);

		/// <summary>Writes the four MUL blocks of one engine sector, with one gold static in its bottom-right block.</summary>
		private static void WriteFacet(string directory, int facet, ushort tileId, sbyte z) {
			using var map = new BinaryWriter(File.Create(Path.Combine(directory, $"map{facet}.mul")));
			using var index = new BinaryWriter(File.Create(Path.Combine(directory, $"staidx{facet}.mul")));
			using var statics = new BinaryWriter(File.Create(Path.Combine(directory, $"statics{facet}.mul")));
			for (int x = 0; x < 2; x++) {
				for (int y = 0; y < 2; y++) {
					int block = x * Map.GetMulNumYSectors(facet) + y;
					map.BaseStream.Position = block * 196;
					map.Write(0);
					for (int cell = 0; cell < 64; cell++) {
						map.Write(tileId);
						map.Write(z);
					}
					index.BaseStream.Position = block * 12;
					bool hasStatic = x == 1 && y == 1;
					index.Write(hasStatic ? 0u : uint.MaxValue);
					index.Write(hasStatic ? 7 : 0);
					index.Write(0);
				}
			}
			statics.Write((ushort) 0xeed);
			statics.Write((byte) 2);
			statics.Write((byte) 3);
			statics.Write((sbyte) 7);
			statics.Write((ushort) 0x456);
		}
	}
}
