using System;
using System.IO;
using System.Threading;
using Xunit;

using SteamEngine.Tests.Fixtures;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Checks saves on the live shared world: completed files, autosave scheduling and distinct failure paths.</summary>
	[Collection(GameServerPairCollection.Name)]
	public sealed class WorldSaveTests : ProtocolTest {
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

		public WorldSaveTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Checks ordinary, background, autosave, failed-write and failed-folder saves on one running pair.</summary>
		[Fact]
		public void RunningWorldSavesCompleteAndRearmAutosave() {
			// Keep snapshots until the shared pair stops so its backup index remains valid.
			this.Servers.RegisterAfterShutdownCleanup(SaveSnapshots.Record(this.Servers).RemoveCreated);
			TestGameClient admin = this.Scope.Admin;
			this.Scope.RegisterCleanup(() =>
				Assert.Contains("cleaned=True", this.Scope.Ask(admin, ".TestWorldSaveCleanup", "WORLD_SAVE_CLEANUP:")));

			admin.SendSpeech(".nextsave");
			string nextSave = ReadMessage(admin, "Next save in");
			Assert.Matches(@"^Next save in 0:\d\d:\d\d, interval is 60 minutes$", nextSave);

			string start = this.Scope.Ask(admin, ".TestWorldSaveBegin", "WORLD_SAVE_BEGIN:");
			Assert.Contains("timer=True", start);
			Assert.Contains("autosaveMinutes=60", start);

			int timingsMark = this.Servers.GameOutputSnapshot().Length;
			string failure = this.Scope.Ask(admin, ".TestWorldSaveTimings", "WORLD_SAVE_WRITE_FAILURE:");
			Assert.Contains("formatted=True success=False setAside=True nextSaveOk=True", failure);
			string output = this.Servers.GameOutputSnapshot().Substring(timingsMark);
			string timings = Assert.Single(GameServerPairFixture.Lines(output),
				line => line.Contains("WORLD_SAVE_TIMING_RESULT:", StringComparison.Ordinal));
			foreach (string part in new[] { "success=True", "modes=True", "sameFiles=True", "noTmp=True", "allComplete=True",
					"everyFileTimed=True", "bytesMatch=True", "sumsFit=True", "sameContent=True", "distinctFolders=True",
					"firstEndedFirst=True" }) {
				Assert.Contains(part, timings);
			}
			Assert.Contains("things.sav", timings);
			Assert.Contains("Save timings: pause=", output);

			this.Scope.Ask(admin, ".TestWorldSaveArmAutosave", "WORLD_SAVE_AUTOSAVE_ARMED:");
			string autosave = WaitForAutosave();
			Assert.Contains("fresh=True", autosave);
			Assert.Contains("background=True", autosave);
			Assert.Contains("success=True", autosave);
			Assert.Contains("rearmed=True", autosave);

			string blocker = Path.GetTempFileName();
			this.Scope.RegisterCleanup(() => File.Delete(blocker));
			// The command parser reads '\' as an escape, so the path goes with '/', which every platform accepts.
			string blockerArg = blocker.Replace('\\', '/');
			this.Scope.Ask(admin, ".TestWorldSaveBlockFolder \"" + blockerArg + "\"", "WORLD_SAVE_BLOCKED_ROOT:");
			string failedFolder = SaveAndReport(admin);
			Assert.Contains("success=False", failedFolder);
			Assert.Contains("folder=" + Path.Combine(blockerArg, "saves"), failedFolder, StringComparison.Ordinal);
			Assert.Equal("The save failed, see the server log.", ReadMessage(admin, "The save failed"));
			Assert.Contains("autosaveTimer=True", failedFolder);

			this.Scope.Ask(admin, ".TestWorldSaveClearBlockedRoot", "WORLD_SAVE_BLOCKED_ROOT: cleared");
			string successfulSave = SaveAndReport(admin);
			Assert.Contains("success=True", successfulSave);
		}

		/// <summary>Waits for a new completed background save from the real PeriodicSave timer.</summary>
		private string WaitForAutosave() {
			DateTime deadline = DateTime.UtcNow + Wait;
			string report;
			// Poll the save's completed timing record rather than sleeping for a guessed callback duration.
			do {
				report = this.Scope.Ask(this.Scope.Admin, ".TestWorldSaveAutosaveReport", "WORLD_SAVE_AUTOSAVE:");
				if (report.Contains("fresh=True", StringComparison.Ordinal)) {
					return report;
				}
				Thread.Sleep(100);
			} while (DateTime.UtcNow < deadline);
			Assert.Fail("The real autosave did not complete before the deadline: " + report);
			return report;
		}

		/// <summary>Runs `.save`, then reads the save operation's completed timing record.</summary>
		private string SaveAndReport(TestGameClient client) {
			int mark = this.Servers.GameOutputSnapshot().Length;
			client.SendSpeech(".save");
			Assert.True(this.Servers.WaitForGameOutputSince("commands 'save'", mark, Wait),
				"No end of the .save:\n" + this.Servers.GameOutputSnapshot().Substring(mark));
			return this.Scope.Ask(client, ".TestWorldSaveReport", "WORLD_SAVE_REPORT:");
		}

		/// <summary>Reads ordered system messages until one begins with the requested text.</summary>
		private static string ReadMessage(TestGameClient client, string start) {
			DateTime deadline = DateTime.UtcNow + Wait;
			var seen = new System.Collections.Generic.List<string>();
			// The message stream is ordered, so skip only unrelated messages before the expected reply.
			while (DateTime.UtcNow < deadline) {
				string message = client.ReadSystemMessage(deadline - DateTime.UtcNow);
				seen.Add(message);
				if (message.StartsWith(start, StringComparison.Ordinal)) {
					return message;
				}
			}
			Assert.Fail("No system message starting '" + start + "'. Seen: [" + string.Join("] [", seen) + "]");
			return string.Empty;
		}
	}
}
