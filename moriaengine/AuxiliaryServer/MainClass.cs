using System;
using System.Reflection;
using System.Threading;
using SteamEngine.AuxiliaryServer.LoginServer;
using SteamEngine.AuxiliaryServer.SEGameServers;
using SteamEngine.AuxiliaryServer.SphereServers;
using SteamEngine.Common;

namespace SteamEngine.AuxiliaryServer {
	public static class MainClass {
		private static readonly object globalLock = new object();
		internal static AuxiliaryServerHost Host { get; private set; }

		private static readonly CancellationTokenSource exitTokenSource = new CancellationTokenSource();

		static void Main() {
			Common.ParentProcessWatchdog.StartFromEnvironment(); //#785 - exit with the test run that started us, if any

			//name the console window for better recognizability
			Console.Title = "SE Auxiliary Server - " + Assembly.GetExecutingAssembly().Location;

			//backstop for any exception that escapes a background thread's own try/catch -
			//without this, such an exception crashes the process with nothing written to
			//the structured log file, only a raw runtime dump to stderr.
			AppDomain.CurrentDomain.UnhandledException += (sender, e) => {
				Common.Logger.WriteFatal("Unhandled exception on thread '" + Thread.CurrentThread.Name +
					"' (IsTerminating=" + e.IsTerminating + ")",
					e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString()));
			};

			Tools.ExitBinDirectory();

			try {
				Init();

				Thread t = new Thread(delegate() {
					Console.ReadLine();
					exitTokenSource.Cancel();
				});
				t.IsBackground = true;
				t.Start();

				exitTokenSource.Token.WaitHandle.WaitOne();

			} catch (Exception e) {
				Common.Logger.WriteFatal(e);
			} finally {
				Exit();
			}
		}

		/// <summary>Composes the process host and starts its configured listeners.</summary>
		private static void Init() {
			Settings.Init();
			var logger = new Logger();
			Host = new AuxiliaryServerHost(globalLock, exitTokenSource.Token, Settings.LoginServerEndpoint,
				Settings.ConsoleServerEndpoint, Tools.commonPipeName, Settings.TimeZone, SphereServerClientFactory.Init, Settings.KnownGameServersList, logger);
			logger.Init();
			ServerUtils.Init();
			Host.Start();
		}

		/// <summary>Closes any listeners constructed during startup.</summary>
		private static void Exit() {
			Host?.Dispose();
		}

		internal static void CommandExit() {
			exitTokenSource.Cancel();
		}
	}
}
