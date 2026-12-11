using System;
using System.IO;
using System.Linq;
using Xunit;

using SteamEngine.Tests.Fixtures;

namespace SteamEngine.Tests.Protocol.Core.Lifecycle {
	/// <summary>Checks deliberate shutdown save choices and failed shutdown persistence.</summary>
	public sealed class ShutdownSaveTests {
		private const string Account = "shutdownsave";
		private const string CharName = "Shutdown Saver";
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
		private static readonly TimeSpan ExitWait = TimeSpan.FromSeconds(60);

		/// <summary>Reloads the `.exit` save and checks the console-line snapshot on disk.</summary>
		[Fact]
		public void ExitAndConsoleSavesPersist() => SaveSnapshots.AcrossRestart(first => {
			// Let .exit save the marker as part of shutdown.
			using var client = TestCommands.Connect(Account, CharName);
			TestCommands.Ask(first, client, ".TestShutdownMark \"exit\"", "SHUTDOWN_SAVE: marked");
			string exit = ExitBy(first, () => client.SendSpeech(".exit"));
			Assert.Contains("Saving world data", exit);
			Assert.DoesNotContain("the world is NOT saved", exit);
		}, second => {
			// The second boot reads the .exit save, then writes a distinct marker on console shutdown.
			second.AssertCleanBoot();
			string savesDir = Path.Combine(second.RepoRoot, "saves");
			using var client = TestCommands.ConnectExisting(Account, CharName);
			Assert.Contains("mark=exit ", ReadReport(second, client));
			TestCommands.Ask(second, client, ".TestShutdownMark \"console\"", "SHUTDOWN_SAVE: marked");
			string[] beforeConsole = SaveDirectories(savesDir);
			string exit = ExitBy(second, () => second.SendGameConsoleLine(""));
			Assert.Contains("Saving world data", exit);
			string thingsPath = Assert.Single(SaveDirectories(savesDir).Except(beforeConsole)
				.Select(dir => Path.Combine(dir, "things.sav")).Where(File.Exists));
			string[] things = File.ReadAllLines(thingsPath);
			Assert.Contains("tag._shutdownSaveMark_=\"console\"", things, StringComparer.OrdinalIgnoreCase);
			Assert.Equal("[EOF]", things.Last().Trim());
		});

		/// <summary>Checks that `.exitnosave` leaves the last valid save untouched.</summary>
		[Fact]
		public void ExitNoSaveLeavesTheLastGoodWorld() => SaveSnapshots.AcrossRestart(first => {
			// Measure the snapshots only after the last good save and before the no-save shutdown.
			string savesDir = Path.Combine(first.RepoRoot, "saves");
			using var client = TestCommands.Connect(Account, CharName);
			MarkAndSave(first, client, "good save");
			TestCommands.Ask(first, client, ".TestShutdownMark \"no save\"", "SHUTDOWN_SAVE: marked");
			string[] beforeNoSave = SaveDirectories(savesDir);
			string exit = ExitBy(first, () => client.SendSpeech(".exitnosave"));
			Assert.Contains("Exiting without saving the world", exit);
			Assert.DoesNotContain("Saving world data", exit);
			Assert.Equal(beforeNoSave, SaveDirectories(savesDir));
		}, AssertGoodSaveLoaded);

		/// <summary>Checks that a failed shutdown save still exits and the next boot loads the last complete world.</summary>
		[Fact]
		public void FailedExitSaveLeavesTheLastGoodWorld() => SaveSnapshots.AcrossRestart(first => {
			// Keep one complete save and inject a write failure only for the shutdown save.
			using var client = TestCommands.Connect(Account, CharName);
			MarkAndSave(first, client, "good save");
			TestCommands.Ask(first, client, ".TestShutdownMark \"failed exit\"", "SHUTDOWN_SAVE: marked");
			TestCommands.Ask(first, client, ".TestShutdownBreakSaveWrites", "SHUTDOWN_SAVE: next save's writes broken");
			string exit = ExitBy(first, () => client.SendSpeech(".exit"));
			Assert.Contains("The shutdown save failed, the world is NOT saved. Shutting down anyway.", exit);
		}, AssertGoodSaveLoaded);

		/// <summary>Checks that the last complete snapshot supplied the loaded character and its saved marker.</summary>
		private static void AssertGoodSaveLoaded(GameServerPairFixture fixture) {
			fixture.AssertCleanBoot();
			using var client = TestCommands.ConnectExisting(Account, CharName);
			Assert.Contains("mark=good save ", ReadReport(fixture, client));
		}

		/// <summary>Reads the character's persisted marker and checks that the autosave timer is armed.</summary>
		private static string ReadReport(GameServerPairFixture fixture, TestGameClient client) {
			string report = TestCommands.Ask(fixture, client, ".TestShutdownReport", "SHUTDOWN_SAVE: mark=");
			Assert.Contains("autosaveTimer=True", report);
			return report;
		}

		/// <summary>Sets a marker and creates the last known-good save.</summary>
		private static void MarkAndSave(GameServerPairFixture fixture, TestGameClient client, string mark) {
			TestCommands.Ask(fixture, client, ".TestShutdownMark \"" + mark + "\"", "SHUTDOWN_SAVE: marked");
			SaveAndWait(fixture, client);
		}

		/// <summary>Runs a synchronous GM save and verifies its successful result message.</summary>
		private static void SaveAndWait(GameServerPairFixture fixture, TestGameClient client) {
			int saveMark = fixture.GameOutputSnapshot().Length;
			client.SendSpeech(".save");
			Assert.True(fixture.WaitForGameOutputSince("commands 'save'", saveMark, Wait),
				"No end of the .save:\n" + fixture.GameOutputSnapshot().Substring(saveMark));
			string report = TestCommands.Ask(fixture, client, ".TestShutdownSaveReport", "SHUTDOWN_SAVE_TIMINGS:");
			Assert.Contains("success=True", report);
		}

		/// <summary>Returns every day and snapshot directory in stable order for a no-save comparison.</summary>
		private static string[] SaveDirectories(string savesDir) =>
			Directory.GetDirectories(savesDir, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal).ToArray();

		/// <summary>Sends the shutdown action, waits for process exit and returns the output produced after the action.</summary>
		private static string ExitBy(GameServerPairFixture fixture, Action shutDown) {
			int mark = fixture.GameOutputSnapshot().Length;
			shutDown();
			Assert.True(fixture.WaitForGameExit(ExitWait), "GameCore didn't go down. Output:\n" + fixture.GameOutputSnapshot().Substring(mark));
			Assert.Equal(0, fixture.GameProcessExitCode);
			return fixture.GameOutputSnapshot().Substring(mark);
		}
	}
}
