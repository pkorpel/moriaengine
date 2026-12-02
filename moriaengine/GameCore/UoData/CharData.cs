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
using SteamEngine.Orchestration;

namespace SteamEngine.UoData {
	/// <summary>
	/// Writes a basic chardef for each body model in <see cref="CharDataCatalog"/> that has no chardef in the
	/// scripts. It runs apart from the catalog's loading because it needs the loaded script defs.
	/// </summary>
	internal static class CharData {
		public static void GenerateMissingDefs() {
			var models = Service<CharDataCatalog>.I.BodyModels;
			if (models.Count == 0) {
				return;
			}

			string chardefsPath = Tools.CombineMultiplePaths(Globals.ScriptsPath, "defaults", "chardefs");
			Tools.EnsureDirectory(chardefsPath, true);
			Console.WriteLine("Checking " + LogStr.File("Bodyconv.def") + " to find character models for which we lack chardefs.");
			int numWritten = 0;
			using (StreamWriter scr = File.AppendText(Path.Combine(chardefsPath, "newCharDefsFromMuls.def"))) {
				foreach (int model in models) {
					if (ThingDef.FindCharDef(model) != null) {
						continue;
					}
					if (numWritten == 0) {
						scr.WriteLine("\n\n\n//-------------- Written " + DateTime.Now + " --------------//\n");
					}
					numWritten++;
					scr.WriteLine("");
					scr.WriteLine("[Character 0x" + model.ToString("x", CultureInfo.InvariantCulture) + "]");
					scr.WriteLine("model=0x" + model.ToString("x", CultureInfo.InvariantCulture));
					scr.WriteLine("name=Unknown");
				}
			}
			if (numWritten > 0) {
				Console.WriteLine("Wrote " + numWritten + " basic chardefs (for which there were no chardefs in the scripts), to " + Path.Combine(chardefsPath, "newCharDefsFromMuls.def") + ".");
			}
		}
	}
}
