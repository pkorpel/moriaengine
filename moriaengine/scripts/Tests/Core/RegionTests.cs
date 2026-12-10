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
using SteamEngine.Regions;

namespace SteamEngine.CompiledScripts {

	/// <summary>Reports archive regions and the map's lookup for Tests/Protocol/Core/RegionTests.cs.</summary>
	public static class RegionTests {
		/// <summary>Counts all regions, those loaded from the archive and those a GM changed.</summary>
		[SteamFunction]
		public static void TestRegionCount(Character self) {
			int all = 0, fromScripts = 0, gmModified = 0;
			foreach (StaticRegion r in StaticRegion.AllRegions) {
				all++;
				if (r.IsFromScripts) { fromScripts++; }
				if (r.IsGmModified) { gmModified++; }
			}
			Console.WriteLine("REGION_COUNT: all=" + all + " fromScripts=" + fromScripts + " gmModified=" + gmModified);
		}

		/// <summary>Reports one region's data, or that it doesn't exist.</summary>
		[SteamFunction]
		public static void TestRegionReport(Character self, ScriptArgs sa) {
			string defname = (string) sa.Argv[0];
			FlaggedRegion r = StaticRegion.GetByDefname(defname) as FlaggedRegion;
			if (r == null) {
				Console.WriteLine("REGION_REPORT: " + defname + " exists=False");
				return;
			}
			Console.WriteLine("REGION_REPORT: " + defname + " exists=True name=" + r.Name + " fromScripts=" + r.IsFromScripts +
				" gmModified=" + r.IsGmModified + " flags=0x" + ((int) r.Flags).ToString("x", CultureInfo.InvariantCulture) +
				" events=" + string.Join("+", r.RegionEvents) + " resources=" + string.Join("+", r.RegionResources) +
				" group=" + r.Group + " parent=" + ((r.Parent == null) ? "none" : r.Parent.Defname) + " rects=" + r.Rectangles.Count + " realm=" + r.Realm + " realmTag=" + r.RealmTag + " city=" + r.City + " end");
		}

		/// <summary>
		/// Moves the character "uid defname" names to a spot the map lookup really puts in the archive region, and reports
		/// whether a spell (Clumsy) passes the cast's region check there.
		/// </summary>
		[SteamFunction]
		public static void TestRegionCanCast(Character self, ScriptArgs sa) {
			string[] args = sa.Args.Trim().Trim('"').Split(' ');
			Character caster = (Character) Thing.UidGetCharacter(uint.Parse(args[0], CultureInfo.InvariantCulture));
			string defname = args[1];
			FlaggedRegion region = (FlaggedRegion) StaticRegion.GetByDefname(defname);
			Map map = Map.GetMap(region.Mapplane);

			// The first tile of the region's rectangles that isn't inside a child region.
			foreach (ImmutableRectangle rect in region.Rectangles) {
				for (int x = rect.MinX; x <= rect.MaxX; x++) {
					for (int y = rect.MinY; y <= rect.MaxY; y++) {
						if (map.GetRegionFor(x, y) == region) {
							caster.Go(x, y, map.GetTileZ(x, y), region.Mapplane);
							Console.WriteLine("REGION_CAN_CAST: " + defname + " in=" + (caster.Region == region) +
								" cast=" + SpellDef.GetById(1).CheckPermissionOutgoing(caster));
							return;
						}
					}
				}
			}
			Console.WriteLine("REGION_CAN_CAST: " + defname + " in=False");
		}

		/// <summary>Which region is at m/x/y (what the map lookup really returns).</summary>
		[SteamFunction]
		public static void TestRegionAt(Character self, ScriptArgs sa) {
			byte m = Convert.ToByte(sa.Argv[0], CultureInfo.InvariantCulture);
			int x = Convert.ToInt32(sa.Argv[1], CultureInfo.InvariantCulture);
			int y = Convert.ToInt32(sa.Argv[2], CultureInfo.InvariantCulture);
			Region r = Map.GetMap(m).GetRegionFor(x, y);
			Console.WriteLine("REGION_AT: " + m + "," + x + "," + y + " -> " + ((r == null) ? "none" : r.Defname));
		}
	}
}
