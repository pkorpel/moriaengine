using System;
using System.Globalization;
using System.Text.Json;
using SteamEngine.Common;

namespace SteamEngine.CompiledScripts {
	/// <summary>Arranges and inspects owned item scenes without performing the client's transfers.</summary>
	public static class CoreItemTests {
		private static Character actor;
		private static Point4D observerOrigin;
		private static Item torch, bag, nonWearable, distant;

		/// <summary>Places an ordinary actor, an observing administrator and uniquely owned items.</summary>
		[SteamFunction]
		public static void TestItemScene(Character self, ScriptArgs args) {
			if (actor != null) {
				throw new InvalidOperationException("The preceding item scene has not been cleaned.");
			}
			actor = (Character) Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			observerOrigin = new Point4D(self);
			if (actor.Account.MaxPLevel != 1 || actor.IsGM) {
				throw new InvalidOperationException("The item actor must be an ordinary player.");
			}

			// Keep the administrator nearby and leave the actor's hands available for the test torch.
			MovementSpeedTests.TestTeleportToOpenGround(actor);
			self.Go(actor.X + 2, actor.Y + 2, actor.Z, actor.M);
			actor.FindLayer(LayerNames.Hand1)?.Delete();
			actor.FindLayer(LayerNames.Hand2)?.Delete();
			torch = (Item) ThingDef.GetByDefname("i_torch").Create(new Point4D(actor));
			bag = (Item) ThingDef.GetByDefname("i_bag").Create((Container) actor.Backpack);
			nonWearable = (Item) ThingDef.GetByDefname("i_bag").Create(new Point4D(actor));
			distant = (Item) ThingDef.GetByDefname("i_dagger").Create(actor.X + 6, actor.Y, actor.Z, actor.M);
			Console.WriteLine("ITEM_SCENE: " + JsonSerializer.Serialize(new {
				Actor = actor.Uid, Pack = actor.Backpack.Uid, Torch = torch.Uid, Bag = bag.Uid,
				NonWearable = nonWearable.Uid, Distant = distant.Uid, Model = torch.Model, Color = torch.Color,
				Layer = ((Equippable) torch).TypeDef.Layer, actor.X, actor.Y, actor.Z
			}));
		}

		/// <summary>Reports the actual location and deletion state of the scene's items.</summary>
		[SteamFunction]
		public static void TestItemState(Character self) {
			Console.WriteLine("ITEM_STATE: " + JsonSerializer.Serialize(new {
				TorchContainer = torch.Cont?.Uid ?? 0, TorchGround = torch.IsOnGround,
				TorchLayer = torch.IsEquipped ? (int) torch.Layer : 0,
				NonWearableContainer = nonWearable.Cont?.Uid ?? 0, NonWearableGround = nonWearable.IsOnGround,
				DistantGround = distant.IsOnGround, DistantDeleted = distant.IsDeleted
			}));
		}

		/// <summary>Deletes owned objects wherever they ended up and restores the administrator's position.</summary>
		[SteamFunction]
		public static void TestItemCleanup(Character self) {
			// Delete moved objects before their container and tolerate partially completed setup.
			foreach (Item item in new[] { torch, nonWearable, distant, bag }) {
				if (item != null && !item.IsDeleted) {
					item.Delete();
				}
			}
			if (observerOrigin != null) {
				self.Go(observerOrigin);
			}
			actor = null;
			observerOrigin = null;
			torch = bag = nonWearable = distant = null;
			Console.WriteLine("ITEM_CLEANED: True");
		}
	}
}
