using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SteamEngine.Common;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>The first boot without an INI, and the #937 defs and constants a boot must load.</summary>
	[Collection(BootLogCollection.Name)]
	public class BootLogTests {
		private const string Account = "bootlogtest";
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
		private static readonly Regex ProblemRE = new Regex(@"\b(ERROR|WARNING|CRITICAL|FATAL):");

		/// <summary>
		/// A GameCore started without an INI writes defaults and exits before script compilation. The banner comes once,
		/// before the settings are loaded, so even this run shows which build wrote the file.
		/// </summary>
		[Fact]
		public async Task FirstBootWritesDefaultsAndExitsBeforeCompiling() {
			using var folder = new TempDirectory();
			Directory.CreateDirectory(Path.Combine(folder.Path, "scripts"));
			using var game = GameServerPairFixture.StartIsolatedGameCore(folder.Path);
			var stdout = game.StandardOutput.ReadToEndAsync();
			var stderr = game.StandardError.ReadToEndAsync();
			try {
				using var timeout = new CancellationTokenSource(Wait);
				await game.WaitForExitAsync(timeout.Token);
			} finally {
				GameServerPairFixture.TryKill(game);
			}

			string output = await stdout + await stderr;
			Assert.True(game.ExitCode == 0, output);
			Assert.Contains("has written a default 'steamengine.ini'", output);
			int banner = output.IndexOf("Starting SteamEngine (", StringComparison.Ordinal);
			Assert.True(banner >= 0 && banner < output.IndexOf("Loading settings...", StringComparison.Ordinal), output);
			Assert.Equal(banner, output.LastIndexOf("Starting SteamEngine (", StringComparison.Ordinal));
			Assert.DoesNotContain("Compiling scripts...", output);
			Assert.DoesNotContain("Init done.", output);
			Assert.DoesNotMatch(ProblemRE, output);
			var ini = new IniFile(Path.Combine(folder.Path, "steamengine.ini"));
			Assert.True(ini.FileExists);
			Assert.False(ini.GetSection("files").GetValue<bool>("generateMissingDefs"));
		}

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

				string defs = TestCommands.Ask(fixture, client, ".TestBootDefs", "BOOT_DEFS:");
				Assert.Contains("missing=[]", defs);
				// The engine's bits, not defs.def's Sphere 08000 and 020.
				Assert.Contains("attrStatic=64 statfWar=64", defs);
				Assert.Contains("sewingKit=True", defs);

				string dupes = TestCommands.Ask(fixture, client, ".TestBootDupes", "BOOT_DUPES:");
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
	public class BootLogCollection {
		public const string Name = "BootLog";
	}
}
