using System;
using System.Globalization;
using System.IO;

namespace SteamEngine.AuxiliaryServer {
	public class Logger : Common.Logger {

		internal static void Init() {
			OpenFile(new Logger());

		}


		protected override string GetFilepath() {
			//DateTime.Now.GetDateTimeFormats()[4]
			DateTime dtnow = DateTime.Now;
			CultureInfo ci = CultureInfo.InvariantCulture;
			string filename = string.Concat("SteamEngine.AuxiliaryServer.",
				dtnow.Year.ToString("0000", ci), "-", dtnow.Month.ToString("00", ci), "-", dtnow.Day.ToString("00", ci), ".log");
			return Path.Combine(Settings.LogPath, filename);
		}
	}
}
