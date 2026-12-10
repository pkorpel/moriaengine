using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core.Lifecycle {
	/// <summary>
	/// #1173 - a deliberate shutdown saves the world first: .exit, and a line typed at the server's own console. A save that
	/// fails only warns and the server still goes down; .exitnosave goes down without a save. A mark on the character, set
	/// before each shutdown and read after the next boot, shows what was saved. Each test owns its servers and removes the
	/// snapshots it made. Plain GMs being refused the shutdown commands is in CommandSetupPermissionTests.
	/// </summary>
	[Collection(ShutdownSaveCollection.Name)]
	public class ShutdownSaveTests {
		private const string Account = "shutdownsave";
		private const string CharName = "Shutdown Saver";
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
		private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(60);

		// One test per way down, each from a fresh world and at most two boots, to stay under test-full's 3 min hang
		// backstop (#1181).

		/// <summary>.exit saves, and the autosave interval comes from steamengine.ini, where a GM can see when it's due.</summary>
		[Fact]
		public void ExitSaves() => WithOwnSnapshots(saves => {
			string first, nextSave, exit;
			using (var fixture = new GameServerPairFixture()) {
				saves(fixture);
				using (var client = TestCommands.Connect(Account, CharName)) {
					first = TestCommands.Ask(fixture, client, ".TestShutdownReport", "SHUTDOWN_SAVE: mark=");
					int mark = fixture.GameOutputSnapshot().Length;
					client.SendSpeech(".nextsave");
					nextSave = ReadMessage(fixture, mark, client, "Next save in");
					TestCommands.Ask(fixture, client, ".TestShutdownMark \"exit\"", "SHUTDOWN_SAVE: marked");
					exit = ExitBy(fixture, () => client.SendSpeech(".exit"));
				}
			}
			Assert.Contains("mark=none", first);
			Assert.Equal("60", Value(first, "autosaveMinutes"));
			Assert.Matches(@"^Next save in 0:5\d:\d\d, interval is 60 minutes$", nextSave);
			Assert.Contains("Saving world data", exit);
			Assert.DoesNotContain("the world is NOT saved", exit);

			Assert.Contains("mark=exit", ReportAfterBoot());
		});

		/// <summary>
		/// Saves that fail. One whose writes fail leaves a half-written folder: it's set aside (*.failed), so no boot tries it,
		/// and the autosave timer is set again for the next try. One that can't even make its folder: the same timer, and .exit
		/// only warns and goes down anyway. The world on disk stays the last good save.
		/// </summary>
		[Fact]
		public void AFailedSaveOnlyWarnsAndLeavesTheLastGoodSave() => WithOwnSnapshots(saves => {
			string before, afterFailedWrites, setAside, afterFailedFolder, exit;
			using (var fixture = new GameServerPairFixture()) {
				saves(fixture);
				using (var client = TestCommands.Connect(Account, CharName)) {
					// A good save, then one whose file writes fail.
					MarkAndSave(fixture, client, "good save");
					before = TestCommands.Ask(fixture, client, ".TestShutdownReport", "SHUTDOWN_SAVE: mark=");
					TestCommands.Ask(fixture, client, ".TestShutdownMark \"failed save\"", "SHUTDOWN_SAVE: marked");
					TestCommands.Ask(fixture, client, ".TestShutdownBreakSaveWrites", "SHUTDOWN_SAVE: next save's writes broken");
					SaveAndWait(fixture, client, expectFailure: true);
					afterFailedWrites = TestCommands.Ask(fixture, client, ".TestShutdownReport", "SHUTDOWN_SAVE: mark=");
					setAside = TestCommands.Ask(fixture, client, ".TestShutdownFailedSaveReport", "SHUTDOWN_SAVE: failed save");

					// Block save folder creation below a file the test owns, without touching the last good save.
					string blocker = Path.GetTempFileName();
					try {
						TestCommands.Ask(fixture, client, ".TestShutdownBreakSaveFolder \"" + blocker + "\"",
							"SHUTDOWN_SAVE: blocked save root under " + blocker + " |");
						SaveAndWait(fixture, client, expectFailure: true);
						afterFailedFolder = TestCommands.Ask(fixture, client, ".TestShutdownReport", "SHUTDOWN_SAVE: mark=");
						exit = ExitBy(fixture, () => client.SendSpeech(".exit"));
					} finally {
						File.Delete(blocker);
					}
				}
			}
			Assert.Contains("autosaveTimer=True", before);
			Assert.Contains("autosaveTimer=True", afterFailedWrites);
			Assert.Contains("setAside=True", setAside);
			Assert.Contains("autosaveTimer=True", afterFailedFolder);
			Assert.Contains("The shutdown save failed, the world is NOT saved. Shutting down anyway.", exit);

			// The half-written folder isn't tried, and the failed saves wrote nothing else.
			Assert.Contains("mark=good save", ReportAfterBoot());
		});

		/// <summary>.exitnosave goes down without saving: the next boot finds the save before it.</summary>
		[Fact]
		public void ExitNoSaveDoesntSave() => WithOwnSnapshots(saves => {
			string exit;
			using (var fixture = new GameServerPairFixture()) {
				saves(fixture);
				using (var client = TestCommands.Connect(Account, CharName)) {
					MarkAndSave(fixture, client, "good save");
					TestCommands.Ask(fixture, client, ".TestShutdownMark \"no save\"", "SHUTDOWN_SAVE: marked");
					exit = ExitBy(fixture, () => client.SendSpeech(".exitnosave"));
				}
			}
			Assert.Contains("Exiting without saving the world", exit);
			Assert.DoesNotContain("Saving world data", exit);

			Assert.Contains("mark=good save", ReportAfterBoot());
		});

		/// <summary>A line at the server's own console saves, as .exit.</summary>
		[Fact]
		public void AConsoleLineSaves() => WithOwnSnapshots(saves => {
			string exit;
			using (var fixture = new GameServerPairFixture()) {
				saves(fixture);
				using (var client = TestCommands.Connect(Account, CharName)) {
					TestCommands.Ask(fixture, client, ".TestShutdownMark \"console\"", "SHUTDOWN_SAVE: marked");
				}
				exit = ExitBy(fixture, () => fixture.SendGameConsoleLine(""));
			}
			Assert.Contains("Saving world data", exit);

			Assert.Contains("mark=console", ReportAfterBoot());
		});

		/// <summary>
		/// #1190 - a save that fails to load (its things.sav lost the EOF marker): the boot falls back to the save before it,
		/// and that world still has every region of the archive map, never logging "No world region defined".
		/// </summary>
		[Fact]
		public void AFallbackLoadKeepsTheRegions() => WithOwnSnapshots(saves => {
			string before;
			string savesDir;
			using (var fixture = new GameServerPairFixture()) {
				saves(fixture);
				savesDir = Path.Combine(fixture.RepoRoot, "saves");
				using (var client = TestCommands.Connect(Account, CharName)) {
					before = TestCommands.Ask(fixture, client, ".TestShutdownRegionReport", "SHUTDOWN_REGIONS:");
					MarkAndSave(fixture, client, "good save");
					ExitBy(fixture, () => client.SendSpeech(".exitnosave"));
				}
			}

			// A copy of that save, newer than any (a day folder far ahead) and broken: the boot tries it first.
			string dayDir = Directory.GetDirectories(savesDir).Where(d => !d.EndsWith("2000-01-01", StringComparison.Ordinal))
				.OrderBy(d => d, StringComparer.Ordinal).Last();
			string good = Directory.GetDirectories(dayDir).Where(d => !d.Contains(".failed")).OrderBy(d => d, StringComparer.Ordinal).Last();
			string broken = Path.Combine(savesDir, "2099-12-31", "23_59_59");
			Directory.CreateDirectory(broken);
			foreach (string file in Directory.GetFiles(good)) {
				File.Copy(file, Path.Combine(broken, Path.GetFileName(file)));
			}
			string things = Path.Combine(broken, "things.sav");
			File.WriteAllLines(things, File.ReadAllLines(things).Where(line => line.Trim() != "[EOF]"));

			string after, output;
			using (var fixture = GameServerPairFixture.BootPreservingSaves()) {
				using (var client = ConnectAs(fixture)) {
					Assert.Contains("mark=good save", TestCommands.Ask(fixture, client, ".TestShutdownReport", "SHUTDOWN_SAVE: mark="));
					after = TestCommands.Ask(fixture, client, ".TestShutdownRegionReport", "SHUTDOWN_REGIONS:");
				}
				output = fixture.GameOutputSnapshot();
			}
			Assert.Contains("Loading failed", output);
			Assert.DoesNotContain("No world region defined", output);
			Assert.Matches(@"count=\d{3,} world=\w+ here=\w+", before);
			Assert.Equal(before, after);
		});

		/// <summary>
		/// Runs a test that records the snapshot baseline on its first pair through the given callback, and removes every
		/// snapshot made after it, the deliberately broken and set-aside ones included, once all its pairs have stopped.
		/// </summary>
		private static void WithOwnSnapshots(Action<Action<GameServerPairFixture>> test) {
			SaveSnapshots saves = null;
			try {
				test(fixture => saves = SaveSnapshots.Record(fixture));
			} finally {
				saves?.RemoveCreated();
			}
		}

		/// <summary>Boots on what the last server saved: a clean boot, and the character's mark.</summary>
		private static string ReportAfterBoot() {
			using var fixture = GameServerPairFixture.BootPreservingSaves();
			fixture.AssertCleanBoot();
			using var client = ConnectAs(fixture);
			string report = TestCommands.Ask(fixture, client, ".TestShutdownReport", "SHUTDOWN_SAVE: mark=");
			// Booted from a save, the autosave is set again.
			Assert.Contains("autosaveTimer=True", report);
			return report;
		}

		/// <summary>Logs in as the character the saved world already has, and waits until it is in the world.</summary>
		private static TestGameClient ConnectAs(GameServerPairFixture fixture) {
			var (client, characters) = TestGameClient.Connect(Account, Account);
			try {
				TestCommands.Select(client, characters, CharName);
				client.ReadPacketPayload(0x55, Wait);
				return client;
			} catch {
				client.Dispose();
				throw;
			}
		}

		/// <summary>Marks the character and saves it, the last good save a later boot should find.</summary>
		private static void MarkAndSave(GameServerPairFixture fixture, TestGameClient client, string mark) {
			TestCommands.Ask(fixture, client, ".TestShutdownMark \"" + mark + "\"", "SHUTDOWN_SAVE: marked");
			SaveAndWait(fixture, client);
		}

		/// <summary>Runs a GM's .save and waits for the command to finish, consuming its failure message if expected.</summary>
		private static void SaveAndWait(GameServerPairFixture fixture, TestGameClient client, bool expectFailure = false) {
			int mark = fixture.GameOutputSnapshot().Length;
			client.SendSpeech(".save");
			Assert.True(fixture.WaitForGameOutputSince("commands 'save'", mark, Wait),
				"No end of the .save:\n" + fixture.GameOutputSnapshot().Substring(mark));
			if (expectFailure) {
				ReadMessage(fixture, mark, client, "The save failed, see the server log.");
			}
		}

		/// <summary>Does what shuts the server down, waits for it to go, and returns its output from then on.</summary>
		private static string ExitBy(GameServerPairFixture fixture, Action shutDown) {
			int mark = fixture.GameOutputSnapshot().Length;
			shutDown();
			Assert.True(fixture.WaitForGameExit(ExitWait), "GameCore didn't go down. Output:\n" + fixture.GameOutputSnapshot().Substring(mark));
			Assert.Equal(0, fixture.GameProcessExitCode);
			return fixture.GameOutputSnapshot().Substring(mark);
		}

		/// <summary>Reads system messages until one starts with <paramref name="start"/>, failing with all it saw if none does.</summary>
		private static string ReadMessage(GameServerPairFixture fixture, int mark, TestGameClient client, string start) {
			DateTime until = DateTime.UtcNow + Wait;
			List<string> seen = new List<string>();
			try {
				while (true) {
					string message = client.ReadSystemMessage(until - DateTime.UtcNow);
					if (message.StartsWith(start, StringComparison.Ordinal)) {
						return message;
					}
					seen.Add(message);
				}
			} catch (TimeoutException) {
				Assert.Fail("No message starting '" + start + "'. Seen: [" + string.Join("] [", seen) + "]. Server output:\n" +
					fixture.GameOutputSnapshot().Substring(mark));
				throw;
			}
		}

		private static string Value(string line, string key) {
			Match m = Regex.Match(line, @"\b" + key + @"=(\S+)");
			Assert.True(m.Success, "No " + key + "= in: " + line);
			return m.Groups[1].Value;
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public class ShutdownSaveCollection {
		public const string Name = "ShutdownSave";
	}
}
