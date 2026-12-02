using System;
using System.IO;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;

namespace SteamEngine.Tests.UoData {
	public sealed class TileDataCatalogTests {
		/// <summary>Reads both tables through the catalog and its locator, then starts a fresh catalog after disposal.</summary>
		[Fact]
		public void LoadsShippedTileDataAndReplacesItAfterDisposal() {
			const int water = 0xa8;
			const int gold = 0xeed;
			var settings = new UoDataConfiguration { MulPath = ClientDataFiles.FindMulPath() };
			var logger = new RecordingLogger();
			using var catalog = new TileDataCatalog(settings, logger);
			settings.Validate();
			catalog.Init();

			// Check one terrain tile and one item from the shipped file.
			Assert.Equal(TileFlag.Impassable | TileFlag.Wet, catalog.GetTileFlags(water));
			Assert.Equal(catalog.GetTileFlags(water), Service<ITileDataCatalog>.I.GetTileFlags(water));
			var coin = catalog.GetItemInfo(gold);
			Assert.NotNull(coin);
			Assert.Equal(gold, coin.Id);
			Assert.Equal("gold coin", coin.SingularName);
			Assert.True(TileData.HasFlag(coin.Flags, TileFlag.Stackable));
			Assert.Same(coin, Service<ITileDataCatalog>.I.GetItemInfo(gold));
			int itemCount = catalog.ItemCount;
			Assert.Null(catalog.GetItemInfo(-1));
			Assert.Null(catalog.GetItemInfo(itemCount));

			// Shutdown releases the old catalog so another host can load the same model slots.
			catalog.Dispose();
			Assert.Throws<ObjectDisposedException>(() => catalog.GetItemInfo(gold));
			Assert.Throws<SEBugException>(() => Service<ITileDataCatalog>.I.GetTileFlags(water));
			using var replacement = new TileDataCatalog(settings, logger);
			replacement.Init();
			Assert.Equal(itemCount, replacement.ItemCount);
			Assert.NotSame(coin, Service<ITileDataCatalog>.I.GetItemInfo(gold));
		}

		[Fact]
		public void MissingTileDataFailsInitializationWithItsPath() {
			using var folder = new TempDirectory();
			using var catalog = new TileDataCatalog(
				new UoDataConfiguration { MulPath = folder.Path }, new RecordingLogger());

			var error = Assert.Throws<FileNotFoundException>(catalog.Init);
			Assert.Equal(Path.Combine(folder.Path, "tiledata.mul"), error.FileName);
		}

		/// <summary>A partial item block prevents either table from being published.</summary>
		[Fact]
		public void TruncatedItemBlockDoesNotPublishTileData() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "tiledata.mul");
			File.Copy(Path.Combine(ClientDataFiles.FindMulPath(), "tiledata.mul"), path);
			using (var file = File.OpenWrite(path)) {
				file.SetLength(file.Length - 1);
			}
			using var catalog = new TileDataCatalog(
				new UoDataConfiguration { MulPath = folder.Path }, new RecordingLogger());

			Assert.Throws<EndOfStreamException>(catalog.Init);
			Assert.Throws<SEBugException>(() => Service<ITileDataCatalog>.I.GetTileFlags(0xa8));
		}
	}
}
