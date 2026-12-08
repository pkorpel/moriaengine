using System.Text.Json;
using Xunit;
using static SteamEngine.Tests.Fixtures.WorldPackets;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Ordinary-player movement, mount replication and blocked-step recovery.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class CharacterMovementTests : ProtocolTest {
		public CharacterMovementTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Real turn/walk/run and horse double-clicks update both the rider and a separate observer.</summary>
		[Fact]
		public void AnObserverSeesTurningWalkingRunningMountingAndDismounting() {
			var (actor, scene) = MovementScene.Create(this.Scope);
			TestGameClient observer = this.Scope.Admin;
			observer.FenceWorldTraffic();

			// A turn changes facing, not position. Walking and running then advance along the validated corridor.
			actor.MoveAndExpectAcknowledgement(2, false, 0);
			scene.ExpectMove(observer, 2, 2);
			actor.MoveAndExpectAcknowledgement(2, false, 1);
			scene.ExpectMove(observer, 3, 2);
			actor.MoveAndExpectAcknowledgement(2, true, 2);
			scene.ExpectMove(observer, 4, 2, running: true);

			// The horse is an owned, staying pet; mounting itself must come from the ordinary client's double-click.
			string line = this.Scope.Ask(observer, ".TestMovementHorse", "MOVEMENT_HORSE: ");
			var horse = JsonSerializer.Deserialize<Horse>(line.Substring("MOVEMENT_HORSE: ".Length));
			var point = scene.Route[4];
			observer.ExpectPackets((0x78, "owned horse on ground",
				p => Uid(p, 2) == horse.Uid && U16(p, 8) == point.X && U16(p, 10) == point.Y && (sbyte) p[12] == point.Z));
			actor.SendDoubleClick((uint) horse.Uid);
			observer.ExpectPackets(
				(0x1D, "ground horse removed", p => Serial(p, 0) == (uint) horse.Uid),
				(0x2E, "rider's mounted appearance", p => Serial(p, 0) == ((uint) horse.Uid | 0x40000000) &&
					U16(p, 4) == horse.Model && p[7] == horse.Layer && Uid(p, 8) == scene.Actor));

			// Move while mounted; dismount must put that same horse at the rider's new location.
			actor.MoveAndExpectAcknowledgement(2, false, 3);
			scene.ExpectMove(observer, 5, 2);
			actor.SendDoubleClick((uint) scene.Actor);
			point = scene.Route[5];
			observer.ExpectPackets(
				(0x1D, "equipped mount removed", p => Serial(p, 0) == ((uint) horse.Uid | 0x40000000)),
				(0x78, "same horse returned under rider",
					p => DrawMobileAt(p, horse.Uid, point.X, point.Y, point.Z, 2)));
		}

		/// <summary>A controlled wall rejects a real step at the original position; removing it permits the same route.</summary>
		[Fact]
		public void ABlockedStepIsRejectedAndTheNextValidStepWorks() {
			var (actor, scene) = MovementScene.Create(this.Scope);
			TestGameClient observer = this.Scope.Admin;
			observer.FenceWorldTraffic();
			actor.MoveAndExpectAcknowledgement(2, false, 0);
			scene.ExpectMove(observer, 2, 2);
			Assert.Contains("blocked=True", this.Scope.Ask(observer, ".TestMovementWall", "MOVEMENT_WALL: "));

			// The rejection echoes the request sequence and the unchanged server position/facing.
			actor.SendMoveRequest(2, false, 1);
			var point = scene.Route[2];
			actor.ExpectPackets((0x21, "blocked step rejected at origin", p => p[0] == 1 &&
				U16(p, 1) == point.X && U16(p, 3) == point.Y && p[5] == 2 && (sbyte) p[6] == point.Z));
			observer.FenceWorldTraffic(forbiddenCharacterUid: scene.Actor);

			// A positive follow-up prevents a refusal caused by an unusable scene or broken session from passing.
			this.Scope.Ask(observer, ".TestMovementRemoveWall", "MOVEMENT_WALL: removed");
			actor.MoveAndExpectAcknowledgement(2, false, 2);
			scene.ExpectMove(observer, 3, 2);
		}

		private sealed record Horse(int Uid, int Model, int Layer);
	}
}
