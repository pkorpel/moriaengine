using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using SteamEngine.Common;

namespace SteamEngine.CompiledScripts {
	/// <summary>Arranges and inspects item transfers and container deletion without performing the client's actions.</summary>
	public static class ItemTransferTests {
		private static Character actor;
		private static Point4D observerOrigin;
		private static Item torch, bag, nonWearable, distant;
		private static ThingProbeScope ownedThings = new();
		private static Character containerViewer;
		private static readonly TagKey ViewChestTK = TagKey.Acquire("_itemTransfer_chest_");

		/// <summary>Creates and registers an owned chest beside the specified character.</summary>
		private static Item Chest(Character self, int dy = 1) {
			ThingDef def = ThingDef.GetByDefname("i_chest_wooden_brass");
			return ownedThings.Create<Item>(def, self.X + 1, self.Y + dy, self.Z, self.M);
		}

		/// <summary>Places an ordinary actor, an observing administrator and uniquely owned items.</summary>
		[SteamFunction]
		public static void TestItemScene(Character self, ScriptArgs args) {
			actor = (Character) Thing.UidGetCharacter(uint.Parse(args.Args.Trim(), CultureInfo.InvariantCulture));
			observerOrigin = new Point4D(self);

			// Keep the administrator nearby and leave the actor's hands available for the test torch.
			MovementSpeedTests.TestTeleportToOpenGround(actor);
			self.Go(actor.X + 2, actor.Y + 2, actor.Z, actor.M);
			actor.FindLayer(LayerNames.Hand1)?.Delete();
			actor.FindLayer(LayerNames.Hand2)?.Delete();
			torch = ownedThings.Create<Item>(ThingDef.GetByDefname("i_torch"), new Point4D(actor));
			bag = ownedThings.Create<Item>(ThingDef.GetByDefname("i_bag"), (Container) actor.Backpack);
			nonWearable = ownedThings.Create<Item>(ThingDef.GetByDefname("i_bag"), new Point4D(actor));
			distant = ownedThings.Create<Item>(ThingDef.GetByDefname("i_dagger"), actor.X + 6, actor.Y, actor.Z, actor.M);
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
				NonWearableContainer = nonWearable.Cont?.Uid ?? 0, NonWearableGround = nonWearable.IsOnGround,
				DistantGround = distant.IsOnGround, DistantDeleted = distant.IsDeleted
			}));
		}

		/// <summary>Creates a chest of owned daggers beside the viewer for a container-open packet check.</summary>
		[SteamFunction]
		public static void TestItemContainerViewSetup(Character self) {
			ItemDef dagger = (ItemDef) ThingDef.GetByDefname("i_dagger");
			containerViewer = self;
			Item chest = Chest(self, 0);
			var uids = new List<int>();
			for (int i = 0; i < 50; i++) {
				uids.Add(ownedThings.Create<Item>(dagger, (Container) chest).Uid);
			}
			self.SetTag(ViewChestTK, chest);
			Console.WriteLine("ITEM_CONTAINER_VIEW: chest=" + chest.Uid + " daggers=" + string.Join(",", uids) + " end");
		}

		/// <summary>Deletes one child of the open test chest while leaving its parent and siblings intact.</summary>
		[SteamFunction]
		public static void TestItemContainerViewDeleteOne(Character self) {
			Item chest = (Item) self.GetTag(ViewChestTK);
			Item one = null;
			foreach (Item it in (Container) chest) {
				one = it;
				break;
			}
			int uid = one.Uid;
			one.Delete();
			Console.WriteLine("ITEM_CONTAINER_VIEWONE: dagger=" + uid + " gone=" + one.IsDeleted + " end");
		}

		/// <summary>Deletes the test chest after its viewer has opened it and reports the observed open state.</summary>
		[SteamFunction]
		public static void TestItemContainerViewDelete(Character self) {
			Item chest = (Item) self.GetTag(ViewChestTK);
			bool open = OpenedContainers.HasContainerOpen(self, chest).Allow;
			chest.Delete();
			Console.WriteLine("ITEM_CONTAINER_VIEWDELETED: wasOpen=" + open + " gone=" + chest.IsDeleted + " end");
		}

		/// <summary>Deletes owned item scenes and chests and restores the administrator's original position.</summary>
		[SteamFunction]
		public static void TestItemCleanup(Character self) {
			ThingProbeScope scene = ownedThings;
			Character viewer = containerViewer;
			Point4D origin = observerOrigin;
			try {
				// Deleting every tracked item also covers contained bags and the open chest's children.
				scene.Finish("ITEM_CLEANED", () => (viewer == null || viewer.GetTag(ViewChestTK) == null) &&
					(origin == null || Point4D.Equals(origin, self)),
					() => {
						if (viewer != null && !viewer.IsDeleted) {
							viewer.RemoveTag(ViewChestTK);
						}
					},
					() => {
						if (origin != null) {
							self.Go(origin);
						}
					});
			} finally {
				// Clear references even if deletion or restoration reports a failure.
				ownedThings = new ThingProbeScope();
				containerViewer = null;
				actor = null;
				observerOrigin = null;
				torch = bag = nonWearable = distant = null;
			}
		}
	}
}
