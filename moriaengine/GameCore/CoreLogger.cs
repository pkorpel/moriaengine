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
using System.Globalization;
using System.IO;
using SteamEngine.Common;

namespace SteamEngine {
	/// <summary>
	/// Selects the game server's dated log file when <see cref="Orchestration.LoggerService"/> starts file logging.
	/// </summary>
	public class CoreLogger : Logger {
		private readonly string logPath;

		private CoreLogger(string logPath) => this.logPath = logPath;

		/// <summary>
		/// Starts writing to the dated game log in <paramref name="directory"/>, until
		/// <see cref="Logger.StopLoggingToFile"/>; returns the file's path.
		/// </summary>
		internal static string StartLoggingToFile(string directory) =>
			OpenFile(new CoreLogger(Path.GetFullPath(directory)));

		protected override string GetFilepath() {
			string filename = string.Format(CultureInfo.InvariantCulture,
				"SteamEngine.GameServer.{0:yyyy-MM-dd}.log", DateTime.Now);
			return Path.Combine(logPath, filename);
		}
	}
}
