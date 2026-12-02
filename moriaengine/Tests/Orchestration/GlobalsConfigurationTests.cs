using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Orchestration {
	[Collection(EngineCollection.Name)]
	public sealed class GlobalsConfigurationTests {
		/// <summary>Globals serves the validated settings and keeps them when the world state is cleared.</summary>
		[Fact]
		public void InitAppliesSettingsThatSurviveClearAll() {
			var previous = Globals.Configuration;
			try {
				var configuration = previous with {
					Setup = new SetupConfiguration { name = "GlobalsConfigurationTest" },
					Ranges = new RangesConfiguration { reachRange = 3 },
				};

				configuration.Init();

				Assert.Equal("GlobalsConfigurationTest", Globals.ServerName);
				Assert.Equal(9, Globals.SquaredReachRange);
				Globals.ClearAll();
				Assert.Equal("GlobalsConfigurationTest", Globals.ServerName);
				Assert.Equal(9, Globals.SquaredReachRange);
			} finally {
				previous.Init();
			}
		}
	}
}
