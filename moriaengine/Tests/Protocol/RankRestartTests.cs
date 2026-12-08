using System;
using Xunit;

namespace SteamEngine.Tests.Protocol {
	/// <summary>A rank on the plugin through a real save and restart.</summary>
	[Collection(RankRestartCollection.Name)]
	public class RankRestartTests {
		private const string Account = "rankrestart";

		/// <summary>Checks rank conversion, profession changes and persistence through a server restart.</summary>
		[Fact]
		public void ARankSurvivesARestart() {
			// A rank from an old save moves over, and stays when the profession changes.
			using (var first = new GameServerPairFixture()) {
				using (var client = TestCommands.Connect(Account, "Rank Saver")) {
					Assert.Contains("read=Master plugin=Master tagLeft=False", TestCommands.Ask(first, client, ".TestRankOldSave", "RANK_OLD:"));
					string changed = TestCommands.Ask(first, client, ".TestRankChangeProfession", "RANK_CHANGED:");
					Assert.Contains("changed=Master/Mag none=Master back=Master", changed);
					Assert.Contains("Master", changed.Substring(changed.IndexOf("title=", StringComparison.Ordinal)));
					Assert.Contains("Grandmaster", TestCommands.Ask(first, client, ".TestRankSave", "RANK_SAVE:"));
					TestCommands.Ask(first, client, ".TestTriggerGlobalSave", "TEST_SAVE: done");
				}
			}

			// Load the saved rank in a new server pair.
			using (var second = GameServerPairFixture.BootPreservingSaves()) {
				using (var client = TestCommands.Connect(Account, "Rank Loader")) {
					Assert.Contains("Rank Saver Grandmaster", TestCommands.Ask(second, client, ".TestRankLoaded", "RANK_LOADED:"));
				}
			}
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public class RankRestartCollection {
		public const string Name = "RankRestart";
	}
}
