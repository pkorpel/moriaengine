using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Trigger dispatch through real things and accounts: their scope groups, scripted groups and def chain.</summary>
	/// <remarks>Holder-level dispatch is covered by the fast Scripting.PluginHolderDispatchTests. These cases boot a server
	/// only because the fast tier cannot easily create things yet; once it can, they should move there.</remarks>
	[Collection(GameServerPairCollection.Name)]
	public class TriggerDispatchTests : ProtocolTest {
		public TriggerDispatchTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>A scripted trigger group changes an item and NPC's cancellable results from Continue to Cancel.</summary>
		[Fact]
		public void AScriptedGroupCancelsAnItemOrNpcTrigger() {
			var actor = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Cancellable Triggers");
			uint uid = this.Scope.Uid(actor);
			this.Scope.RegisterCleanup(() =>
				Assert.Contains("CANCELLABLE_CLEANED: True",
					this.Scope.Ask(this.Scope.Admin, ".TestCancellableTriggerCleanup " + uid, "CANCELLABLE_CLEANED:")));

			Assert.Equal("CANCELLABLE_TRIGGER: dagger=Continue/Cancel,Continue/Cancel rabbit=Continue/Cancel,Continue/Cancel",
				this.Scope.Ask(actor, ".TestCancellableTrigger", "CANCELLABLE_TRIGGER:"));
		}

		/// <summary>Item and account handlers run in all four variants; only the Try variants swallow their exception.</summary>
		[Fact]
		public void OnlyTryDispatchSwallowsHandlerExceptions() {
			var actor = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Throwing Triggers");

			Assert.Equal("CANCELLABLE_THROW: item=True,True,False,False calls=4 account=True,True,False,False calls=4",
				this.Scope.Ask(actor, ".TestThrowingTrigger", "CANCELLABLE_THROW:"));
		}
	}
}
