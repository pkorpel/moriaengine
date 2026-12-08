using System;
using Xunit;
using static SteamEngine.Tests.Fixtures.WorldPackets;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>World replication follows view boundaries, plane membership and visibility flags.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class WorldVisibilityTests : ProtocolTest {
		public WorldVisibilityTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Walking into, through, out of and back into view produces appearance, movement, speech and removal.</summary>
		[Fact]
		public void CrossingViewBoundariesSubscribesAndUnsubscribesTheObserver() {
			var (actor, scene) = MovementScene.Create(this.Scope);
			TestGameClient observer = this.Scope.Admin;
			this.Scope.Ask(observer, ".TestMovementOutside", "MOVEMENT_OUTSIDE: ready");
			observer.FenceWorldTraffic();

			// An outward turn/step and speech remain invisible; actor delivery fences processing before observer checks.
			byte sequence = 0;
			actor.MoveAndExpectAcknowledgement(2, false, sequence++);
			actor.MoveAndExpectAcknowledgement(2, false, sequence++);
			this.SpeakOutside(actor, observer, scene);
			actor.MoveAndExpectAcknowledgement(6, false, sequence++);
			int index = scene.Route.Length - 1;
			while (index > scene.Range) {
				actor.MoveAndExpectAcknowledgement(6, false, sequence++);
				index--;
			}
			scene.ExpectAppearance(observer, index, 6);

			// Normal speech has its own range, which may be shorter than the observer's view range.
			int speechIndex = Math.Min(scene.SpeechRange, scene.Range - 1);
			while (index > speechIndex) {
				actor.MoveAndExpectAcknowledgement(6, false, sequence++);
				scene.ExpectMove(observer, --index, 6);
			}
			string speech = "visible " + Guid.NewGuid().ToString("N");
			actor.SendSpeech(speech);
			observer.ExpectPackets((0xAE, "in-range player speech", p => Speech(p, speech, scene.Actor)));

			// Turn back and leave through real steps. The first out-of-view tile must remove the same actor.
			actor.MoveAndExpectAcknowledgement(2, false, sequence++);
			scene.ExpectMove(observer, index, 2);
			while (index < scene.Range) {
				actor.MoveAndExpectAcknowledgement(2, false, sequence++);
				scene.ExpectMove(observer, ++index, 2);
			}
			actor.MoveAndExpectAcknowledgement(2, false, sequence++);
			index++;
			observer.ExpectPackets((0x1D, "actor leaving view", p => Uid(p, 0) == scene.Actor));

			// Speech exclusion starts beyond both independent ranges, even when hearing extends past view.
			while (index <= scene.SpeechRange) {
				actor.MoveAndExpectAcknowledgement(2, false, sequence++);
				index++;
			}
			this.SpeakOutside(actor, observer, scene);

			// Re-entry is a full appearance, not an update to an entity the client has already removed.
			actor.MoveAndExpectAcknowledgement(6, false, sequence++);
			while (index > scene.Range) {
				actor.MoveAndExpectAcknowledgement(6, false, sequence++);
				index--;
			}
			scene.ExpectAppearance(observer, scene.Range, 6);
		}

		/// <summary>The same coordinates on another plane deliver neither mobile updates nor speech to the observer.</summary>
		[Fact]
		public void AnotherPlaneDoesNotPublishMovementOrSpeech() {
			var (actor, scene) = MovementScene.Create(this.Scope);
			TestGameClient observer = this.Scope.Admin;
			observer.FenceWorldTraffic();

			// Establish positive same-plane delivery before excluding the same actor on the other plane.
			actor.MoveAndExpectAcknowledgement(2, false, 0);
			scene.ExpectMove(observer, 2, 2);
			var point = scene.Route[2];
			string planes = this.Scope.Ask(observer, ".TestMovementOtherPlane", "MOVEMENT_PLANE: ");
			Assert.Contains("actor=" + (point.M == 0 ? 1 : 0) + " observer=" + point.M, planes);
			observer.ExpectPackets((0x1D, "actor leaving observer's plane", p => Uid(p, 0) == scene.Actor));
			observer.FenceWorldTraffic();

			// The actor still moves and hears its speech, but no matching packets may reach the other plane.
			actor.MoveAndExpectAcknowledgement(2, false, 1);
			this.SpeakOutside(actor, observer, scene);
		}

		/// <summary>Insubstantial characters appear faded only to higher-plevel staff, including while walking.</summary>
		[Theory]
		[InlineData(1, true)]
		[InlineData(4, false)]
		[InlineData(7, false)]
		public void InsubstantialCharactersAreVisibleOnlyToHigherPlevelStaff(int subjectPlevel, bool staffCanSee) {
			var (actor, scene) = MovementScene.Create(this.Scope);
			this.Scope.Ask(actor, ".TestMovementPlevel " + subjectPlevel, "MOVEMENT_PLEVEL: " + subjectPlevel);
			TestGameClient observer = this.CreateOrdinaryObserver();
			TestGameClient staff = this.CreateOrdinaryObserver();
			this.Scope.Ask(staff, ".TestMovementPlevel 4", "MOVEMENT_PLEVEL: 4");
			scene.ExpectAppearance(observer, 2, 6);
			scene.ExpectAppearance(staff, 2, 6);

			// An ordinary viewer loses the actor; staff sees it only when its plevel is strictly higher.
			this.Scope.Ask(this.Scope.Admin, ".TestMovementInsubst \"True\"", "MOVEMENT_INSUBST: True");
			var point = scene.Route[2];
			observer.ExpectPackets((0x1D, "actor removed from ordinary view", p => Uid(p, 0) == scene.Actor));
			if (staffCanSee) {
				staff.ExpectPackets((0x78, "faded actor appearance", p =>
					DrawMobileAt(p, scene.Actor, point.X, point.Y, point.Z, 6) && (p[16] & 0x80) != 0));
			} else {
				staff.ExpectPackets((0x1D, "equal-or-higher actor removed from staff view", p => Uid(p, 0) == scene.Actor));
			}

			// Turn and then walk through real requests; permitted updates retain the client's faded 0x80 flag.
			actor.MoveAndExpectAcknowledgement(2, false, 0);
			if (staffCanSee) {
				staff.ExpectPackets((0x77, "faded actor direction update", p =>
					MobileAt(p, scene.Actor, point.X, point.Y, point.Z, 2) && (p[14] & 0x80) != 0));
			}
			actor.MoveAndExpectAcknowledgement(2, false, 1);
			point = scene.Route[3];
			if (staffCanSee) {
				staff.ExpectPackets((0x77, "faded actor walking update", p =>
					MobileAt(p, scene.Actor, point.X, point.Y, point.Z, 2) && (p[14] & 0x80) != 0));
			}
			observer.FenceWorldTraffic(forbiddenCharacterUid: scene.Actor);
			staff.FenceWorldTraffic(forbiddenCharacterUid: staffCanSee ? null : scene.Actor);

			// Clearing the flag republishes the actor normally at its walked-to coordinates for both viewers.
			this.Scope.Ask(this.Scope.Admin, ".TestMovementInsubst \"False\"", "MOVEMENT_INSUBST: False");
			observer.ExpectPackets((0x78, "actor visible again to ordinary observer", p =>
				DrawMobileAt(p, scene.Actor, point.X, point.Y, point.Z, 2) && (p[16] & 0x80) == 0));
			staff.ExpectPackets((0x78, "actor visible again to staff observer", p =>
				DrawMobileAt(p, scene.Actor, point.X, point.Y, point.Z, 2) && (p[16] & 0x80) == 0));
		}

		/// <summary>Creates an owned ordinary observer in the current scene without granting staff visibility.</summary>
		private TestGameClient CreateOrdinaryObserver() {
			TestGameClient observer = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Visibility Observer");
			this.Scope.Ask(this.Scope.Admin, ".TestMovementViewer " + this.Scope.Uid(observer),
				"MOVEMENT_VIEWER: ordinary=True");
			return observer;
		}

		/// <summary>Confirms speech ran on the actor before rejecting actor traffic through the observer's private fence.</summary>
		private void SpeakOutside(TestGameClient actor, TestGameClient observer, MovementScene scene) {
			string speech = "excluded " + Guid.NewGuid().ToString("N");
			actor.SendSpeech(speech);
			actor.ExpectPackets((0xAE, "speaker's own speech", p => Speech(p, speech, scene.Actor)));
			observer.FenceWorldTraffic(forbiddenCharacterUid: scene.Actor);
		}
	}
}
