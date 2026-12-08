using System.Text.Json;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Owned item scene identities and state inspection for Core protocol tests.</summary>
	internal sealed record ItemTransferScene(int Actor, int Pack, int Torch, int Bag, int NonWearable, int Distant,
		int Model, int Color, int Layer, int X, int Y, int Z) {
		internal sealed record State(int TorchContainer, bool TorchGround,
			int NonWearableContainer, bool NonWearableGround, bool DistantGround, bool DistantDeleted);

		/// <summary>Creates an ordinary actor and registers cleanup before arranging owned items.</summary>
		internal static (TestGameClient Client, ItemTransferScene Scene) Create(GameTestScope scope) {
			TestGameClient actor = scope.CreateCharacter(scope.NewAccount(), "Item Actor");
			scope.RegisterCleanup(() =>
				Assert.Contains("True", scope.Ask(scope.Admin, ".TestItemCleanup", "ITEM_CLEANED: ")));
			string line = scope.Ask(scope.Admin, ".TestItemScene " + scope.Uid(actor), "ITEM_SCENE: ");
			return (actor, JsonSerializer.Deserialize<ItemTransferScene>(line.Substring("ITEM_SCENE: ".Length)));
		}

		/// <summary>Reads actual item containment after a client-side action has completed.</summary>
		internal static State ReadState(GameTestScope scope) {
			string line = scope.Ask(scope.Admin, ".TestItemState", "ITEM_STATE: ");
			return JsonSerializer.Deserialize<State>(line.Substring("ITEM_STATE: ".Length));
		}
	}
}
