using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using SteamEngine.Common;
using SteamEngine.Orchestration;
using SteamEngine.Regions;

namespace SteamEngine.CompiledScripts {
	/// <summary>Arranges and releases one owned movement scene; player actions come from real client packets.</summary>
	public static class CoreMovementTests {
		// Shared tests do not reload scripts. Cleanup releases these references before another scene can start.
		private static Character actor, observer, horse;
		private static Point4D observerOrigin;
		private static Point4D[] route;
		private static Item wall;

		/// <summary>Places an ordinary actor and its observer on an empty, bidirectionally traversable east-west route.</summary>
		[SteamFunction]
		public static void TestMovementScene(Character self, ScriptArgs args) {
			if (observer != null) {
				throw new InvalidOperationException("The preceding movement scene has not been cleaned.");
			}
			observer = self;
			observerOrigin = new Point4D(self);
			actor = (Character) Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			if (actor.Account.MaxPLevel != 1 || actor.IsGM) {
				throw new InvalidOperationException("The movement actor must be an ordinary player.");
			}

			// Probe hypothetical coordinates, not real steps, so setup cannot satisfy movement assertions.
			MovementSpeedTests.TestTeleportToOpenGround(actor);
			int length = Math.Max(self.GameState.UpdateRange, Conf<SpeechRangeConfiguration>.I.speechDistance) + 3;
			route = FindRoute(actor, length);
			actor.Go(route[2]);
			actor.Direction = Direction.West;
			actor.Stam = actor.MaxStam;
			self.Go(route[0]);
			Console.WriteLine("MOVEMENT_SCENE: " + JsonSerializer.Serialize(new {
				Actor = actor.Uid, Range = self.GameState.UpdateRange,
				SpeechRange = Conf<SpeechRangeConfiguration>.I.speechDistance,
				Route = route.Select(p => new { p.X, p.Y, p.Z, p.M })
			}));
		}

		/// <summary>Finds clear terrain near the actor without moving it through any candidate route.</summary>
		private static Point4D[] FindRoute(Character mover, int length) {
			Map map = mover.GetMap();
			// Expand around the arranged area, rejecting occupied neighborhoods without deleting world content.
			for (int radius = 0; radius <= 200; radius++) {
				for (int dy = -radius; dy <= radius; dy++) {
					for (int dx = -radius; dx <= radius; dx++) {
						if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) {
							continue;
						}
						int x = mover.X + dx;
						int y = mover.Y + dy;
						if (!map.IsValidPos(x, y) || !map.IsValidPos(x + length, y) ||
								map.GetCharsInRange(x + length / 2, y, length).Any(c => c != actor && c != observer)) {
							continue;
						}

						// Every forward step must also be traversable in reverse at the same height.
						var candidate = new Point4D[length];
						candidate[0] = new Point4D(x, y, map.GetTileZ(x, y), mover.M);
						int index = 1;
						for (; index < length; index++) {
							Point4D previous = candidate[index - 1];
							if (!map.CheckMovement(previous, mover.MovementSettings, Direction.East, false, out int nx, out int ny, out int nz)) {
								break;
							}
							var next = new Point4D(nx, ny, nz, mover.M);
							if (!map.CheckMovement(next, mover.MovementSettings, Direction.West, false, out int bx, out int by, out int bz) ||
									bx != previous.X || by != previous.Y || bz != previous.Z) {
								break;
							}
							candidate[index] = next;
						}
						if (index == length) {
							return candidate;
						}
					}
				}
			}
			throw new InvalidOperationException("No clear movement-test corridor was found.");
		}

		/// <summary>Places the actor outside both the observer's view and ordinary speech range.</summary>
		[SteamFunction]
		public static void TestMovementOutside(Character self) {
			actor.Go(route[route.Length - 2]);
			actor.Direction = Direction.West;
			Console.WriteLine("MOVEMENT_OUTSIDE: ready");
		}

		/// <summary>Places the actor at identical coordinates on the other map0 plane and reports the actual plane pair.</summary>
		[SteamFunction]
		public static void TestMovementOtherPlane(Character self) {
			// Planes 0 and 1 use identical map0 terrain but distinct world/visibility lists.
			byte other = observer.M == 0 ? (byte) 1 : (byte) 0;
			actor.Go(actor.X, actor.Y, actor.Z, other);
			Console.WriteLine("MOVEMENT_PLANE: actor=" + actor.M + " observer=" + observer.M);
		}

		/// <summary>Places an owned ordinary observer beside the staff observer without changing its authority.</summary>
		[SteamFunction]
		public static void TestMovementViewer(Character self, ScriptArgs args) {
			Character viewer = (Character) Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			if (viewer.Account.MaxPLevel != 1 || viewer.IsGM) {
				throw new InvalidOperationException("The visibility observer must be an ordinary player.");
			}
			viewer.Go(route[0]);
			Console.WriteLine("MOVEMENT_VIEWER: ordinary=True");
		}

		/// <summary>Sets a test character's effective plevel, raising its account authority when needed.</summary>
		[SteamFunction]
		public static void TestMovementPlevel(Character self, ScriptArgs args) {
			byte plevel = byte.Parse(args.Args.Trim(), CultureInfo.InvariantCulture);
			// Only disposable characters need elevated authority; the fixture administrator remains unchanged.
			if (plevel > self.Account.MaxPLevel) {
				SocialTests.TestPromoteToGM(self);
			}
			self.Account.PLevel = plevel;
			Console.WriteLine("MOVEMENT_PLEVEL: " + self.Plevel);
		}

		/// <summary>Sets the scene actor's insubstantial flag directly without skills, spells or commands.</summary>
		[SteamFunction]
		public static void TestMovementInsubst(Character self, ScriptArgs args) {
			actor.Flag_Insubst = bool.Parse(args.Args.Trim().Trim('"'));
			Console.WriteLine("MOVEMENT_INSUBST: " + actor.Flag_Insubst);
		}

		/// <summary>Creates an owned, staying horse within the actor's reach and reports its mounted appearance.</summary>
		[SteamFunction]
		public static void TestMovementHorse(Character self) {
			horse = (Character) ThingDef.GetByDefname("c_horse_tan").Create(new Point4D(actor));
			horse.ControlMaster = actor;
			horse.ShouldFollowOwner = false;
			Console.WriteLine("MOVEMENT_HORSE: " + JsonSerializer.Serialize(new {
				Uid = horse.Uid, Model = horse.MountItem, Layer = (int) LayerNames.Mount
			}));
		}

		/// <summary>Places an owned impassable wall on the next eastward tile and verifies the terrain check refuses it.</summary>
		[SteamFunction]
		public static void TestMovementWall(Character self) {
			wall = (Item) ThingDef.GetByDefname("i_wall_stone").Create(route[3]);
			bool blocked = !actor.GetMap().CheckMovement(actor, actor.MovementSettings, Direction.East, false, out _, out _, out _);
			Console.WriteLine("MOVEMENT_WALL: blocked=" + blocked);
		}

		/// <summary>Deletes only the scene's wall so the same real move request can succeed.</summary>
		[SteamFunction]
		public static void TestMovementRemoveWall(Character self) {
			wall.Delete();
			wall = null;
			Console.WriteLine("MOVEMENT_WALL: removed");
		}

		/// <summary>Deletes owned scene objects, restores the observer and clears all retained references.</summary>
		[SteamFunction]
		public static void TestMovementCleanup(Character self) {
			// Dismount before deleting a horse that might still be held outside the world's spatial lists.
			if (actor != null && !actor.IsDeleted && actor.Mount == horse && horse != null) {
				actor.Dismount();
			}
			horse?.Delete();
			wall?.Delete();
			if (observerOrigin != null) {
				self.Go(observerOrigin);
			}
			actor = observer = horse = null;
			wall = null;
			route = null;
			observerOrigin = null;
			Console.WriteLine("MOVEMENT_CLEANED: True");
		}
	}
}
