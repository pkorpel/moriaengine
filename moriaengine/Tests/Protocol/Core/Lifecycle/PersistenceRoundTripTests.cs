using System;
using System.Globalization;
using System.IO;
using Xunit;

using SteamEngine.Tests.Fixtures;

namespace SteamEngine.Tests.Protocol.Core.Lifecycle {
	/// <summary>Checks instance, plugin, def, static, timer and serializer-backed state across one real restart.</summary>
	public sealed class PersistenceRoundTripTests {
		private const string Account = "persistmatrix";
		private const string Character = "Persistence Matrix";
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

		/// <summary>Checks a clean def save, mutates representative saveable state, and verifies its identity and values after reload.</summary>
		[Fact]
		public void SupportedPersistenceMechanismsRoundTripAcrossOneRestart() {
			int itemUid = 0, corpseUid = 0;
			SaveSnapshots.AcrossRestart(first => {
				first.AssertCleanBoot();
				using var client = TestCommands.Connect(Account, Character);
				// Save before changing any test state so this snapshot proves an untouched world writes no def sections.
				string baseline = TestCommands.Ask(first, client, ".TestPersistenceBaselineSave", "PERSISTENCE_BASELINE:");
				Assert.Contains("success=True", baseline);
				AssertNoDefSections(first, SaveFolder(baseline));

				// Edit the live def through the GM command parser before saving the changed world.
				client.SendSpeech(".c_a_jackrabbit.MoveRate = 0.25");

				// Keep the item and corpse UIDs in the test so reload can find both without saved bookkeeping tags.
				int corpseMark = first.GameOutputSnapshot().Length;
				string prepared = TestCommands.Ask(first, client, ".TestPersistencePrepare", "PERSISTENCE_PREPARED:");
				Assert.True(first.WaitForGameOutputSince("PERSISTENCE_CORPSE_READY:", corpseMark, Wait),
					"The deferred corpse creation did not finish:\n" + first.GameOutputSnapshot());
				string ready = LastLine(first.GameOutputSnapshot(), "PERSISTENCE_CORPSE_READY:");
				Assert.Contains("direction=SouthWest", ready);
				itemUid = ReadUid(prepared, "item=");
				corpseUid = ReadUid(ready, "corpse=");

				// Check the exact snapshot for the edited def, saved static data and generated Thing fields.
				string saved = TestCommands.Ask(first, client, ".TestPersistenceSaveRoundTrip", "PERSISTENCE_SAVE:");
				Assert.Contains("success=True", saved);
				string saveFolder = SaveFolder(saved);
				string[] globalsSave = File.ReadAllLines(Path.Combine(saveFolder, "globals.sav"));
				Assert.Contains("[NPCDef c_a_jackrabbit]", globalsSave, StringComparer.OrdinalIgnoreCase);
				Assert.Contains("moveRate=0.25", globalsSave, StringComparer.OrdinalIgnoreCase);
				Assert.Contains(globalsSave, line => line.Contains("\"GatheringDelaySystem:instance\"", StringComparison.Ordinal));
				Assert.Contains("baseDelaySeconds=7.5", globalsSave);
				string[] thingsSave = File.ReadAllLines(Path.Combine(saveFolder, "things.sav"));
				Assert.Contains("direction=(Enum:Direction)5", thingsSave, StringComparer.OrdinalIgnoreCase);
				Assert.Contains("DeletedThing=null", thingsSave, StringComparer.OrdinalIgnoreCase);
			}, second => {
				second.AssertCleanBoot();
				using var client = TestCommands.ConnectExisting(Account, Character);

				// Pass the original UIDs back so the report checks the same objects after restart.
				string command = FormattableString.Invariant($".TestPersistenceReport \"{itemUid} {corpseUid}\"");
				string report = TestCommands.Ask(second, client, command, "PERSISTENCE_ROUNDTRIP:");
				foreach (string part in new[] {
						"sameObject=True", "thingIdentity=True", "deletedThing=True", "selfIdentity=True", "worldIdentity=True", "defIdentity=True",
						"pluginIdentity=True", "numbers=True", "enumTypes=True", "points=True", "pluginKey=True", "dateTime=True",
						"ipAddress=True", "resources=True", "collections=True", "timer=True", "corpseDirection=SouthWest",
						"invul=True", "insubst=True", "race=Human", "nation=Ereboran", "realm=Mordor", "regenPlugin=True",
						"defMoveRate=0.25", "defTag=persistence-def-tag", "gatherDelay=7.5"
					}) {
					Assert.Contains(" " + part + " ", report, StringComparison.Ordinal);
				}
				Assert.True(report.Contains("arrayShared=True arrayIndependent=True listShared=True listIndependent=True",
					StringComparison.Ordinal), "Collection identity was not preserved: " + report);
				Assert.EndsWith(" |", report, StringComparison.Ordinal);
				TestCommands.Disconnect(second, client, client.LocalPort, second.GameOutputSnapshot().Length);
			});
		}

		/// <summary>Reads a positive UID field: <c>ReadUid("PERSISTENCE_PREPARED: item=42 |", "item=")</c> returns 42.</summary>
		private static int ReadUid(string report, string field) {
			int start = report.IndexOf(field, StringComparison.Ordinal);
			Assert.True(start >= 0, "No " + field + " in " + report);
			string value = report.Substring(start + field.Length).Split(' ', 2)[0];
			Assert.True(int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int uid) && uid > 0,
				"Invalid " + field + " in " + report);
			return uid;
		}

		/// <summary>Resolves the save folder: <c>SaveFolder("PERSISTENCE_SAVE: success=True folder=/tmp/save |")</c> returns <c>/tmp/save</c> if it exists.</summary>
		private static string SaveFolder(string report) {
			string marker = "folder=";
			int start = report.IndexOf(marker, StringComparison.Ordinal);
			Assert.True(start >= 0, "No save folder in " + report);
			string folder = report.Substring(start + marker.Length).TrimEnd(' ', '|');
			Assert.True(Directory.Exists(folder), "The reported save folder does not exist: " + folder);
			return folder;
		}

		/// <summary>Checks the full `//Defs` section and fails if a clean world wrote any changed def.</summary>
		private static void AssertNoDefSections(GameServerPairFixture fixture, string folder) {
			string save = File.ReadAllText(Path.Combine(folder, "globals.sav")).Replace("\r\n", "\n", StringComparison.Ordinal);
			int start = save.IndexOf("//Defs", StringComparison.Ordinal);
			Assert.True(start >= 0, "No //Defs section in globals.sav.");
			int nextComment = save.IndexOf("\n//", start + 6, StringComparison.Ordinal);
			string defSection = save.Substring(start, (nextComment < 0 ? save.Length : nextComment) - start)
				.Replace("[EOF]", string.Empty, StringComparison.Ordinal);
			int firstDef = defSection.IndexOf("\n[", StringComparison.Ordinal);
			Assert.True(firstDef < 0, "A clean world wrote a def section:\n" +
				(firstDef < 0 ? string.Empty : defSection.Substring(firstDef, Math.Min(1500, defSection.Length - firstDef))) +
				"\nServer output:\n" + fixture.GameOutputSnapshot());
		}

		/// <summary>Returns the last complete log line containing a unique marker.</summary>
		private static string LastLine(string output, string marker) {
			int index = output.LastIndexOf(marker, StringComparison.Ordinal);
			Assert.True(index >= 0, "No '" + marker + "' in:\n" + output);
			return GameServerPairFixture.LineAt(output, index);
		}
	}
}
