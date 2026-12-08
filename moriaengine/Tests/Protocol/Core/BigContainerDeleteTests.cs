using System;
using System.Collections.Generic;
using System.Globalization;
using Xunit;
using static SteamEngine.Tests.Fixtures.WorldPackets;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Recursive container deletion preserves item counts and avoids redundant child removal packets.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class BigContainerDeleteTests : ProtocolTest {
		public BigContainerDeleteTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
			this.Scope.RegisterCleanup(() =>
				Assert.Contains("True", this.Scope.Ask(this.Scope.Admin, ".TestBigContainerCleanup", "BIGDELETE_CLEANED: ")));
		}

		/// <summary>Flat, nested, timed and open containers delete all items within the existing timing bounds.</summary>
		[Fact]
		public void ABigContainerIsDeletedQuickly() {
			int mark = this.Servers.GameOutputSnapshot().Length;
			this.Scope.Ask(this.Scope.Admin, ".TestBigContainerDelete", "BIGDELETE_DONE");
			string output = this.Servers.GameOutputSnapshot().Substring(mark);
			Assert.Contains("BIGDELETE_CHECK: allGone=True", output);
			Assert.Contains("BIGDELETE_CHECK: twentyThousandTimedUnderHalfASecond=True", output);
			Assert.Contains("BIGDELETE_CHECK: twentyThousandOpenUnderATenthOfASecond=True", output);
		}

		/// <summary>An open container's viewer receives its removal without removals for its remaining children.</summary>
		[Fact]
		public void AViewerGetsOnlyTheContainersDelete() {
			TestGameClient viewer = this.Scope.Admin;
			string line = this.Scope.Ask(viewer, ".TestBigContainerViewSetup", "BIGDELETE_VIEW:");
			uint chest = Number(line, "chest");
			string list = line.Substring(line.IndexOf("daggers=", StringComparison.Ordinal) + "daggers=".Length);
			var daggers = new HashSet<int>();
			foreach (string uid in list.Substring(0, list.IndexOf(' ')).Split(',')) {
				daggers.Add(int.Parse(uid, CultureInfo.InvariantCulture));
			}

			// A real open response establishes that the viewer is subscribed before any deletion.
			viewer.SendDoubleClick(chest);
			viewer.ExpectPackets((0x24, "opened chest", p => Uid(p, 0) == chest));
			string single = this.Scope.Ask(viewer, ".TestBigContainerViewDeleteOne", "BIGDELETE_VIEWONE:");
			int one = (int) Number(single, "dagger");
			Assert.Contains("gone=True", single);
			viewer.ExpectPackets((0x1D, "separately deleted child", p => Uid(p, 0) == one));
			Assert.True(daggers.Remove(one));

			// Check every packet through the ordered world fence, including those after the parent removal.
			string result = this.Scope.Ask(viewer, ".TestBigContainerViewDelete", "BIGDELETE_VIEWDELETED:");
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

		/// <summary>Reads a named decimal UID from a space-separated server report.</summary>
		private static uint Number(string line, string name) {
			string value = line.Substring(line.IndexOf(name + "=", StringComparison.Ordinal) + name.Length + 1);
			return uint.Parse(value.Substring(0, value.IndexOf(' ')), CultureInfo.InvariantCulture);
		}
	}
}
