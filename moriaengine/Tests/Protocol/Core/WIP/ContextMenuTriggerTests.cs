using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Context-menu trigger ordering and cancellation through a server-side command.</summary>
	[Collection(ContextMenuTriggerCollection.Name)]
	public class ContextMenuTriggerTests : LivingWorldTestBase {
		public ContextMenuTriggerTests(GameServerPairFixture servers)
			: base(servers, "contextmenutrigger", "SHAPE") {
		}

		/// <summary>Checks that selection handlers run before the entry action and can cancel it.</summary>
		[Fact]
		public void SelectionPrecedesTheActionAndCanCancelIt() {
			using (TestGameClient game = this.Login("VyberMenu")) {
				this.Run(game, ".TestShapeContextMenu", "SHAPE_MENU_DONE");
				this.AssertChecks("menuSelectBeforeAction", "menuSelectCancelStopsAction");
			}
		}
	}

	[CollectionDefinition(Name)]
	public class ContextMenuTriggerCollection : ICollectionFixture<GameServerPairFixture> {
		public const string Name = "ContextMenuTrigger";
	}
}
