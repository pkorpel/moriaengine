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
		}

		/// <summary>The titan's skills link opens a populated data view through the actual dialog.</summary>
		[Fact]
		public void TitanSkillsFieldHasARealDataView() {
			this.RegisterInfoCleanup();
			uint titan = this.SetupTitan();
			var skills = this.OpenField(titan, "Skills");
			Assert.Contains(skills.Strings, s => Regex.IsMatch(s, @"^\[\d+\] Wrestling\(Obj\)$"));
		}

		/// <summary>A disposable player's abilities link opens a populated data view.</summary>
		[Fact]
		public void AbilitiesFieldHasARealDataView() {
			uint player = this.SetupAbility();
			var abilities = this.OpenField(player, "Abilities");
			Assert.Contains("[0] a_weapon_dodge(Obj)", abilities.Strings);
		}

		/// <summary>The corpse's info fields show its actual owner name and non-emitting light value.</summary>
		[Fact]
		public void CorpseInfoShowsOwnerNameAndLight() {
			var victim = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Info Victim");
			this.RegisterInfoCleanup(this.Scope.Uid(victim));
			uint corpse = ReadUid(this.Scope.Ask(victim, ".TestInfoDialogCorpse", "INFO_CORPSE:"), "INFO_CORPSE:");
			Assert.Equal("\"Info Victim\"", this.ReadFieldValue(corpse, "OwnerName"));
			Assert.Equal("Empty", this.ReadFieldValue(corpse, "Light"));
		}

		private uint SetupTitan() =>
			ReadUid(this.Scope.Ask(this.Scope.Admin, ".TestInfoTitan", "INFO_TITAN:"), "INFO_TITAN:");

		/// <summary>Registers cleanup before a test creates server-owned inspection probes.</summary>
		private void RegisterInfoCleanup(uint? owner = null) =>
			this.Scope.RegisterCleanup(() =>
				Assert.Contains("True", this.Scope.Ask(this.Scope.Admin, ".TestInfoCleanup" +
					(owner.HasValue ? " " + owner.Value : ""), "INFO_CLEANED:")));

		/// <summary>Creates a disposable player with an ability to inspect.</summary>
		private uint SetupAbility() {
			var player = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Info Ability");
			return ReadUid(this.Scope.Ask(player, ".TestInfoAbility", "INFO_ABILITY:"), "INFO_ABILITY:");
		}

		/// <summary>Parses the UID following a server-output marker.</summary>
		/// <example><c>ReadUid("INFO_CORPSE: 42", "INFO_CORPSE:")</c> returns <c>42</c>.</example>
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
			var dialog = this.FindFieldPage(uid, field);
			int button = FieldButton(dialog.LayoutText, dialog.Strings, field);
			Assert.NotEqual(0, button);
			this.Scope.Admin.SendGumpResponse(dialog.GumpUid, button);
			return this.Scope.Admin.ReadGumpDialogWithStrings(Wait);
		}

		/// <summary>Pages through the targeted object's info dialog to the requested field.</summary>
		private (int GumpUid, string LayoutText, List<string> Strings) FindFieldPage(uint uid, string field) {
			var dialog = this.OpenInfo(uid);
			// Follow only rendered paging controls until the requested field appears.
			for (int page = 0; page < 20; page++) {
				if (dialog.Strings.Any(text => text == field || text.StartsWith(field + "(", StringComparison.Ordinal))) {
					return dialog;
				}
				Assert.Matches(@"\{\s*button\s+\d+\s+\d+\s+\d+\s+\d+\s+1\s+0\s+98764\s*\}", dialog.LayoutText);
				this.Scope.Admin.SendGumpResponse(dialog.GumpUid, 98764);
				dialog = this.Scope.Admin.ReadGumpDialogWithStrings(Wait);
			}
			throw new InvalidOperationException("The info dialog never showed field " + field);
		}

		/// <summary>Reads the displayed text or edit-box value beside a named field, not an unrelated value on the page.</summary>
		private string ReadFieldValue(uint uid, string field) {
			var dialog = this.FindFieldPage(uid, field);
			var texts = Regex.Matches(dialog.LayoutText, @"\{\s*text\s+(\d+)\s+(\d+)\s+\d+\s+(\d+)\s*\}").Cast<Match>();
			Match label = texts.Single(text => {
				string name = dialog.Strings[int.Parse(text.Groups[3].Value, CultureInfo.InvariantCulture)];
				return name == field || name.StartsWith(field + "(", StringComparison.Ordinal);
			});
			int x = int.Parse(label.Groups[1].Value, CultureInfo.InvariantCulture);
			int y = int.Parse(label.Groups[2].Value, CultureInfo.InvariantCulture);

			// Values can be plain text or editable input; both carry a string-table index.
			var inputs = Regex.Matches(dialog.LayoutText,
				@"\{\s*textentry\s+(\d+)\s+(\d+)\s+\d+\s+\d+\s+\d+\s+\d+\s+(\d+)\s*\}").Cast<Match>();
			Match value = texts.Concat(inputs)
				.Where(text => int.Parse(text.Groups[1].Value, CultureInfo.InvariantCulture) > x &&
					int.Parse(text.Groups[1].Value, CultureInfo.InvariantCulture) - x < 250 &&
					Math.Abs(int.Parse(text.Groups[2].Value, CultureInfo.InvariantCulture) - y) < 10)
				.OrderBy(text => int.Parse(text.Groups[1].Value, CultureInfo.InvariantCulture)).First();
			return dialog.Strings[int.Parse(value.Groups[3].Value, CultureInfo.InvariantCulture)];
		}

		/// <summary>Matches a rendered label to the nearest link button in the same row and column.</summary>
		private static int FieldButton(string layout, List<string> strings, string field) {
			// Locate the named text and its adjacent link in the same visual row.
			foreach (Match text in Regex.Matches(layout, @"\{\s*text\s+(\d+)\s+(\d+)\s+\d+\s+(\d+)\s*\}")) {
				int index = int.Parse(text.Groups[3].Value, CultureInfo.InvariantCulture);
				if (!strings[index].StartsWith(field + "(", StringComparison.Ordinal)) {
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
