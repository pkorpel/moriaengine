using System;
using System.Text.RegularExpressions;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>The #937 defs and constants a boot must load, and the dupe semantics #1744 replaces.</summary>
	[Collection(DefsAndDupesCollection.Name)]
	public class DefsAndDupesTests {
		private const string Account = "defsdupestest";
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

		/// <summary>
		/// #937 - the defs that shared a model number or duped one with a name of their own load, and the engine's flag
		/// values win over Sphere's. Also holds the dupe semantics #1744 replaces, until it does.
		/// </summary>
		[Fact]
		public void DefsLoadAndDupesCopyWhatTheyCopy() {
			using var fixture = new GameServerPairFixture();
			var (client, _) = TestGameClient.Connect(Account, Account);
			using (client) {
				client.SendCreateCharacter("Boot Checker");
				client.ReadPacketPayload(0x55, Wait);

				string defs = TestCommands.Ask(fixture, client, ".TestDefsAndDupesDefs", "DEFS_AND_DUPES_DEFS:");
				Assert.Contains("missing=[]", defs);
				// The engine's bits, not defs.def's Sphere 08000 and 020.
				Assert.Contains("attrStatic=64 statfWar=64", defs);
				Assert.Contains("sewingKit=True", defs);

				string dupes = TestCommands.Ask(fixture, client, ".TestDefsAndDupesCopies", "DEFS_AND_DUPES_COPIES:");
				foreach (string dupe in new[] { "npcDupe", "npcCopyThinks", "npcCopyFresh", "timersStayBehind", "spawnLinkDropped", "itemDupeWithUncopiedTimer", "itemDupeLeavesRunningPlugins" }) {
					Assert.True(Value(dupes, dupe) == "True", dupe + ": " + dupes);
				}
			}
		}

		private static string Value(string line, string key) {
			Match m = Regex.Match(line, @"\b" + key + @"=(\S+)");
			Assert.True(m.Success, "No " + key + "= in: " + line);
			return m.Groups[1].Value;
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public class DefsAndDupesCollection {
		public const string Name = "DefsAndDupes";
	}
}
