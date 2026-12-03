using System;
using System.IO;

namespace SteamEngine.RemoteConsole {
	public class Logger : Common.Logger {

		public static void Init(LogStrDisplay display) {
			OnConsoleWrite += display.WriteThreadSafe;
			OnConsoleWriteLine += display.WriteLineThreadSafe;

			// RemoteConsole displays logs in the window and does not need a local log file.
			// OpenFile(new Logger());
		}

		protected override string GetFilepath() {
			//DateTime.Now.GetDateTimeFormats()[4]
			DateTime dtnow = DateTime.Now;
			string filename = string.Format("SteamEngine.RemoteConsole.{0}-{1}-{2}.log",
				dtnow.Year, dtnow.Month.ToString("00"), dtnow.Day.ToString("00"));
			return Path.Combine("logs", filename);
		}
	}
}
