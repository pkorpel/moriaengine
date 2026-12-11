using System;
using System.Collections.Generic;
using System.IO;
using SteamEngine.Persistence;

namespace SteamEngine.CompiledScripts {
	/// <summary>#1173 - server side of Tests/Protocol/Core/Lifecycle/ShutdownSaveTests.cs: a mark on the character, set before a shutdown and read
	/// after the next boot, shows whether the shutdown saved.</summary>
	public static class ShutdownSaveTests {
		// Identifies the world state written by the shutdown path under test.
		private static readonly TagKey markTK = TagKey.Acquire("_shutdownSaveMark_");
		// Names the production timer whose loaded state the test reports.
		private static readonly SteamEngine.Timers.TimerKey autosaveTK = SteamEngine.Timers.TimerKey.Acquire("PeriodicSave"); //scripts/Basic/PeriodicSave.scp

		/// <summary>Sets the mark the next boot reads back.</summary>
		[SteamFunction]
		public static void TestShutdownMark(Character self, ScriptArgs sa) {
			self.SetTag(markTK, sa.Args.Trim().Trim('"'));
			Console.WriteLine("SHUTDOWN_SAVE: marked " + self.GetTag(markTK) + " |");
		}

		/// <summary>Reports the mark, the autosave interval and whether the autosave timer is armed.</summary>
		[SteamFunction]
		public static void TestShutdownReport(Character self) {
			object mark = self.GetTag(markTK);
			Console.WriteLine("SHUTDOWN_SAVE: mark=" + (mark ?? "none") + " autosaveMinutes=" + Globals.AutosaveMinutes +
				" autosaveTimer=" + (Globals.Instance.GetTimer(autosaveTK) != null) + " |");
		}

		/// <summary>Reports whether the most recent synchronous `.save` completed and names its snapshot.</summary>
		[SteamFunction]
		public static void TestShutdownSaveReport(Character self) {
			SaveTimings timings = WorldSaver.LastTimings;
			Console.WriteLine("SHUTDOWN_SAVE_TIMINGS: success=" + timings?.Success + " folder=" + timings?.Folder + " |");
		}

		/// <summary>The next save fails after its folder is made: a folder stands where each of its files should go.</summary>
		[SteamFunction]
		public static void TestShutdownBreakSaveWrites(Character self) {
			E_ShutdownSaveBreaker.Attach();
			Globals.Instance.SetTag(E_ShutdownSaveBreaker.breakWritesTK, true);
			Console.WriteLine("SHUTDOWN_SAVE: next save's writes broken |");
		}

	}

	/// <summary>Redirects saves to a blocked folder or breaks the next save's writes, as armed by tags on <see cref="Globals"/>.
	/// As the latter opens its first file, a folder is made where each file is to go (both the .sav BackupsManager writes and
	/// WorldSaver's own .sav.tmp), so each File.Create fails, whichever of this and BackupsManager runs first.</summary>
	/// <remarks>A trigger group, not a plugin: a holder runs its trigger groups before its plugins, and the redirect has to come
	/// before E_BackupsManager_Global picks the save folder in @beforeSave. Not named *_global, so only an armed world runs it.
	/// Its tags live on the saved Globals, so a test must only arm it for saves that fail.</remarks>
	public partial class E_ShutdownSaveBreaker : CompiledTriggerGroup {
		// Present while the next save's writes are to fail; the save that hits it removes it.
		internal static readonly TagKey breakWritesTK = TagKey.Acquire("_shutdownSaveBreakWrites_");
		// The save root to use instead of the configured one: a path below a file, which no save can create.
		internal static readonly TagKey blockedRootTK = TagKey.Acquire("_shutdownSaveBlockedRoot_");

		/// <summary>Puts the breaker on the world as its newest trigger group, so it runs before BackupsManager.</summary>
		internal static void Attach() {
			Globals world = Globals.Instance;
			E_ShutdownSaveBreaker breaker = SingletonScript<E_ShutdownSaveBreaker>.Instance;
			world.RemoveTriggerGroup(breaker);
			world.AddTriggerGroup(breaker);
		}

		/// <summary>Redirects a save to the test's blocker root when one is armed.</summary>
		public void On_BeforeSave(Globals world, ScriptArgs sa) {
			if (world.GetTag(blockedRootTK) is string blockedRoot) {
				sa.Argv[0] = blockedRoot;
			}
		}

		/// <summary>
		/// When armed, breaks this one save: clears the arming tag, records the save's folder, and puts a folder where each
		/// file of the save is to go, so every write fails.
		/// </summary>
		public void On_OpenSaveStream(Globals world, ScriptArgs sa) {
			if (!world.HasTag(breakWritesTK)) {
				return;
			}
			// Break only this save: record its folder, then block every file it is about to write.
			world.RemoveTag(breakWritesTK);
			string folder = string.Concat(sa.Argv[0]);
			List<string> names = new List<string>();
			if (sa.Argv[1] is string) {
				names.Add((string) sa.Argv[1]); //this one isn't open yet
			}
			foreach (SteamEngine.Persistence.IBaseClassSaveCoordinator coordinator in SteamEngine.Persistence.ObjectSaver.AllCoordinators) {
				names.Add(coordinator.FileNameToSave);
			}
			foreach (string name in names) {
				Directory.CreateDirectory(Path.Combine(folder, name + ".sav"));
				Directory.CreateDirectory(Path.Combine(folder, name + ".sav.tmp"));
			}
			Console.WriteLine("SHUTDOWN_SAVE: save files blocked in " + folder + " |");
		}
	}
}
