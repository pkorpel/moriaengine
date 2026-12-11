using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using SteamEngine.Tests.Protocol;
using Xunit;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>
	/// The "full-boot tier" from the test-harness plan: spawns real AuxiliaryServer.dll and
	/// GameCore.dll child processes (same binaries build.ps1 runs), against the real repo
	/// working directory (steamengine.ini, uo-files/, saves/) - NOT the fast-tier
	/// EngineTestFixture's isolated temp dir, which is irrelevant here since these are separate
	/// OS processes with their own independent static state.
	///
	/// Mirrors build.ps1's "-Run Both" logic: AuxiliaryServer gets its own dedicated stdin pipe
	/// held open for the the whole fixture lifetime (its Main() blocks on Console.ReadLine() in
	/// a background thread and shuts the process down the instant that returns - see build.ps1
	/// for the full explanation), since without an explicit redirect it would inherit whatever
	/// this test process's own stdin happens to be.
	/// </summary>
	public sealed class GameServerPairFixture : IDisposable {
		public const int LoginPort = 2593;
		public const int GamePort = 2595;

		private Process auxProcess;
		private readonly Process gameProcess;
		private FileStream portLock;
		private readonly List<Action> afterShutdownCleanup = new();
		private readonly StringBuilder gameOutput = new StringBuilder();
		private readonly object gameOutputLock = new object();

		public string RepoRoot { get; }

		/// <summary>Must stay the ONLY public constructor - xunit's ICollectionFixture DI
		/// requires exactly one with zero (or DI-resolvable) parameters, used by every other
		/// test file's parameterless `new GameServerPairFixture()` via that mechanism. Both a
		/// second public constructor overload AND a default-valued `bool` parameter on this one
		/// broke ALL of them, caught the hard way when adding this (xunit's activation tries to
		/// DI-resolve every parameter, including ones with a C# default value, and fails since
		/// `bool` isn't a fixture type). See BootPreservingSaves() below for the non-DI path.</summary>
		public GameServerPairFixture() : this(false) {
		}

		/// <summary>Skips the snapshot-wiping below entirely, so this boot loads whatever a
		/// PRIOR fixture instance (in the same test, already Dispose()d) left behind in saves/ -
		/// needed to test a real save -> restart -> reload round trip (#434), which every other
		/// fixture usage deliberately avoids (see the wipe's own reasoning just below). Only for
		/// a SECOND fixture instance, manually constructed (not via ICollectionFixture DI) in
		/// the same test, after a first default-constructed one has already produced the save
		/// being reloaded.</summary>
		public static GameServerPairFixture BootPreservingSaves() {
			return new GameServerPairFixture(true);
		}

		/// <summary>Boots the saved world with teardown cleanup registered before either process starts.</summary>
		internal static GameServerPairFixture BootPreservingSaves(Action cleanup) =>
			new(true, cleanup: cleanup);

		/// <summary>Boots the last saved world without its auxiliary peer, which the caller starts when it wants it.</summary>
		internal static GameServerPairFixture BootSavedWorldWithoutAuxiliary() => new(true, startAuxiliary: false);

		private static string ServerRoot => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

		private static string ServerBinary(string project) => Path.Combine(ServerRoot, project, "bin",
			Environment.GetEnvironmentVariable("PERF_CONFIG") ?? "Debug",
			Path.GetFileName(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)), "SteamEngine." + project + ".dll");

		internal static Process StartIsolatedGameCore(string workingDirectory) =>
			StartHeldOpenStdin("dotnet", ServerBinary("GameCore"), workingDirectory);

		private GameServerPairFixture(bool preserveSaves, bool startAuxiliary = true, Action cleanup = null) {
			// Tests/bin/Debug/<tfm> -> up 4 levels -> the moriaengine/moriaengine repo root,
			// regardless of whatever Environment.CurrentDirectory the fast-tier fixture (if it
			// ran in this same process) already changed.
			this.RepoRoot = ServerRoot;

			// A process killed mid-run (e.g. a hung/duplicate `dotnet test` invocation, or this
			// fixture's own previous collection being torn down mid-save) can leave behind a
			// save snapshot under saves/ whose only account isn't "protocoltest" - GameCore
			// auto-loads the most recent snapshot on boot, and the account-auto-creation login
			// flow (TestEnableAutoAccountCreation) only actually creates "protocoltest" when it
			// would be the very first account ever, not on any missing-account login attempt.
			// A stale leftover account from an unrelated test run silently breaks every test in
			// THIS run with LoginDeniedReason=0 (NoAccount) cascades that have nothing to do with
			// whatever's actually being tested. Delete every snapshot EXCEPT the git-tracked
			// "2000-01-01/00_00_00" bootstrap skeleton (saves/2000-01-01/00_00_00/*.sav) before
			// every fixture boot, so each test collection's GameCore process always starts from
			// that known-clean world - NOT by wiping saves/ outright, which removes the
			// bootstrap skeleton itself and makes WorldSaver.Load() fail after 3 attempts with
			// nothing at all to load (confirmed the hard way: don't repeat this).
			string savesDir = Path.Combine(this.RepoRoot, "saves");
			if (!preserveSaves && Directory.Exists(savesDir)) {
				foreach (string snapshotDateDir in Directory.GetDirectories(savesDir)) {
					if (Path.GetFileName(snapshotDateDir) == "2000-01-01") {
						foreach (string snapshotTimeDir in Directory.GetDirectories(snapshotDateDir)) {
							if (Path.GetFileName(snapshotTimeDir) != "00_00_00") {
								Directory.Delete(snapshotTimeDir, true);
							}
						}
					} else {
						Directory.Delete(snapshotDateDir, true);
					}
				}
			}

			//#785 - one server pair at a time, across processes too: every pair binds the same fixed
			//ports and shares saves/, so a second concurrent run (another dotnet test, or a run that
			//was "stopped" but is still alive) used to make every class of both runs fail with
			//"Game server never appeared"/LoginDenied noise. The OS drops the lock with the process.
			this.portLock = AcquirePortLock();
			if (cleanup != null) {
				this.RegisterAfterShutdownCleanup(cleanup);
			}

			//#1551 - the servers are built for the same target framework as this test assembly, whose folder is named after it
			string auxDll = ServerBinary("AuxiliaryServer");
			string gameDll = ServerBinary("GameCore");

			DateTime bootStarted = DateTime.UtcNow;
			ProgressLog.Write("BOOT: starting AuxiliaryServer + GameCore");

			// Real bug found and fixed here: if anything from this point on throws (most
			// commonly the boot-timeout a few lines down, when GameCore's own nested script
			// compile stalls under sandbox CPU contention), the constructor never returns an
			// object for xUnit to Dispose() - so without this try/catch, the already-spawned
			// auxProcess/gameProcess were silently abandoned, still running, still holding
			// the fixed ports. Observed directly: a single run leaked 9 separate orphaned
			// pairs this way over its lifetime, each one making every SUBSEQUENT collection's
			// own compile step slower (more sandbox CPU contention from the growing pile of
			// already-stuck processes), cascading one transient hiccup into a pathological
			// whole-run spiral instead of one isolated failure.
			try {
				// Check the binaries before starting either process so startup and teardown use one failure path.
				if (!File.Exists(auxDll)) {
					throw new FileNotFoundException("AuxiliaryServer not built - run build.ps1 first.", auxDll);
				}
				if (!File.Exists(gameDll)) {
					throw new FileNotFoundException("GameCore not built - run build.ps1 first.", gameDll);
				}

				if (startAuxiliary) {
					StartAuxiliary();
				}

				this.gameProcess = StartHeldOpenStdin("dotnet", gameDll, this.RepoRoot);
				this.gameProcess.OutputDataReceived += (s, e) => {
					if (e.Data != null) {
						lock (this.gameOutputLock) {
							this.gameOutput.AppendLine(e.Data);
						}
					}
				};
				//#785 - stderr too: a crashing GameCore (e.g. exit 134, an abort) writes its fatal error
				//and stack trace there, and that was being thrown away
				this.gameProcess.ErrorDataReceived += (s, e) => {
					if (e.Data != null) {
						lock (this.gameOutputLock) {
							this.gameOutput.AppendLine("[stderr] " + e.Data);
						}
					}
				};
				this.gameProcess.BeginOutputReadLine();
				this.gameProcess.BeginErrorReadLine();

				int bootSeconds = BootSeconds();
				if (!this.WaitForGameOutput("Init done.", TimeSpan.FromSeconds(bootSeconds))) {
					throw new TimeoutException(this.gameProcess.HasExited ?
						"GameCore exited during boot (code " + this.gameProcess.ExitCode + "). Output:\n" + this.gameOutput :
						"GameCore did not reach 'Init done.' in " + bootSeconds + "s. Output so far:\n" + this.gameOutput);
				}
			} catch (Exception e) {
				ProgressLog.Write("BOOT FAILED after " + (int) (DateTime.UtcNow - bootStarted).TotalSeconds + "s: " + FirstLine(e.Message));
				try {
					this.StopAndCleanup();
				} catch (Exception cleanupError) {
					throw new AggregateException("Server startup and cleanup failed.", e, cleanupError);
				}
				throw;
			}
			ProgressLog.Write("READY: servers up in " + (int) (DateTime.UtcNow - bootStarted).TotalSeconds + "s");
			ServerHealth.Reset(this);
		}

		public bool GameProcessHasExited {
			get { return this.gameProcess.HasExited; }
		}

		public int GameProcessExitCode {
			get { return this.gameProcess.HasExited ? this.gameProcess.ExitCode : 0; }
		}

		/// <summary>Starts the fixture-owned auxiliary peer and drains both output streams.</summary>
		internal void StartAuxiliary() {
			if (auxProcess != null) throw new InvalidOperationException("AuxiliaryServer is already started.");
			auxProcess = StartHeldOpenStdin("dotnet", ServerBinary("AuxiliaryServer"), RepoRoot);
			auxProcess.OutputDataReceived += (s, e) => { };
			auxProcess.ErrorDataReceived += (s, e) => { };
			auxProcess.BeginOutputReadLine();
			auxProcess.BeginErrorReadLine();
		}

		/// <summary>Stops only this fixture's peer, leaving GameCore and its loaded world running.</summary>
		internal void StopAuxiliary() {
			TryKill(auxProcess);
			auxProcess?.Dispose();
			auxProcess = null;
		}

		/// <summary>#1173 - waits for GameCore to go down on its own (.exit, the console); false if it's still up.</summary>
		public bool WaitForGameExit(TimeSpan timeout) {
			if (!this.gameProcess.WaitForExit((int) timeout.TotalMilliseconds)) {
				return false;
			}
			this.gameProcess.WaitForExit(); //and its last output read
			return true;
		}

		/// <summary>#1173 - a line typed at GameCore's own console: any line shuts it down (Main's Console.ReadLine).</summary>
		public void SendGameConsoleLine(string line) {
			this.gameProcess.StandardInput.WriteLine(line);
			this.gameProcess.StandardInput.Flush();
		}

		private static FileStream AcquirePortLock() {
			//machine-wide (temp dir), not per checkout: the ports are shared by every worktree
			string path = Path.Combine(Path.GetTempPath(), "moria-protocol-servers.lock");
			DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15); //the previous collection's pair may still be shutting down
			while (true) {
				try {
					return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
				} catch (IOException) {
					if (DateTime.UtcNow >= deadline) {
						ProgressLog.Write("BOOT FAILED: another protocol test run holds the server ports");
						throw new InvalidOperationException("Another protocol test run is using the server ports (" + path +
							" is locked). Stop it first - scripts/test-full.sh --kill-stale kills leftover runs.");
					}
					System.Threading.Thread.Sleep(500);
				}
			}
		}

		private void ReleasePortLock() {
			if (this.portLock != null) {
				this.portLock.Dispose();
				this.portLock = null;
			}
		}

		/// <summary>Registers disk cleanup that must wait until both child processes have stopped.</summary>
		internal void RegisterAfterShutdownCleanup(Action cleanup) {
			this.afterShutdownCleanup.Add(cleanup);
		}

		/// <summary>How long a boot may take to reach Init done: MORIA_BOOT_SECONDS, or 90. Every boot compiles all scripts,
		/// which took about 50 s on a loaded machine (2026-11-03), so the old 60 s failed whole restart tests.</summary>
		private static int BootSeconds() {
			return int.TryParse(Environment.GetEnvironmentVariable("MORIA_BOOT_SECONDS"), out int seconds) && (seconds > 0) ? seconds : 90;
		}

		private static string FirstLine(string text) => LineAt(text, 0);

		/// <summary>#929 - a CRITICAL in the server fails no test, and one went unseen for as long as a
		/// party could form. The run says so, once per distinct message.</summary>
		private void ReportCriticals() {
			HashSet<string> seen = new HashSet<string>();
			foreach (string line in Lines(this.GameOutputSnapshot())) {
				int at = line.IndexOf("CRITICAL:", StringComparison.Ordinal);
				if ((at >= 0) && seen.Add(line.Substring(at))) {
					ProgressLog.Write(line.Substring(at, Math.Min(line.Length - at, 180)).TrimEnd());
				}
			}
		}

		public string GameOutputSnapshot() {
			lock (this.gameOutputLock) {
				return this.gameOutput.ToString();
			}
		}

		/// <summary>The text from the index to the end of its line, without the line ending. The output is captured on
		/// this machine, so its lines end with <see cref="Environment.NewLine"/>.</summary>
		public static string LineAt(string output, int index) {
			int end = output.IndexOf(Environment.NewLine, index, StringComparison.Ordinal);
			return (end < 0) ? output.Substring(index) : output.Substring(index, end - index);
		}

		/// <summary>The lines of output captured on this machine, without their <see cref="Environment.NewLine"/> endings.</summary>
		public static string[] Lines(string output) => output.Split(Environment.NewLine);

		/// <summary>Fails on any ERROR, WARNING, CRITICAL or FATAL line GameCore logged before "Init done.".</summary>
		/// <remarks>Loading drops what it can't read with a logged problem and boots anyway, so a clean log is the only sign.</remarks>
		internal void AssertCleanBoot() {
			string output = this.GameOutputSnapshot();
			string boot = output.Substring(0, output.IndexOf("Init done.", StringComparison.Ordinal));
			var problems = new List<string>();
			foreach (string line in Lines(boot)) {
				if (ProblemRE.IsMatch(line)) {
					problems.Add(line.Trim());
				}
			}
			Assert.True(problems.Count == 0, problems.Count + " problems at boot:" + Environment.NewLine +
				string.Join(Environment.NewLine, problems));
		}

		private static readonly System.Text.RegularExpressions.Regex ProblemRE = new(@"\b(ERROR|WARNING|CRITICAL|FATAL):");

		public bool WaitForGameOutput(string marker, TimeSpan timeout) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (DateTime.UtcNow < deadline) {
				lock (this.gameOutputLock) {
					if (this.gameOutput.ToString().Contains(marker)) {
						return true;
					}
				}
				if (this.gameProcess.HasExited) {
					return false;
				}
				System.Threading.Thread.Sleep(100);
			}
			return false;
		}

		/// <summary>
		/// Same as <see cref="WaitForGameOutput"/>, but only considers text appended at or after
		/// <paramref name="sincePosition"/> (a length previously captured via
		/// <see cref="GameOutputSnapshot"/>) - needed for any marker/log line that more than one
		/// test method in the same fixture can legitimately print (e.g. a generic "GOLD_CHECK:"
		/// debug line used by several scenarios). Plain WaitForGameOutput would otherwise report
		/// success instantly off an EARLIER test's leftover occurrence, before this call's own
		/// triggering action has even run - a real bug this caught: a later test's "withdraw"
		/// read a stale GOLD_CHECK line from the test before it and silently passed on the wrong
		/// numbers.
		/// </summary>
		public bool WaitForGameOutputSince(string marker, int sincePosition, TimeSpan timeout) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (DateTime.UtcNow < deadline) {
				lock (this.gameOutputLock) {
					int searchFrom = Math.Max(0, sincePosition - marker.Length);
					if (this.gameOutput.ToString(searchFrom, this.gameOutput.Length - searchFrom).Contains(marker)) {
						return true;
					}
				}
				if (this.gameProcess.HasExited) {
					return false;
				}
				System.Threading.Thread.Sleep(100);
			}
			return false;
		}

		private static Process StartHeldOpenStdin(string fileName, string arguments, string workingDirectory) {
			var psi = new ProcessStartInfo(fileName, "\"" + arguments +  "\"" ) {
				WorkingDirectory = workingDirectory,
				RedirectStandardInput = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false,
			};
			// GameCore's own script-compile step shells out to a nested "dotnet build"1
			// (MsBuildLauncher.cs). A long test session accumulates many idle MSBuild/
			// VBCSCompiler node-reuse server processes; inherited by this child process, this
			// stops its own nested builds from trying to hand off to one of those (observed
			// hanging indefinitely at "Compiling scripts..." otherwise) instead of always
			// spawning a fresh node.
			psi.Environment["MSBUILDDISABLENODEREUSE"] = "1";
			//#785 - the server exits on its own if this test process dies (ParentProcessWatchdog),
			//instead of living on as an orphan that holds the ports
			psi.Environment[SteamEngine.Common.TestHarness.CommandsVariable] = "1"; //#951 - Test* commands for this server only
			psi.Environment[SteamEngine.Common.ParentProcessWatchdog.EnvironmentVariable] = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
			var proc = Process.Start(psi);
			// Never written to or closed, but by SendGameConsoleLine - see class comment.
			return proc;
		}

		/// <summary>Stops the servers, cleans their owned resources, and reports critical server output.</summary>
		public void Dispose() {
			try {
				this.StopAndCleanup();
			} finally {
				ReportCriticals();
			}
		}

		/// <summary>Stops both servers and runs registered cleanup only after they exit, before releasing the port lock.</summary>
		private void StopAndCleanup() {
			var errors = new List<Exception>();
			try {
				TryKill(this.gameProcess);
				TryKill(this.auxProcess);
				// Leave snapshots alone if a process might still be writing them.
				if (this.gameProcess is { HasExited: false } || this.auxProcess is { HasExited: false }) {
					throw new TimeoutException("A server did not stop; after-shutdown cleanup was skipped.");
				}

				// Run every registered action even when another action fails.
				foreach (Action cleanup in this.afterShutdownCleanup) {
					try {
						cleanup();
					} catch (Exception error) {
						errors.Add(error);
					}
				}
				ProgressLog.Write("STOPPED: servers shut down");
			} finally {
				this.ReleasePortLock();
			}
			if (errors.Count != 0) {
				throw new AggregateException("Cleanup after server shutdown failed.", errors);
			}
		}

		internal static void TryKill(Process proc) {
			try {
				if (proc != null && !proc.HasExited) {
					proc.Kill(true); //#785 - the whole tree, including GameCore's nested script-compile builds
					proc.WaitForExit(5000);
				}
			} catch (InvalidOperationException) {
			}
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public class GameServerPairCollection : ICollectionFixture<GameServerPairWithAdminFixture> {
		public const string Name = "GameServerPair";
	}
}
