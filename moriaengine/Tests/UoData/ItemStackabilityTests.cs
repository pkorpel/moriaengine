using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.UoData {
	[Collection(EngineCollection.Name)]
	public sealed class ItemStackabilityTests {
		/// <summary>Item definitions inherit the model's tiledata flag unless an explicit value overrides it.</summary>
		[Fact]
		public void TiledataStackabilityCanBeExplicitlyOverridden() {
			using var host = new ServiceOrchestrator([typeof(TileDataCatalog)], new CoreAssemblies([]), new RecordingLogger());
			var settings = new InMemoryConfigStore();
			settings.WriteDefaults(new UoDataConfiguration { MulPath = ClientDataFiles.FindMulPath() });
			var running = Assert.IsType<StartupResult<Root<ITileDataCatalog>>.Running>(
				host.Start<Root<ITileDataCatalog>>(settings, allCandidates: true));

			// Use a stackable coin and a non-stackable sword model from the shipped tiledata.
			var coin = new ItemDef("i_0xeed", "test", 1) { Model = 0xeed };
			var sword = new ItemDef("i_0x13b9", "test", 1) { Model = 0x13b9 };
			Assert.True(TileData.HasFlag(running.Root.Service.GetItemInfo(coin.Model).Flags, TileFlag.Stackable));
			Assert.False(TileData.HasFlag(running.Root.Service.GetItemInfo(sword.Model).Flags, TileFlag.Stackable));
			Assert.True(coin.IsStackable);
			Assert.False(sword.IsStackable);

			// Explicit values take precedence over either tiledata flag.
			coin.IsStackable = false;
			sword.IsStackable = true;
			Assert.False(coin.IsStackable);
			Assert.True(sword.IsStackable);
		}
	}
}
