using System;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>
	/// Static regions come from the converted archive map (scripts/converted/map.def, generated from the Erebor archive's
	/// spheremap.scp): names, flags, events, hierarchy and Erebor's realm and city tags, the map's lookup, and what the flags
	/// allow. GM edits surviving a restart are part of the restart smoke.
	/// </summary>
	[Collection(GameServerPairCollection.Name)]
	public class RegionTests : ProtocolTest {
		public RegionTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Every archive region loads with its own data, and the map finds it at its coordinates.</summary>
		[Fact]
		public void ArchiveRegionsLoadWithTheirData() {
			Assert.Contains("all=769 fromScripts=769 gmModified=0", this.Ask(".TestRegionCount", "REGION_COUNT:"));
			Assert.Contains("exists=True name=Ereborsky dul fromScripts=True gmModified=False flags=0x8c0 events=r_doly_nohorse resources=r_doly group=Doly parent=a_world rects=1",
				this.Report("a_Ereborsky_dul"));

			// a_dum_1, a player house under Barad-dur.
			string house = this.Report("a_dum_1");
			Assert.Contains("events=r_playerhouse+r_nosumon", house);
			Assert.Contains("parent=a_Barad_dur", house);

			// #892 - Erebor's tag.realm and tag.jmeno_mesta.
			Assert.Contains("realm=Gondor realmTag=1 city=Dol_Amroth ", this.Report("a_Pelargir"));
			Assert.Contains("realm=Mordor realmTag=2 city=Barad-dur ", this.Report("a_Barad_dur"));
			Assert.EndsWith("-> a_Ereborsky_dul", this.Ask(".TestRegionAt 0 4740 2190", "REGION_AT: 0,4740,2190"));
		}

		/// <summary>
		/// #818 - Sphere's FLAGS 00812 (underground, no recall in, no Teleport) is 0x8c0 in the engine's terms, so magic still
		/// works in a_Ereborsky_dul. a_Jail's 06d9f has Sphere's ANTIMAGIC_ALL: no casting.
		/// </summary>
		[Fact]
		public void RegionFlagsDecideWhetherASpellCanBeCast() {
			TestGameClient caster = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Region Caster");
			uint uid = this.Scope.Uid(caster);
			Assert.EndsWith("in=True cast=True", this.Ask($".TestRegionCanCast \"{uid} a_Ereborsky_dul\"", "REGION_CAN_CAST: a_Ereborsky_dul"));
			Assert.EndsWith("in=True cast=False", this.Ask($".TestRegionCanCast \"{uid} a_Jail\"", "REGION_CAN_CAST: a_Jail"));
		}

		private string Report(string defname) =>
			this.Ask($".TestRegionReport \"{defname}\"", "REGION_REPORT: " + defname + " ");

		private string Ask(string command, string marker) => this.Scope.Ask(this.Scope.Admin, command, marker);
	}
}
