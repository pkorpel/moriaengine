using System;
using System.IO;
using System.Linq;
using SteamEngine.Persistence;
using SteamEngine.Timers;

namespace SteamEngine.CompiledScripts {
	public static class WorldSaveTests {
		// The production timer whose schedule this test saves, moves and restores.
		private static readonly TimerKey autosaveTK = TimerKey.Acquire("PeriodicSave");
		// Per-admin tags retain the original due time and failure-injection state until cleanup.
		private static readonly TagKey originalDueTK = TagKey.Acquire("_worldSaveOriginalDue_");
		private static readonly TagKey originalDueRecordedTK = TagKey.Acquire("_worldSaveOriginalDueRecorded_");
		// Per-admin tags identify the prior successful folder and preserve a null failure path.
		private static readonly TagKey previousFolderTK = TagKey.Acquire("_worldSavePreviousFolder_");
		private static readonly TagKey previousFailurePathTK = TagKey.Acquire("_worldSavePreviousFailurePath_");
		private static readonly TagKey previousFailureWasNullTK = TagKey.Acquire("_worldSavePreviousFailureWasNull_");

		/// <summary>Records shared save state and moves autosave out of the test window until cleanup restores it.</summary>
		[SteamFunction]
		public static void TestWorldSaveBegin(Character self) {
			WorldSaver.FinishPendingWrite();
			Timer timer = Globals.Instance.GetTimer(autosaveTK);
			string previousFailure = WorldSaver.TestWriteFailureFile;
			self.SetTag(previousFailureWasNullTK, previousFailure == null);
			if (previousFailure != null) {
				self.SetTag(previousFailurePathTK, previousFailure);
			}
			if (timer != null) {
				self.SetTag(originalDueTK, DateTime.UtcNow.AddSeconds(timer.DueInSeconds));
				self.SetTag(originalDueRecordedTK, true);
				timer.DueInSeconds = 24 * 60 * 60;
			}
			Console.WriteLine("WORLD_SAVE_BEGIN: timer=" + (timer != null) + " autosaveMinutes=" + Globals.AutosaveMinutes + " |");
		}

		/// <summary>Runs normal and background saves, verifies every saved file, then checks a write failure and recovery.</summary>
		[SteamFunction]
		public static void TestWorldSaveTimings(Character self) {
			Globals.Save();
			SaveTimings normal = WorldSaver.LastTimings;

			// The second request waits for the first write, then starts while its own write is pending.
			Globals.SaveInBackground();
			Globals.SaveInBackground();
			SaveTimings first = WorldSaver.LastTimings;
			WorldSaver.FinishPendingWrite();
			SaveTimings second = WorldSaver.LastTimings;

			bool haveAllTimings = normal != null && first != null && second != null;
			string[] normalFiles = normal == null || string.IsNullOrEmpty(normal.Folder) ? new string[0] : FileNames(normal.Folder);
			string[] folders = haveAllTimings ? new[] { normal.Folder, first.Folder, second.Folder } : new string[0];
			bool sameFiles = haveAllTimings && normalFiles.SequenceEqual(FileNames(first.Folder)) &&
				normalFiles.SequenceEqual(FileNames(second.Folder));
			bool noTmp = haveAllTimings && folders.All(f => !Directory.GetFiles(f, "*.tmp").Any());
			bool allComplete = haveAllTimings && folders
				.All(f => Directory.GetFiles(f, "*.sav").All(EndsWithEof));
			bool everyFileTimed = haveAllTimings && new[] { normal, first, second }.All(t => t.Files.Count == normalFiles.Length);
			bool bytesMatch = haveAllTimings && new[] { normal, first, second }.All(t =>
				t.Files.All(f => f.Bytes > 0 && f.Bytes == new FileInfo(Path.Combine(t.Folder, f.Name + ".sav")).Length));
			bool sumsFit = haveAllTimings && normal.OpenMs + normal.FormatMs + normal.WriteMs <= normal.TotalMs &&
				second.OpenMs + second.FormatMs <= second.PauseMs && second.PauseMs <= second.TotalMs &&
				second.Files.All(f => f.WriteMs > 0);
			bool sameContent = haveAllTimings && new[] { "accounts.sav", "regions.sav" }.All(file =>
				File.ReadAllBytes(Path.Combine(normal.Folder, file)).SequenceEqual(File.ReadAllBytes(Path.Combine(second.Folder, file))));
			bool distinctFolders = haveAllTimings && folders.Distinct(StringComparer.Ordinal).Count() == 3;
			bool modes = haveAllTimings && !normal.Background && first.Background && second.Background;
			bool firstEndedFirst = haveAllTimings && first != second && first.Success;

			// Restore the pre-test failure setting even if formatting or writing throws.
			string originalFailure = (bool) self.GetTag(previousFailureWasNullTK)
				? null
				: (string) self.GetTag(previousFailurePathTK);
			bool formatted;
			SaveTimings failed;
			bool setAside;
			bool nextSaveOk;
			try {
				WorldSaver.TestWriteFailureFile = "regions";
				formatted = Globals.SaveInBackground();
				WorldSaver.FinishPendingWrite();
				failed = WorldSaver.LastTimings;
				string failedFolder = failed.Folder.TrimEnd(Path.DirectorySeparatorChar);
				setAside = !Directory.Exists(failedFolder) && Directory.Exists(failedFolder + ".failed");
			} finally {
				WorldSaver.FinishPendingWrite();
				WorldSaver.TestWriteFailureFile = originalFailure;
			}
			Globals.Save();
			nextSaveOk = WorldSaver.LastTimings.Success;

			Console.WriteLine("WORLD_SAVE_TIMINGS: normal " + normal);
			Console.WriteLine("WORLD_SAVE_TIMINGS: background " + second);
			Console.WriteLine("WORLD_SAVE_TIMING_RESULT: success=" + (haveAllTimings && normal.Success && first.Success && second.Success) + " modes=" + modes +
				" sameFiles=" + sameFiles + " noTmp=" + noTmp + " allComplete=" + allComplete +
				" everyFileTimed=" + everyFileTimed + " bytesMatch=" + bytesMatch + " sumsFit=" + sumsFit +
				" sameContent=" + sameContent + " distinctFolders=" + distinctFolders + " firstEndedFirst=" + firstEndedFirst +
				" files=" + string.Join(",", normalFiles) + " |");
			Console.WriteLine("WORLD_SAVE_WRITE_FAILURE: formatted=" + formatted + " success=" + failed.Success +
				" setAside=" + setAside + " nextSaveOk=" + nextSaveOk + " |");
		}

		/// <summary>Arms the existing autosave timer to run immediately and remembers the prior completed save folder.</summary>
		[SteamFunction]
		public static void TestWorldSaveArmAutosave(Character self) {
			Timer timer = Globals.Instance.GetTimer(autosaveTK);
			SaveTimings previous = WorldSaver.LastTimings;
			if (timer == null || previous == null) {
				throw new InvalidOperationException("The autosave timer and a completed save are required.");
			}
			self.SetTag(previousFolderTK, previous.Folder);
			timer.DueInSeconds = 0;
			Console.WriteLine("WORLD_SAVE_AUTOSAVE_ARMED: timer=True |");
		}

		/// <summary>Reports the actual autosave result and timer re-arm state after the background write completes.</summary>
		[SteamFunction]
		public static void TestWorldSaveAutosaveReport(Character self) {
			WorldSaver.FinishPendingWrite();
			SaveTimings last = WorldSaver.LastTimings;
			Timer timer = Globals.Instance.GetTimer(autosaveTK);
			string previousFolder = (string) self.GetTag(previousFolderTK);
			bool fresh = last != null && !string.Equals(last.Folder, previousFolder, StringComparison.Ordinal);
			bool rearmed = timer != null && timer.DueInSeconds > (Globals.AutosaveMinutes * 60) - 120;
			Console.WriteLine("WORLD_SAVE_AUTOSAVE: fresh=" + fresh + " background=" + last?.Background +
				" success=" + last?.Success + " rearmed=" + rearmed + " |");
		}

		/// <summary>Redirects the following save under a file owned by the test so save-directory creation fails.</summary>
		[SteamFunction]
		public static void TestWorldSaveBlockFolder(Character self, ScriptArgs sa) {
			string blocker = (string) sa.Argv[0];
			E_ShutdownSaveBreaker.Attach();
			Globals.Instance.SetTag(E_ShutdownSaveBreaker.blockedRootTK, Path.Combine(blocker, "saves"));
			Console.WriteLine("WORLD_SAVE_BLOCKED_ROOT: " + blocker + " |");
		}

		/// <summary>Reports the most recently completed save and whether the autosave timer remains armed.</summary>
		[SteamFunction]
		public static void TestWorldSaveReport(Character self) {
			Timer timer = Globals.Instance.GetTimer(autosaveTK);
			SaveTimings last = WorldSaver.LastTimings;
			Console.WriteLine("WORLD_SAVE_REPORT: success=" + last?.Success + " folder=" + last?.Folder +
				" autosaveTimer=" + (timer != null) + " |");
		}

		/// <summary>Removes the blocked root and trigger group before the next save uses the configured path.</summary>
		[SteamFunction]
		public static void TestWorldSaveClearBlockedRoot(Character self) {
			Globals.Instance.RemoveTag(E_ShutdownSaveBreaker.blockedRootTK);
			Globals.Instance.RemoveTriggerGroup(SingletonScript<E_ShutdownSaveBreaker>.Instance);
			Console.WriteLine("WORLD_SAVE_BLOCKED_ROOT: cleared |");
		}

		/// <summary>Finishes writes, restores the old injection and timer schedule, and removes all test-owned tags.</summary>
		[SteamFunction]
		public static void TestWorldSaveCleanup(Character self) {
			WorldSaver.FinishPendingWrite();
			bool restored = true;
			// Restore the injection setting only if setup captured it.
			if (self.GetTag(previousFailureWasNullTK) is bool wasNull) {
				WorldSaver.TestWriteFailureFile = wasNull ? null : (string) self.GetTag(previousFailurePathTK);
				self.RemoveTag(previousFailureWasNullTK);
				self.RemoveTag(previousFailurePathTK);
			}

			// Rearm the original autosave deadline, or make it due if that deadline passed.
			if (self.GetTag(originalDueRecordedTK) is bool) {
				DateTime dueAt = (DateTime) self.GetTag(originalDueTK);
				Timer timer = Globals.Instance.GetTimer(autosaveTK);
				if (timer == null) {
					restored = false;
				} else {
					timer.DueInSeconds = Math.Max(0, (dueAt - DateTime.UtcNow).TotalSeconds);
				}
				self.RemoveTag(originalDueTK);
				self.RemoveTag(originalDueRecordedTK);
			}

			Globals.Instance.RemoveTag(E_ShutdownSaveBreaker.breakWritesTK);
			Globals.Instance.RemoveTag(E_ShutdownSaveBreaker.blockedRootTK);
			Globals.Instance.RemoveTriggerGroup(SingletonScript<E_ShutdownSaveBreaker>.Instance);
			self.RemoveTag(previousFolderTK);
			Console.WriteLine("WORLD_SAVE_CLEANUP: cleaned=" + restored + " |");
		}

		/// <summary>Returns the save files in a stable order for comparing separate save modes.</summary>
		private static string[] FileNames(string folder) {
			return Directory.GetFiles(folder, "*.sav").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
		}

		/// <summary>Checks whether a completed save file ends with the format's required end marker.</summary>
		private static bool EndsWithEof(string file) {
			return File.ReadAllText(file).TrimEnd().EndsWith("[EOF]", StringComparison.Ordinal);
		}
	}
}
