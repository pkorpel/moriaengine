using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;
using static SteamEngine.Tests.Fixtures.WorldPackets;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Ordinary-client item transfer, equipment and packet-handler recovery.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class ItemTransferTests : ProtocolTest {
		public ItemTransferTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>The same item travels from ground through an opened pack and nested bag back to the ground.</summary>
		[Fact]
		public void AnItemMovesThroughOpenContainersAndBackToTheGround() {
			var (actor, scene) = ItemTransferScene.Create(this.Scope);
			TestGameClient observer = this.Scope.Admin;
			observer.FenceWorldTraffic();
			Open(actor, scene.Pack);

			// Ground pickup is public; the pack insertion is reported privately to its owner.
			actor.SendPickUpItem((uint) scene.Torch, 1);
			observer.ExpectPackets((0x1D, "ground item picked up", p => Uid(p, 0) == scene.Torch));
			actor.SendDropItem((uint) scene.Torch, 30, 30, 0, scene.Pack);
			ExpectContained(actor, scene.Torch, scene.Pack);
			Assert.Equal(scene.Pack, ItemTransferScene.ReadState(this.Scope).TorchContainer);
			AssertNoContainerUpdate(observer, scene.Torch);

			// Open the nested bag before picking up and placing the item into it.
			Open(actor, scene.Bag);
			actor.SendPickUpItem((uint) scene.Torch, 1);
			actor.SendDropItem((uint) scene.Torch, 30, 30, 0, scene.Bag);
			ExpectContained(actor, scene.Torch, scene.Bag);
			Assert.Equal(scene.Bag, ItemTransferScene.ReadState(this.Scope).TorchContainer);
			AssertNoContainerUpdate(observer, scene.Torch);

			// Returning the same item to the world publishes its original identity and location.
			actor.SendPickUpItem((uint) scene.Torch, 1);
			actor.SendDropItem((uint) scene.Torch, (ushort) scene.X, (ushort) scene.Y, (sbyte) scene.Z, -1);
			observer.ExpectPackets((0x1A, "same item on ground",
				p => GroundItem(p, scene.Torch, scene.Model, scene.X, scene.Y, scene.Z)));
			Assert.True(ItemTransferScene.ReadState(this.Scope).TorchGround);
		}

		/// <summary>Drag and wear publishes the item's appearance; unequipping it returns it to the pack.</summary>
		[Fact]
		public void EquipmentIsPublishedAndCanBeUnequippedToThePack() {
			var (actor, scene) = ItemTransferScene.Create(this.Scope);
			TestGameClient observer = this.Scope.Admin;
			observer.FenceWorldTraffic();
			Open(actor, scene.Pack);

			// Real pickup and wear requests publish the item, layer, wearer and appearance to the observer.
			actor.SendPickUpItem((uint) scene.Torch, 1);
			observer.ExpectPackets((0x1D, "picked-up torch", p => Uid(p, 0) == scene.Torch));
			actor.SendDropToWearItem((uint) scene.Torch, (uint) scene.Actor);
			observer.ExpectPackets((0x2E, "worn torch", p => Uid(p, 0) == scene.Torch &&
				U16(p, 4) == scene.Model && p[7] == scene.Layer && Uid(p, 8) == scene.Actor &&
				U16(p, 12) == scene.Color));

			// Dragging from the wearer removes the public equipment before the private pack update.
			actor.SendPickUpItem((uint) scene.Torch, 1);
			observer.ExpectPackets((0x1D, "worn torch removed", p => Uid(p, 0) == scene.Torch));
			actor.SendDropItem((uint) scene.Torch, 30, 30, 0, scene.Pack);
			ExpectContained(actor, scene.Torch, scene.Pack);
			Assert.Equal(scene.Pack, ItemTransferScene.ReadState(this.Scope).TorchContainer);
		}

		/// <summary>Unheld drop/wear requests remove the client view without changing the item; valid pickup still works.</summary>
		[Fact]
		public void UnheldRequestsDoNotMoveTheItem() {
			var (actor, scene) = ItemTransferScene.Create(this.Scope);
			actor.FenceWorldTraffic();
			actor.SendDropItem((uint) scene.Torch, 30, 30, 0, scene.Pack);
			actor.ExpectPackets((0x1D, "unheld drop removed from view", p => Uid(p, 0) == scene.Torch));
			actor.SendDropToWearItem((uint) scene.Torch, (uint) scene.Actor);
			actor.ExpectPackets((0x1D, "unheld wear removed from view", p => Uid(p, 0) == scene.Torch));
			Assert.True(ItemTransferScene.ReadState(this.Scope).TorchGround);

			// A valid pickup and drop is the positive control for the same item and session.
			Open(actor, scene.Pack);
			actor.SendPickUpItem((uint) scene.Torch, 1);
			actor.SendDropItem((uint) scene.Torch, 30, 30, 0, scene.Pack);
			ExpectContained(actor, scene.Torch, scene.Pack);
			Assert.Equal(scene.Pack, ItemTransferScene.ReadState(this.Scope).TorchContainer);
		}

		/// <summary>An out-of-reach pickup is rejected while a nearby non-wearable item falls back to the pack.</summary>
		[Fact]
		public void UnreachablePickupIsRejectedAndNonWearableFallsBackToPack() {
			var (actor, scene) = ItemTransferScene.Create(this.Scope);
			actor.FenceWorldTraffic();
			actor.SendPickUpItem((uint) scene.Distant, 1);
			actor.ExpectPackets((0x27, "unreachable pickup rejected", p => p[0] == 1));
			var state = ItemTransferScene.ReadState(this.Scope);
			Assert.True(state.DistantGround);
			Assert.False(state.DistantDeleted);

			// Equipping a non-wearable bag on oneself uses the existing drop-on-character fallback.
			Open(actor, scene.Pack);
			actor.SendPickUpItem((uint) scene.NonWearable, 1);
			actor.SendDropToWearItem((uint) scene.NonWearable, (uint) scene.Actor);
			ExpectContained(actor, scene.NonWearable, scene.Pack);
			state = ItemTransferScene.ReadState(this.Scope);
			Assert.Equal(scene.Pack, state.NonWearableContainer);
			Assert.False(state.NonWearableGround);
		}

		/// <summary>Deleting an open container sends its removal without separate removals for its contents.</summary>
		[Fact]
		public void AViewerGetsOnlyTheContainersDelete() {
			TestGameClient viewer = this.Scope.Admin;
			this.Scope.RegisterCleanup(() =>
				Assert.Contains("True", this.Scope.Ask(viewer, ".TestItemCleanup", "ITEM_CLEANED: ")));
			string line = this.Scope.Ask(viewer, ".TestItemContainerViewSetup", "ITEM_CONTAINER_VIEW:");
			uint chest = Number(line, "chest");
			string list = line.Substring(line.IndexOf("daggers=", StringComparison.Ordinal) + "daggers=".Length);
			var daggers = new HashSet<int>();
			// Track every owned child so the open-container deletion assertion can reject duplicate removals.
			foreach (string uid in list.Substring(0, list.IndexOf(' ')).Split(',')) {
				daggers.Add(int.Parse(uid, CultureInfo.InvariantCulture));
			}

			// Open the container through the client before checking which removal packets reach that viewer.
			viewer.SendDoubleClick(chest);
			viewer.ExpectPackets((0x24, "opened chest", p => Uid(p, 0) == chest));
			string single = this.Scope.Ask(viewer, ".TestItemContainerViewDeleteOne", "ITEM_CONTAINER_VIEWONE:");
			int one = (int) Number(single, "dagger");
			Assert.Contains("gone=True", single);
			viewer.ExpectPackets((0x1D, "separately deleted child", p => Uid(p, 0) == one));
			Assert.True(daggers.Remove(one));

			// Check through the positive world fence so no later child removal can escape inspection.
			string result = this.Scope.Ask(viewer, ".TestItemContainerViewDelete", "ITEM_CONTAINER_VIEWDELETED:");
			Assert.Contains("wasOpen=True gone=True", result);
			string token = Guid.NewGuid().ToString("N");
			bool parentSeen = false;
			viewer.SendSpeech(".TestWorldFence \"" + token + "\"");
			viewer.UntilSpeech("WORLD_FENCE:" + token, (id, payload) => {
				if (id == 0x1D) {
					int uid = Uid(payload, 0);
					Assert.DoesNotContain(uid, daggers);
					parentSeen |= uid == chest;
				}
			});
			Assert.True(parentSeen, "The viewer did not receive the container removal.");
		}

		/// <summary>Reads a named decimal UID from a report, for example `chest=42 daggers=...` with `name` equal to `chest` returns 42.</summary>
		private static uint Number(string line, string name) {
			string value = line.Substring(line.IndexOf(name + "=", StringComparison.Ordinal) + name.Length + 1);
			return uint.Parse(value.Substring(0, value.IndexOf(' ')), CultureInfo.InvariantCulture);
		}

		/// <summary>Opens a container by double-click and waits for that container's draw response.</summary>
		private static void Open(TestGameClient client, int uid) {
			client.SendDoubleClick((uint) uid);
			client.ExpectPackets((0x24, "opened container", p => Uid(p, 0) == uid));
		}

		/// <summary>Waits for the owner's container update for the specified item and container.</summary>
		private static void ExpectContained(TestGameClient client, int item, int container) =>
			client.ReadContainerItem((uid, _, cont) => (uid & 0x3FFFFFFF) == item &&
				(cont & 0x3FFFFFFF) == container, TimeSpan.FromSeconds(15));

		/// <summary>Checks that private container updates for an item do not reach the public observer.</summary>
		private static void AssertNoContainerUpdate(TestGameClient observer, int item) {
			string token = Guid.NewGuid().ToString("N");
			observer.SendSpeech(".TestWorldFence \"" + token + "\"");
			observer.UntilSpeech("WORLD_FENCE:" + token, (id, payload) => {
				Assert.False(id == 0x25 && Uid(payload, 0) == item,
					"The observer received the actor's private container update.");
			});
		}
	}
}
