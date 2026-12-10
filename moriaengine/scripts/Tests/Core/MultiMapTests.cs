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
using System.Globalization;
using SteamEngine.Regions;

namespace SteamEngine.CompiledScripts {

	/// <summary>Inspects real plane-2 terrain and arranges travel for the owned relog subject.</summary>
	public static class MultiMapTests {
		/// <summary>Walks out of every plane 2 region's spawn point: on map0 most of them are open sea, and nobody can take a
		/// step. Reports the regions a walk of 30 steps can't start from.</summary>
		[SteamFunction]
		public static void TestMultiMapWalks(Character admin, ScriptArgs args) {
			var actor = Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			int checkedRegions = 0;
			string stuck = "";
			// Check routes using the ordinary subject's movement settings.
			foreach (StaticRegion region in StaticRegion.AllRegions) {
				if (region.Mapplane == 2) {
					checkedRegions++;
					Map map = Map.GetMap(2);
					Point4D p = region.P;
					List<int[]> ring = WorldSpots.WalkableRing(map, p, actor.MovementSettings, 30);
					if ((ring[0][0] == p.X) && (ring[0][1] == p.Y)) {
						stuck += " " + region.Defname;
					}
				}
			}
			Map plane2 = Map.GetMap(2);
			Console.WriteLine("MULTIMAP_WALKS: regions=" + checkedRegions + " sizeX=" + plane2.SizeX + " sizeY=" + plane2.SizeY + " plane0=" + Map.GetMap(0).SizeX + "," + Map.GetMap(0).SizeY +
				" land=" + plane2.GetTileZ(19, 1196) + " stuck=[" + stuck.Trim() + "]");
		}

		/// <summary>Reports the owned character's location and facing. With "uid x y z m", moves it there first.</summary>
		[SteamFunction]
		public static void TestMultiMapPosition(Character admin, ScriptArgs args) {
			string[] a = args.Args.Trim().Trim('"').Split(' ');
			var actor = Thing.UidGetCharacter(uint.Parse(a[0], CultureInfo.InvariantCulture));
			// Inspection on relog does not move the character.
			if (a.Length != 1) {
				actor.P(int.Parse(a[1], CultureInfo.InvariantCulture), int.Parse(a[2], CultureInfo.InvariantCulture),
					int.Parse(a[3], CultureInfo.InvariantCulture), byte.Parse(a[4], CultureInfo.InvariantCulture));
			}
			Console.WriteLine("MULTIMAP_AT: x=" + actor.X + " y=" + actor.Y + " z=" + actor.Z + " m=" + actor.M +
				" region=" + actor.Region.Name + " facing=" + (int) actor.Direction);
		}

		/// <summary>Reports a cardinal step from the actor's current position that only the plane-2 map permits.</summary>
		[SteamFunction]
		public static void TestMultiMapStep(Character admin, ScriptArgs args) {
			var actor = Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			Map plane2 = Map.GetMap(2), plane0 = Map.GetMap(0);
			var start = new Point3D(actor);
			// Inspect both terrains without moving the actor or bypassing the ordinary client's walk.
			for (var dir = Direction.North; dir <= Direction.West; dir += 2) {
				if (plane2.CheckMovement(start, actor.MovementSettings, dir, false, out int x, out int y, out int z) &&
					!plane0.CheckMovement(start, actor.MovementSettings, dir, false, out _, out _, out _)) {
					Console.WriteLine($"MULTIMAP_STEP: {(int) dir} {actor.Direction != dir} x={x} y={y} z={z} m=2");
					return;
				}
			}
			Console.WriteLine("MULTIMAP_STEP: no cardinal step permitted only on facet 2 from " + start);
		}
	}
}
