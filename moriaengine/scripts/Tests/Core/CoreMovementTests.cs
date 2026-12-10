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
		// Holds this coordinator's cross-command scene; cleanup removes the tag before fixture reuse.
		private static readonly TagKey sceneTK = TagKey.Acquire("_coreMovementScene_");

		/// <summary>One movement scene's participants, route, observer backup and owned probes.</summary>
		private sealed class Scene {
			internal Character Actor, Horse;
			internal Point4D ObserverOrigin;
			internal Point4D[] Route;
			internal Item Wall;
			internal readonly ThingProbeScope Probes = new();
		}

		/// <summary>Places an ordinary actor and its observer on an empty, bidirectionally traversable east-west route.</summary>
		[SteamFunction]
		public static void TestMovementScene(Character self, ScriptArgs args) {
			var scene = new Scene { ObserverOrigin = new Point4D(self) };
			self.SetTag(sceneTK, scene);
			Character actor = (Character) Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			scene.Actor = actor;

			// Probe hypothetical coordinates, not real steps, so setup cannot satisfy movement assertions.
			MovementSpeedTests.TestTeleportToOpenGround(actor);
			int length = Math.Max(self.GameState.UpdateRange, Conf<SpeechRangeConfiguration>.I.speechDistance) + 3;
			Point4D[] route = FindRoute(actor, self, length);
			scene.Route = route;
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
		private static Point4D[] FindRoute(Character mover, Character observer, int length) {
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
								map.GetCharsInRange(x + length / 2, y, length).Any(c => c != mover && c != observer)) {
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
			var scene = (Scene) self.GetTag(sceneTK);
			Character actor = scene.Actor;
			Point4D[] route = scene.Route;
			actor.Go(route[route.Length - 2]);
			actor.Direction = Direction.West;
			Console.WriteLine("MOVEMENT_OUTSIDE: ready");
		}

		/// <summary>Places the actor at identical coordinates on the other map0 plane and reports the actual plane pair.</summary>
		[SteamFunction]
		public static void TestMovementOtherPlane(Character self) {
			Character actor = ((Scene) self.GetTag(sceneTK)).Actor;
			// Planes 0 and 1 use identical map0 terrain but distinct world/visibility lists.
			byte other = self.M == 0 ? (byte) 1 : (byte) 0;
			actor.Go(actor.X, actor.Y, actor.Z, other);
			Console.WriteLine("MOVEMENT_PLANE: actor=" + actor.M + " observer=" + self.M);
		}

		/// <summary>Places an owned ordinary observer beside the staff observer without changing its authority.</summary>
		[SteamFunction]
		public static void TestMovementViewer(Character self, ScriptArgs args) {
			Character viewer = (Character) Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			viewer.Go(((Scene) self.GetTag(sceneTK)).Route[0]);
			Console.WriteLine("MOVEMENT_VIEWER: ready");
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
			Character actor = ((Scene) self.GetTag(sceneTK)).Actor;
			actor.Flag_Insubst = bool.Parse(args.Args.Trim().Trim('"'));
			Console.WriteLine("MOVEMENT_INSUBST: " + actor.Flag_Insubst);
		}

		/// <summary>Creates an owned, staying horse within the actor's reach and reports its mounted appearance.</summary>
		[SteamFunction]
		public static void TestMovementHorse(Character self) {
			var scene = (Scene) self.GetTag(sceneTK);
			Character actor = scene.Actor;
			Character horse = scene.Probes.Create<Character>(ThingDef.GetByDefname("c_horse_tan"), new Point4D(actor));
			scene.Horse = horse;
			horse.ControlMaster = actor;
			horse.ShouldFollowOwner = false;
			Console.WriteLine("MOVEMENT_HORSE: " + JsonSerializer.Serialize(new {
				Uid = horse.Uid, Model = horse.MountItem, Layer = (int) LayerNames.Mount
			}));
		}

		/// <summary>Places an owned impassable wall on the next eastward tile and verifies the terrain check refuses it.</summary>
		[SteamFunction]
		public static void TestMovementWall(Character self) {
			var scene = (Scene) self.GetTag(sceneTK);
			Character actor = scene.Actor;
			scene.Wall = scene.Probes.Create<Item>(ThingDef.GetByDefname("i_wall_stone"), scene.Route[3]);
			bool blocked = !actor.GetMap().CheckMovement(actor, actor.MovementSettings, Direction.East, false, out _, out _, out _);
			Console.WriteLine("MOVEMENT_WALL: blocked=" + blocked);
		}

		/// <summary>Deletes only the scene's wall so the same real move request can succeed.</summary>
		[SteamFunction]
		public static void TestMovementRemoveWall(Character self) {
			var scene = (Scene) self.GetTag(sceneTK);
			scene.Wall.Delete();
			scene.Wall = null;
			Console.WriteLine("MOVEMENT_WALL: removed");
		}

		/// <summary>Deletes owned scene objects, restores the observer and clears all retained references.</summary>
		[SteamFunction]
		public static void TestMovementCleanup(Character self) {
			var scene = (Scene) self.GetTag(sceneTK);
			// Cleanup is registered before setup, which might not have installed a scene.
			if (scene == null) {
				Console.WriteLine("MOVEMENT_CLEANED: True");
				return;
			}
			bool dismounted = false;
			try {
				// Dismount before deleting a horse held outside the world's spatial lists.
				if (scene.Actor != null && !scene.Actor.IsDeleted && scene.Actor.Mount == scene.Horse && scene.Horse != null) {
					scene.Actor.Dismount();
				}
				dismounted = true;
			} finally {
				try {
					// Delete and restore independently even if dismounting or one deletion fails.
					scene.Probes.Finish("MOVEMENT_CLEANED",
						() => dismounted && Point4D.Equals(scene.ObserverOrigin, self),
						() => self.Go(scene.ObserverOrigin));
				} finally {
					self.RemoveTag(sceneTK);
				}
			}
		}
	}
}
