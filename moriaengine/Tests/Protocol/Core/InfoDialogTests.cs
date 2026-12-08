using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Inspects real characters and corpses through the administrator's targeting and dialogs.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class InfoDialogTests : ProtocolTest {
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

		public InfoDialogTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
			this.Scope.RegisterCleanup(() =>
				Assert.Contains("True", this.Scope.Ask(this.Scope.Admin, ".TestInfoCleanup", "INFO_CLEANED:")));
		}

		/// <summary>The titan's skills link opens a populated data view through the actual dialog.</summary>
		[Fact]
		public void TitanSkillsFieldHasARealDataView() {
			uint titan = this.SetupTitan();
			var skills = this.OpenField(titan, "Skills");
			Assert.DoesNotContain(skills.Strings, s => s.Contains("No DataView found", StringComparison.Ordinal));
			Assert.Contains(skills.Strings, s => Regex.IsMatch(s, @"^\[\d+\] .+"));
		}

		/// <summary>A disposable player's abilities link opens a populated data view.</summary>
		[Fact]
		public void AbilitiesFieldHasARealDataView() {
			uint player = this.SetupAbility();
			var abilities = this.OpenField(player, "Abilities");
			Assert.DoesNotContain(abilities.Strings, s => s.Contains("No DataView found", StringComparison.Ordinal));
			Assert.Contains(abilities.Strings, s => s.Contains("a_weapon_dodge", StringComparison.Ordinal));
		}

		/// <summary>List rows identify the real skill and ability rather than only their indices.</summary>
		[Fact]
		public void ListEntryLabelsShowRealNamesNotJustAnIndex() {
			var skills = this.OpenField(this.SetupTitan(), "Skills");
			Assert.Contains(skills.Strings, s => Regex.IsMatch(s, @"^\[0\] [A-Za-z]"));
			var abilities = this.OpenField(this.SetupAbility(), "Abilities");
			Assert.Contains(abilities.Strings, s => Regex.IsMatch(s, @"^\[\d+\] .*a_weapon_dodge"));
		}

		/// <summary>A real corpse opens an info dialog without the invalid light-property error.</summary>
		[Fact]
		public void InfoDialogOnCorpseDoesNotCrash() {
			var victim = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Info Victim");
			uint corpse = ReadUid(this.Scope.Ask(victim, ".TestCoreInfoCorpse", "INFO_CORPSE:"), "INFO_CORPSE:");
			int mark = this.Servers.GameOutputSnapshot().Length;
			var dialog = this.OpenInfo(corpse);
			Assert.Contains(dialog.Strings, s => s.StartsWith("Info dialog", StringComparison.Ordinal));
			Assert.DoesNotContain("Light property is not valid for corpses", this.Servers.GameOutputSnapshot().Substring(mark));
		}

		private uint SetupTitan() =>
			ReadUid(this.Scope.Ask(this.Scope.Admin, ".TestInfoTitan", "INFO_TITAN:"), "INFO_TITAN:");

		/// <summary>Creates a disposable player with an ability to inspect.</summary>
		private uint SetupAbility() {
			var player = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Info Ability");
			return ReadUid(this.Scope.Ask(player, ".TestInfoAbility", "INFO_ABILITY:"), "INFO_ABILITY:");
		}

		private static uint ReadUid(string line, string marker) =>
			uint.Parse(line.Substring(marker.Length).Trim(), CultureInfo.InvariantCulture);

		/// <summary>Opens the targeted object's actual info gump after observing its target cursor.</summary>
		private (int GumpUid, string LayoutText, List<string> Strings) OpenInfo(uint uid) {
			var admin = this.Scope.Admin;
			admin.SendSpeech(".x info");
			admin.ReadPacketPayload(0x6c, Wait);
			admin.SendTargetUid(uid);
			return admin.ReadGumpDialogWithStrings(Wait);
		}

		/// <summary>Pages to a named field and presses the link rendered beside its label.</summary>
		private (int GumpUid, string LayoutText, List<string> Strings) OpenField(uint uid, string field) {
			var dialog = this.OpenInfo(uid);
			// Follow only rendered paging controls until the requested link appears.
			for (int page = 0; page < 20; page++) {
				int button = FieldButton(dialog.LayoutText, dialog.Strings, field);
				if (button != 0) {
					this.Scope.Admin.SendGumpResponse(dialog.GumpUid, button);
					return this.Scope.Admin.ReadGumpDialogWithStrings(Wait);
				}
				Assert.Matches(@"\{\s*button\s+\d+\s+\d+\s+\d+\s+\d+\s+1\s+0\s+98764\s*\}", dialog.LayoutText);
				this.Scope.Admin.SendGumpResponse(dialog.GumpUid, 98764);
				dialog = this.Scope.Admin.ReadGumpDialogWithStrings(Wait);
			}
			throw new InvalidOperationException("The info dialog never showed field " + field);
		}

		/// <summary>Matches a rendered label to the nearest link button in the same row and column.</summary>
		private static int FieldButton(string layout, List<string> strings, string field) {
			// Locate the named text and its adjacent link in the same visual row.
			foreach (Match text in Regex.Matches(layout, @"\{\s*text\s+(\d+)\s+(\d+)\s+\d+\s+(\d+)\s*\}")) {
				int index = int.Parse(text.Groups[3].Value, CultureInfo.InvariantCulture);
				if (index >= strings.Count || !strings[index].StartsWith(field + "(", StringComparison.Ordinal)) {
					continue;
				}
				int x = int.Parse(text.Groups[1].Value, CultureInfo.InvariantCulture);
				int y = int.Parse(text.Groups[2].Value, CultureInfo.InvariantCulture);
				var button = Regex.Matches(layout, @"\{\s*button\s+(\d+)\s+(\d+)\s+\d+\s+\d+\s+1\s+0\s+(\d+)\s*\}")
					.Cast<Match>()
					.Select(m => (X: int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture),
						Y: int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture),
						Id: int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture)))
					.Where(b => b.X > x && b.X - x < 200 && Math.Abs(b.Y - y) < 10 && b.Id >= 10 && b.Id < 1000)
					.OrderBy(b => b.X).FirstOrDefault();
				return button.Id;
			}
			return 0;
		}
	}
}
