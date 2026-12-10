using System;
using System.Globalization;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Plane 2 has its own terrain and is sent to clients on travel and relog.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class MultiMapTests : ProtocolTest {
		private const string CharacterName = "Map Walker";
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

		public MultiMapTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Checks facet transitions, relog on plane 2, and different responses to the same walk on both facets.</summary>
		[Fact]
		public void Plane2IsItsOwnMap() {
			// On entry the facet packet precedes the world-ready packet, so read both in order.
			string account = this.Scope.NewAccount();
			var (actor, _) = this.Scope.Connect(account);
			actor.SendCreateCharacter(CharacterName);
			Assert.Equal(0, actor.ReadFacetChange(Wait));
			actor.ReadPacketPayload(0x55, Wait);
			uint uid = this.Scope.Uid(actor);

			// The shipped plane-2 regions must be walkable on their own terrain, not map 0's.
			string walks = this.Scope.Ask(this.Scope.Admin, ".TestMultiMapWalks " + uid, "MULTIMAP_WALKS:");
			Assert.Contains("regions=14 sizeX=2304 sizeY=1600 plane0=6144,4096 land=-10 stuck=[]", walks);
			Assert.Contains("m=2 region=Ered Mithrinska Jeskyne", this.Position(uid, " 19 1196 -10 2"));
			Assert.Equal(2, actor.ReadFacetChange(Wait));
			Assert.Contains("m=0 ", this.Position(uid, " 2771 2761 0 0"));
			Assert.Equal(0, actor.ReadFacetChange(Wait));
			Assert.Contains("m=2 region=Ered Mithrinska Jeskyne", this.Position(uid, " 19 1196 -10 2"));
			Assert.Equal(2, actor.ReadFacetChange(Wait));

			// Re-enter before moving again so setup cannot hide a broken login facet or position.
			this.Scope.Disconnect(actor);
			var (relogged, characters) = this.Scope.Connect(account);
			int slot = Array.IndexOf(characters, CharacterName);
			Assert.InRange(slot, 0, characters.Length - 1);
			relogged.SendSelectCharacter(slot);
			Assert.Equal(2, relogged.ReadFacetChange(Wait));
			relogged.ReadPacketPayload(0x55, Wait);
			Assert.Equal(uid, this.Scope.Uid(relogged));
			Assert.Contains("x=19 y=1196 z=-10 m=2 region=Ered Mithrinska Jeskyne", this.Position(uid));

			// A heading blocked at the same coordinates on facet 0 distinguishes the movement paths.
			string route = this.Scope.Ask(this.Scope.Admin, ".TestMultiMapStep " + uid, "MULTIMAP_STEP:");
			string[] step = route.Split(' ', 4);
			Assert.True(int.TryParse(step[1], NumberStyles.None, CultureInfo.InvariantCulture, out int direction), route);
			byte sequence = 0;
			if (bool.Parse(step[2])) {
				relogged.MoveAndExpectAcknowledgement(direction, false, sequence++);
			}
			relogged.MoveAndExpectAcknowledgement(direction, false, sequence++);
			Assert.StartsWith("MULTIMAP_AT: " + step[3] + " region=", this.Position(uid));

			// Keep the coordinates and facing identical on facet 0, where the actual request must be refused.
			string blockedAt = this.Position(uid, " 19 1196 -10 0");
			Assert.StartsWith("MULTIMAP_AT: x=19 y=1196 z=-10 m=0 region=", blockedAt);
			Assert.EndsWith(" facing=" + direction.ToString(CultureInfo.InvariantCulture), blockedAt);
			Assert.Equal(0, relogged.ReadFacetChange(Wait));
			relogged.SendMoveRequest(direction, false, sequence);
			relogged.ExpectPackets((0x21, "facet 0 rejects the step at its origin", p => p[0] == sequence &&
				WorldPackets.U16(p, 1) == 19 && WorldPackets.U16(p, 3) == 1196 && p[5] == direction && (sbyte) p[6] == -10));
			Assert.Equal(blockedAt, this.Position(uid));
		}

		private string Position(uint uid, string destination = "") =>
			this.Scope.Ask(this.Scope.Admin, $".TestMultiMapPosition \"{uid}{destination}\"", "MULTIMAP_AT:");
	}
}
