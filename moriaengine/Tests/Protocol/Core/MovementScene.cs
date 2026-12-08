using System.Text.Json;
using Xunit;
using static SteamEngine.Tests.Fixtures.WorldPackets;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Scene arrangement, geometry and route-based assertions for movement and visibility tests.</summary>
	internal sealed record MovementScene(int Actor, int Range, int SpeechRange, MovementScene.Point[] Route) {
		internal sealed record Point(int X, int Y, int Z, int M);

		/// <summary>Creates an ordinary character and registers scene restoration before server-side arrangement begins.</summary>
		internal static (TestGameClient Client, MovementScene Scene) Create(GameTestScope scope) {
			TestGameClient actor = scope.CreateCharacter(scope.NewAccount(), "Movement Actor");
			scope.RegisterCleanup(() => Assert.Contains("True",
				scope.Ask(scope.Admin, ".TestMovementCleanup", "MOVEMENT_CLEANED: ")));
			string line = scope.Ask(scope.Admin, ".TestMovementScene " + scope.Uid(actor), "MOVEMENT_SCENE: ");
			var scene = JsonSerializer.Deserialize<MovementScene>(line.Substring("MOVEMENT_SCENE: ".Length));
			return (actor, scene);
		}

		/// <summary>Requires the observer's public update at the selected route point, facing and speed.</summary>
		internal void ExpectMove(TestGameClient observer, int index, int direction, bool running = false) {
			Point point = this.Route[index];
			observer.ExpectPackets((0x77, "actor movement at route " + index,
				p => MobileAt(p, this.Actor, point.X, point.Y, point.Z, direction, running)));
		}

		/// <summary>Requires the actor's full appearance at the selected route point and facing.</summary>
		internal void ExpectAppearance(TestGameClient observer, int index, int direction) {
			Point point = this.Route[index];
			observer.ExpectPackets((0x78, "actor entering view at route " + index,
				p => DrawMobileAt(p, this.Actor, point.X, point.Y, point.Z, direction)));
		}
	}
}
