/*
	This program is free software; you can redistribute it and/or modify
	it under the terms of the GNU General Public License as published by
	the Free Software Foundation; either version 2 of the License, or
	(at your option) any later version.

	This program is distributed in the hope that it will be useful,
	but WITHOUT ANY WARRANTY; without even the implied warranty of
	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
	GNU General Public License for more details.

	You should have received a copy of the GNU General Public License
	along with this program; if not, write to the Free Software
	Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA  02111-1307  USA
	Or visit http://www.gnu.org/copyleft/gpl.html
*/

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using SteamEngine.AuxiliaryLink;
using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.LScript;
using SteamEngine.Networking;
using SteamEngine.Orchestration;
using SteamEngine.Persistence;
using SteamEngine.Regions;
using SteamEngine.UoData;
using SteamEngine.Timers;

namespace SteamEngine {
	public static class MainClass {

		//public static Logger logger;

		//Lock ordering (#17): globalLock must always be acquired BEFORE any other lock that's
		//also held nested with it (e.g. MovementState.queue) - never the reverse. This matters
		//because globalLock is taken implicitly by every incoming packet handler
		//(GameConnectionHostService supplies the host gate used for dispatch and lifecycle),
		//so any code path that's reachable from packet handling and also takes a second lock
		//fixes that second lock's position as "nested inside globalLock" for every other caller
		//of that same lock to stay consistent with. See MovementState.Cycle for a concrete case
		//that used to invert this (queue taken first, globalLock nested inside) and was fixed to
		//match.
		internal static readonly object globalLock = new object();

		private static readonly CancellationTokenSource exitTokenSource = new CancellationTokenSource();
		private static ServiceOrchestrator coreServices;
		private static CoreRoot coreRoot;
		private static ConsoleLogRelay consoleLogs;
		// Temporary production allowlist while some core services are experimental.
		// Once all core services are ready, discover them instead of listing them here.
		private static readonly Type[] coreServiceCandidates = [
			typeof(CoreClassManager),
			typeof(FunctionRegistry),
			typeof(CoreCompiledFunctionsRegistrar),
			typeof(ScriptCatalog),
			typeof(TriggerGroupCatalog),
			typeof(CoreCompiledTriggerGroupsRegistrar),
			typeof(ProcessSettingsBootstrap),
			typeof(AuxiliaryLinkService),
			typeof(TileDataCatalog),
			typeof(MultiDataCatalog),
			typeof(CharDataCatalog),
			typeof(MapDataCatalog),
			typeof(GameClientService),
			typeof(GameConnectionHostService),
			typeof(GameListenerService),
			typeof(TimerScheduler),
		];

		internal sealed record CoreRoot(ITileDataCatalog TileData, ICharDataCatalog CharData, IAuxiliaryLink AuxiliaryLink,
			IGameListener GameListener, IGameClients GameClients, ITimerScheduler Timers);

		/// <summary>Starts the production core services using the shard's INI and first-run defaults.</summary>
		internal static StartupResult<CoreRoot> StartCoreServices(string iniPath, AuxiliaryLinkEndpoint auxiliaryEndpoint = null) {
			StartLogCapture();
			// Every settings type in GameCore is loaded and published, including those only static callers read.
			coreServices = new ServiceOrchestrator(coreServiceCandidates,
				settingsCandidates: ServiceOrchestrator.DiscoverSettings(typeof(MainClass).Assembly),
				externals: [consoleLogs, new CoreAssemblies([typeof(MainClass).Assembly, typeof(LogStr).Assembly]),
					auxiliaryEndpoint ?? new AuxiliaryLinkEndpoint(Tools.commonPipeName, Path.GetFullPath(".")),
					new AuxiliaryConsoleHost(), new GameServerProtocol(), new GameHostGate(globalLock), new ProgressLogObserver()]);
			var store = new SharpConfigStore(iniPath);
			return coreServices.Start<CoreRoot>(store, allCandidates: true);
		}

		/// <summary>Releases the process-lifetime services and their compatibility registrations.</summary>
		internal static void StopCoreServices() {
			coreServices?.Dispose();
			coreServices = null;
			coreRoot = null;
			consoleLogs?.Dispose();
			consoleLogs = null;
		}

		/// <summary>Starts console history before settings and the orchestrated services are available.</summary>
		private static void StartLogCapture() {
			if (consoleLogs != null) return;
			consoleLogs = new ConsoleLogRelay(AuxiliaryLinkConfiguration.DefaultConsoleLogEntries);
			consoleLogs.Start();
		}

		public static CancellationToken ExitToken {
			get { return exitTokenSource.Token; }
		}

		//public static bool nativeConsole = false;

		//private static Queue nativeCommands=null;

		//internal static ConsConn winConsole;

		//method: winConsoleCommand
		//caled by the wincosole via reflection
		//public static void winConsoleCommand(string data) {
		//    if (RunLevelManager.RunLevel == RunLevel.Running || RunLevelManager.RunLevel == RunLevel.AwaitingRetry) {
		//        if (nativeConsole && nativeCommands!=null) {
		//            lock (nativeCommands.SyncRoot) {
		//                nativeCommands.Enqueue(data);
		//            }
		//        } else {
		//            Logger.WriteWarning("SteamEngine.MainClass.winConsoleCommand() method called, even if SteamEngine is not runnig under native console!");
		//        }
		//    }
		//}

		//method: WinStart
		//invoked instead of the Main() by the Winconsole if the server is run as console
		//as the argument it gets Methodinfo of a method that sends its string argument to the console
		//this also creates a ConsConn instance with an fake acc with admin plevel to represent the console
		//public static void WinStart(object consSend) {
		//    //this is run if the server is started by the WinConsole
		//    try {
		//        nativeCommands=new Queue();
		//        nativeConsole=true;
		//        winConsole=new ConsConn((StringToSend) consSend);
		//    } catch (Exception e) {
		//        Console.WriteLine (e);
		//        return;
		//    }
		//    SteamMain();
		//}

		public static void Main() {
			ParentProcessWatchdog.StartFromEnvironment(); //#785 - exit with the test run that started us, if any
			SteamMain();
		}

		[SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes")]
		private static void SteamMain() {
			StartLogCapture();
			//name the console window for better recognizability
			Console.Title = "SE Game Server - " + Assembly.GetExecutingAssembly().Location;

			//backstop for any exception that escapes a background thread's own try/catch
			//(e.g. the timer thread, a socket callback) - without this, such an exception
			//crashes the process with nothing written to the structured log file, only a
			//raw runtime dump to stderr.
			AppDomain.CurrentDomain.UnhandledException += (sender, e) => {
				Logger.WriteFatal("Unhandled exception on thread '" + Thread.CurrentThread.Name +
					"' (IsTerminating=" + e.IsTerminating + ")",
					e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));
			};

			try {
				DynamicAssemblyResolver.Register();
				HighPerformanceTimer.Init();
				Tools.ExitBinDirectory();
				if (!Init()) {
					RunLevelManager.SetDead();
					return;
				}

				//Thread t = new Thread(Cycle);
				//t.IsBackground = true;
				//t.Name = "Main cycle thread";
				//t.Start();lk

				Console.WriteLine("Init done.");
				coreRoot.AuxiliaryLink.AnnounceReady();

				Thread t = new Thread(delegate () {
					Console.ReadLine();
					lock (globalLock) { //#1173 - Enter at the server's own console is a shutdown too, it saves as .exit does
						SaveAndExit();
					}
				});
				t.IsBackground = true;
				t.Start();

				exitTokenSource.Token.WaitHandle.WaitOne();

			} catch (ShowMessageAndExitException smaee) {
				Logger.WriteFatal(smaee);
				smaee.Show();
			} catch (ThreadAbortException) {
				RunLevelManager.SetShutdown();
				Logger.WriteFatal("Initialization process aborted");
			} catch (Exception globalexp) {
				Logger.WriteFatal(globalexp);
			} finally {
				Exit();
			}
		}

		private sealed record ScriptGenerationRoot;

		private static IEnumerable<Type> ScriptServiceCandidates(Assembly scriptsAssembly) {
			yield return typeof(ScriptsClassManager);
			yield return typeof(CompiledFunctionsRegistrar);
			yield return typeof(LScriptFunctionsRegistrar);
			yield return typeof(CompiledTriggerGroupsRegistrar);
			yield return typeof(ScriptRegistrar);
			yield return typeof(LScriptTriggerGroupsRegistrar);
			yield return typeof(Scripting.Speech.LScriptSpeechRegistrar);
			yield return typeof(LegacyScriptSectionHandler);
			yield return typeof(ScriptSectionLoader);
			// Enumerated inside the orchestrator's planning failure boundary.
			foreach (var candidate in ServiceOrchestrator.DiscoverScripts(scriptsAssembly)) {
				yield return candidate;
			}
			yield return typeof(ScriptFilesService);
			yield return typeof(DefTriggerGroupLinker);
		}

		private static bool LoadScriptGeneration() {
			Assembly scriptsAssembly = ClassManager.ScriptsAssembly;
			return coreServices.LoadScripts<ScriptGenerationRoot>(ScriptServiceCandidates(scriptsAssembly), allCandidates: true,
				new ScriptAssemblies([scriptsAssembly]), ScriptLoader.FreezeRegistrations(Globals.ScriptsPath))
				is ScriptLoadResult<ScriptGenerationRoot>.Loaded;
		}

		private static bool Init() {

			Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;

			RunLevelManager.SetStartup();

			// The core services: the logger (which writes the banner), settings, then the client data. Their progress and
			// timings are logged by the orchestrator's observer. The first boot writes steamengine.ini and exits.
			switch (StartCoreServices("steamengine.ini")) {
				case StartupResult<CoreRoot>.Running running:
					coreRoot = running.Root;
					break;
				case StartupResult<CoreRoot>.DefaultsWritten:
					Logger.StaticWriteLine("SteamEngine has written a default 'steamengine.ini' for you. Please take a look at it, change whatever you want, and then run SteamEngine again to get started.");
					CommandExit();
					return false;
				default:
					CommandExit();
					return false;
			}

			using (StopWatch.StartAndDisplay("Server Initialisation")) {
				if (ExitToken.IsCancellationRequested || !CompilerInvoker.CompileScripts(true)) {
					return false;
				}
				if (!LoadScriptGeneration()) {
					return false;
				}
				SoundMul.Init();
				coreRoot.TileData.GenerateMissingDefs();
				coreRoot.CharData.GenerateMissingDefs();
				WorldSaver.Load(coreRoot.Timers);
				ClassManager.CheckCodeMadeDefs(); //#1163, #1369 - after the world, so it can't be what made them exist in time
				//}

				//Server.Init();
				coreRoot.GameListener.StartListening();

				//Region.ResolveLoadedRegions();
				Map.Init();   //Sectors are created and items sorted on startup.
				ClassManager.InitScripts();
				ScriptedLocResxBridge.RegisterAll();
				PluginDef.Init();

				//Globals.UnPauseServerTime();
				RunLevelManager.UnsetStartup();
				RunLevelManager.SetRunning();

				Logger.WriteDebug("triggering @startup");
				Globals.Instance.TryTrigger(TriggerKey.startup, new ScriptArgs(true));

				//if (!Globals.fastStartUp) {
				Console.WriteLine("Checking to see if any scripts have changed.");
				Globals.Resync();
				//}

				coreRoot.Timers.StartDispatch();

				return true;
			}
		}

		public static void CollectGarbage() {
			PoolBase.ClearAll();
			GC.Collect();
			GC.WaitForPendingFinalizers();
			WeakRefDictionaryUtils.PurgeAll();
		}

		//this clears any static fields that could reference any game objects.
		//this is used for clearing a failed load attempt.
		public static void ClearWorld() {
			//Logger.WriteWarning("Clearing the world.");

			Thing.ClearAll();
			AbstractAccount.ClearAll();
			Globals.ClearAll();
			Map.ClearAllDynamicStuff();
			ObjectSaver.ClearJobs();
			OpenedContainers.ClearAll();
			Commands.ClearGMCommandsCache();
			AosToolTips.ClearCache();
			ItemOnGroundUpdater.ClearCache();

			Console.WriteLine("World cleared");
		}

		/// <summary>
		/// Reloads the changed <c>.scp</c>/<c>.def</c> files. The changed files are read first; only applying them runs
		/// with the game clock stopped at the startup run level, between two broadcasts to the players. Nothing is
		/// paused or announced when nothing changed. The <c>.resync</c> command calls it with globalLock held; the boot call
		/// after <c>@startup</c> doesn't take globalLock, and runs before the timers start dispatching.
		/// </summary>
		internal static void ResyncScriptFiles() {
			var scriptFiles = Service<IScriptFilesService>.Instance;
			var resync = scriptFiles.PrepareResync();
			if (resync == null) {
				return;
			}
			Sanity.IfTrueThrow(!RunLevelManager.IsRunning, "!RunLevelManager.IsRunning @ ResyncScriptFiles");

			// Apply at the startup run level, which also stops the game clock, and announce it.
			PacketSequences.BroadCast("Server is pausing for script resync...");
			RunLevelManager.SetStartup();
			bool completed = false;
			try {
				scriptFiles.ApplyResync(resync);
				completed = true;
			} finally {
				RunLevelManager.UnsetStartup();
				if (completed) {
					PacketSequences.BroadCast("Script resync finished.");
				}
			}
		}

		//returns false if nothing was changing, otherwise true
		internal static bool TryResyncCompiledScripts() {
			if (CompilerInvoker.FindIfSourcesHaveChanged()) {
				RecompileScripts();
				return true;
			}
			return false;
		}

		internal static void RecompileScripts() {
			using (StopWatch.StartAndDisplay("Recompiling scripts...")) {
				Commands.commandRunning = false;

				RunLevelManager.SetRecompiling();

				if (WorldSaver.Save()) {

					PacketSequences.BroadCast("Server is pausing for script recompiling...");

					Logger.WriteDebug("triggering @shutdown");
					Globals.Instance.TryTrigger(TriggerKey.shutdown, new ScriptArgs(false));
					OpenedContainers.SendRemoveAllOpenedContainersFromView();
					coreRoot.GameClients.BackupLinksToCharacters();

					ForgetAll();
					if (!LoadAll()) {
						//RunLevels.SetAwaitingRetry pauses everything except console connections & listening for console
						//connections & native commands, though SE doesn't care what they type, and whatever it is,
						//SE calls RetryRecompilingScripts. So, "retry", "recompile", "resync", "r", and "die you evil compiler"
						//(and whatever else they try) would all make SE attempt to recompile. Except for "exit", which, well,
						//exits.
						RunLevelManager.SetAwaitingRetry();
						PacketSequences.BroadCast("Script recompiling failed, pausing until it has been retried and succeeds.");
						/*while ((keepRunning) && commandsPaused) {
							System.Windows.Forms.Application.DoEvents();
							System.Threading.Thread.Sleep(20);
						}*/
					} else {    //If recompiling fails, we do not run this section. Instead, after a recompile succeeds,
								//the same code will be run in RetryRecompilingScripts.
						ScriptRecompilingSucceeded();
					}
				} else {//saving failed
					RunLevelManager.UnsetRecompiling();
				}
			}
		}

		//This is only for use by RetryRecompilingScripts and RecompileScripts, and exists only because
		//they run the same code, and it's always good to avoid unnecessary duplication, which could lead
		//to the separate versions getting out of sync when someone changes one but misses the other.
		private static void ScriptRecompilingSucceeded() {
			CollectGarbage();
			//RunLevelManager.SetPaused();	//Switch to paused until relinking & garbage collection have completed.
			coreRoot.GameClients.RemoveBackupLinks();

			RunLevelManager.UnsetRecompiling();

			PacketSequences.BroadCast("Script recompiling finished.");
		}

		internal static void RetryRecompilingScripts() {
			Sanity.IfTrueThrow(!RunLevelManager.IsAwaitingRetry, "!RunLevelManager.IsAwaitingRetry in RetryRecompilingScripts()");
			RunLevelManager.UnsetAwaitingRetry();

			ForgetAll();
			if (!LoadAll()) {

				RunLevelManager.SetAwaitingRetry();
				PacketSequences.BroadCast("Script recompiling failed, remaining paused.");
			} else {
				ScriptRecompilingSucceeded();
			}
		}

		private static void ForgetAll() {
			RunLevelManager.SetShutdown();

			ClearWorld();
			coreRoot.Timers.Clear();
			coreServices.UnloadScripts();
			LocManager.ForgetInstancesFromAssembly(ClassManager.ScriptsAssembly);
			LocManager.ForgetInstancesOfType(typeof(ScriptedLocStringCollection));
			//CompilerInvoker.UnLoadScripts();//bye-bye to all stored assemblies and such that are not core-related
			ClassManager.ForgetScripts();//bye-bye to all storec types
											  //TriggerGroup.UnloadAll();//bye-bye to all triggergroups and their triggers
			ThingDef.ForgetAll();//clear thingdef constructors etc.
			PluginDef.ForgetAll();//clear plugindef constructors etc.
								  //GroundTileType.ForgetScripts();			//unload all the Script objects which Script itself keeps (for getting scripts by name - used by Map for asking t_rock, etc, if it is the type of a specific map tileID).
			Service<IScriptCatalog>.I.ForgetAll();//the self-registered scripts (defs, gumps, speech) go; trigger groups went with their services
			Constant.ForgetAll();
			TestSuite.ForgetAll();
			ObjectSaver.ForgetScripts();
			DeepCopyFactory.ForgetScripts();
			ScriptLoader.ForgetScripts();//unload scripted loaders :)
			AbstractDef.ForgetScripts();//unload scripted defGetters
			AbstractSkillDef.ForgetAll();
			//Region.UnloadScripts();
			//ExportImport.UnloadScripts();
			Map.ForgetScripts();
			FieldValue.ForgetScripts();

			RunLevelManager.UnsetShutdown();
			Console.WriteLine("Scripts unloaded");
		}

		//reload everything, including recompile
		//this does basically the same as Init(), only less :)
		private static bool LoadAll() {
			RunLevelManager.SetStartup();
			ObjectSaver.ClearJobs();

			if (!CompilerInvoker.CompileScripts(false)) {
				RunLevelManager.UnsetStartup();
				return false;
			}
			if (!LoadScriptGeneration()) {
				RunLevelManager.UnsetStartup();
				return false;
			}
			//ExportImport.Init();
			//if (!Globals.fastStartUp) {
			Service<ITriggerGroupCatalog>.I.ReAddGlobals();
			WorldSaver.Load(coreRoot.Timers);
			ClassManager.CheckCodeMadeDefs(); //#1163, #1369
			//}
			coreRoot.GameClients.ReLinkCharacters();
			Map.Init();
			ClassManager.InitScripts();
			PluginDef.Init();

			RunLevelManager.UnsetStartup();
			//Globals.UnPauseServerTime();
			//Region.ResolveLoadedRegions();


			Logger.WriteDebug("triggering @startup");
			Globals.Instance.TryTrigger(TriggerKey.startup, new ScriptArgs(false));
			return true;
		}

		//private static void HandleNativeCmds() {
		//    if (nativeCommands!=null && nativeCommands.Count>0) {
		//        string cmd;
		//        lock (nativeCommands.SyncRoot) {
		//            cmd=nativeCommands.Dequeue() as string;
		//        }
		//        if (cmd!=null) {
		//            winConsole.DoCommand(cmd);
		//        }
		//    }
		//}

		//private static void Cycle() {
		//    Console.WriteLine("Starting Main Loop");
		//    Timers.Timer.StartTimerThread();

		//    Thread.Sleep(5);

		//    while (!signalExit.WaitOne(5, false)) {
		//        if (RunLevelManager.IsRunning) {
		//            lock (globalLock) {
		//                SteamEngine.Packets.NetState.ProcessAll();
		//            }
		//        }
		//    }

		//    Console.WriteLine("Leaving Main Loop");
		//}

		internal static void CommandExit() {
			exitTokenSource.Cancel();
		}

		/// <summary>#1173 - a deliberate shutdown (.exit, the console's exit) saves the world first. Called with globalLock
		/// held, as a command is. A save that fails, or throws, only warns: the server goes down anyway, as the user chose.</summary>
		[SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes")]
		internal static void SaveAndExit() {
			if (exitTokenSource.IsCancellationRequested) {
				return; //already going down
			}
			if (RunLevelManager.IsRunning) {
				bool saved = false;
				try {
					saved = Globals.TrySave();
				} catch (Exception e) {
					Logger.WriteError(e);
				}
				if (!saved) {
					Logger.WriteWarning("The shutdown save failed, the world is NOT saved. Shutting down anyway.");
				}
			} else {
				Logger.WriteWarning("Shutting down without a save: the server isn't running (" + RunLevelManager.RunLevel + ").");
			}
			GoDown();
		}

		/// <summary>#1173 - .exitnosave: down at once, no save. Called with globalLock held.</summary>
		internal static void ExitWithoutSave() {
			if (exitTokenSource.IsCancellationRequested) {
				return; //already going down
			}
			GoDown();
		}

		//#1173 - the run level drops from Running while globalLock is still held, so nothing queued behind this command (a
		//GM's .save, an autosave on the timer thread) saves a world the main thread is already taking apart in Exit()
		private static void GoDown() {
			RunLevelManager.SetShutdown();
			exitTokenSource.Cancel();
		}

		[SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes")]
		private static void Exit() {
			try {
				WorldSaver.FinishPendingWrite(); //#1209 - an autosave still being written finishes first
			} catch (Exception e) {
				Logger.WriteError(e); //the rest of the shutdown must run
			}
			RunLevelManager.SetShutdown();
			coreRoot?.GameListener.StopListening();
			// Outside globalLock: the worker may be waiting for it with a due timer.
			coreRoot?.Timers.Stop();
			Console.WriteLine("Shutdown...");
			if (Globals.Instance != null) { //is null when first run (and writing steamengine.ini)
				Logger.WriteDebug("triggering @shutdown");
				Globals.Instance.TryTrigger(TriggerKey.shutdown, new ScriptArgs(true));
			}
			// Finish any active game callback and forget the queued timers before releasing client data.
			lock (globalLock) {
				coreRoot?.Timers.Clear();
				RunLevelManager.SetDead();
				StopCoreServices();
			}
		}
	}
}
