using System;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Scripting {
	[Collection(EngineCollection.Name)]
	public sealed class TriggerGroupCatalogTests : IDisposable {
		private readonly ScriptCatalog scripts = new();
		private readonly TriggerGroupCatalog catalog;

		public TriggerGroupCatalogTests() {
			this.catalog = new TriggerGroupCatalog(this.scripts);
		}

		public void Dispose() {
			this.catalog.Dispose();
			this.scripts.Dispose();
		}

		/// <summary>
		/// Each <c>*_all&lt;class&gt;s</c> name subscribes its group to that scope only, and removing the group withdraws
		/// it; a name like <c>t_allpotions</c> subscribes to nothing.
		/// </summary>
		[Fact]
		public void AllNamesSubscribeTheirScopeUntilRemoved() {
			var things = this.Add("e_tgc_test_allthings");
			var items = this.Add("e_tgc_test_allitems");
			var accounts = this.Add("e_tgc_test_allaccounts");
			var players = this.Add("e_tgc_test_allplayers");
			var npcs = this.Add("e_tgc_test_allnpcs");
			var potions = this.Add("t_tgc_allpotions");

			Assert.Equal([things], this.catalog.ForAll(TriggerGroupScope.Things).ToArray());
			Assert.Equal([items], this.catalog.ForAll(TriggerGroupScope.Items).ToArray());
			Assert.Equal([accounts], this.catalog.ForAll(TriggerGroupScope.Accounts).ToArray());
			Assert.Equal([players], this.catalog.ForAll(TriggerGroupScope.Players).ToArray());
			Assert.Equal([npcs], this.catalog.ForAll(TriggerGroupScope.Npcs).ToArray());
			Assert.Same(potions, this.scripts.Find("t_tgc_allpotions"));

			this.catalog.Remove(items);
			Assert.Empty(this.catalog.ForAll(TriggerGroupScope.Items).ToArray());
			Assert.Null(this.scripts.Find("e_tgc_test_allitems"));
		}

		/// <summary>A <c>*_global</c> group is on <see cref="Globals"/> while registered, is put back by ReAddGlobals, and leaves on removal.</summary>
		[Fact]
		public void GlobalGroupIsOnGlobalsWhileRegistered() {
			var global = this.Add("e_tgc_test_global");
			Assert.True(Globals.Instance.HasTriggerGroup(global));

			Globals.Instance.RemoveTriggerGroup(global);
			this.catalog.ReAddGlobals();
			Assert.True(Globals.Instance.HasTriggerGroup(global));

			this.catalog.Remove(global);
			Assert.False(Globals.Instance.HasTriggerGroup(global));
		}

		/// <summary>A name any script already holds is refused, and the group gets no subscription.</summary>
		[Fact]
		public void TakenNameIsRefused() {
			var first = this.Add("e_tgc_taken_allthings");
			var second = new ScriptedTriggerGroup("e_tgc_taken_allthings");

			Assert.False(this.catalog.TryAdd(second));
			Assert.Same(first, this.scripts.Find("e_tgc_taken_allthings"));
			Assert.Equal([first], this.catalog.ForAll(TriggerGroupScope.Things).ToArray());
		}

		private ScriptedTriggerGroup Add(string name) {
			var group = new ScriptedTriggerGroup(name);
			Assert.True(this.catalog.TryAdd(group));
			return group;
		}
	}
}
