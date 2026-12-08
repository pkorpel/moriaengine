using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Exercises deterministic gump and picture-menu answers through MenuStyles.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class MenuStyleTests : ProtocolTest {
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
		private static readonly string[] CycleMessages = {
			"Menu se ted otevira jako dialog.",
			"Menu se ted otevira jako obrazkove menu.",
			"Menu se ted otevira obema zpusoby, plati prvni volba."
		};

		public MenuStyleTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Cycles styles and proves cancellation, stale answers and either first adapter in both mode.</summary>
		[Fact]
		public void MenusCycleAndHonorOnlyTheFirstAnswer() {
			TestGameClient client = this.Scope.CreateCharacter(this.Scope.NewAccount(), "Menu Style Tester");
			int style = this.ReadStyle(client);
			Assert.InRange(style, 0, 2);

			// Start at dialog style so each adapter gets a deterministic, directly inspected pass.
			while (style != 0) {
				style = (style + 1) % 3;
				this.CycleStyle(client, style);
			}
			this.CheckDialogResponses(client);

			this.CycleStyle(client, 1);
			this.CheckPictureResponses(client);

			this.CycleStyle(client, 2);
			this.CheckBothWithGumpFirst(client);

			this.CycleStyle(client, 0);
			this.CycleStyle(client, 1);
			this.CycleStyle(client, 2);
			this.CheckBothWithPictureFirst(client);
			this.CheckBothCancellation(client);

			this.CycleStyle(client, 0);
		}

		/// <summary>Checks gump selection, cancellation and repeated responses against the real dialog packet.</summary>
		private void CheckDialogResponses(TestGameClient client) {
			// A cancellation closes its gump; its repeated UID cannot count as a second answer.
			var cancel = this.ShowDialog(client);
			client.SendGumpResponse(cancel.GumpUid, 0);
			this.AssertState(client, 0, 1, "cancel");
			client.SendGumpResponse(cancel.GumpUid, 1);
			this.AssertState(client, 0, 1, "cancel");

			// The same one-answer rule applies to a selected button.
			var choice = this.ShowDialog(client);
			client.SendGumpResponse(choice.GumpUid, 2);
			this.AssertState(client, 0, 1, "choice=2");
			client.SendGumpResponse(choice.GumpUid, 1);
			this.AssertState(client, 0, 1, "choice=2");
		}

		/// <summary>Checks pictured rows, cancellation, duplicate answers and an answer from an old menu UID.</summary>
		private void CheckPictureResponses(TestGameClient client) {
			// Cancellation consumes this menu UID, so a later row answer is stale.
			var cancel = this.ShowPictureMenu(client);
			client.SendItemMenuChoice(cancel.MenuUid, 0);
			this.AssertState(client, 1, 1, "cancel");
			client.SendItemMenuChoice(cancel.MenuUid, 2);
			this.AssertState(client, 1, 1, "cancel");

			// An older menu cannot answer a newer menu; only the current UID records a choice.
			var current = this.ShowPictureMenu(client);
			client.SendItemMenuChoice(cancel.MenuUid, 1);
			this.AssertState(client, 1, 0, "none");
			client.SendItemMenuChoice(current.MenuUid, 1);
			client.SendItemMenuChoice(current.MenuUid, 2);
			this.AssertState(client, 1, 1, "choice=1");
		}

		/// <summary>Checks that a gump answer wins over its still-visible picture-menu adapter.</summary>
		private void CheckBothWithGumpFirst(TestGameClient client) {
			var both = this.ShowBoth(client);
			// The gump closes first, so the picture adapter's later response has no effect.
			client.SendGumpResponse(both.Gump.GumpUid, 2);
			client.SendItemMenuChoice(both.Menu.MenuUid, 1);
			this.AssertState(client, 2, 1, "choice=2");
			client.SendGumpResponse(both.Gump.GumpUid, 1);
			this.AssertState(client, 2, 1, "choice=2");
		}

		/// <summary>Checks that a picture-menu answer wins and makes its gump response stale.</summary>
		private void CheckBothWithPictureFirst(TestGameClient client) {
			var both = this.ShowBoth(client);
			// The menu forgets its paired gump; subsequent gump and menu answers are stale.
			client.SendItemMenuChoice(both.Menu.MenuUid, 2);
			client.SendGumpResponse(both.Gump.GumpUid, 1);
			client.SendItemMenuChoice(both.Menu.MenuUid, 1);
			this.AssertState(client, 2, 1, "choice=2");
		}

		/// <summary>Checks each adapter's cancellation while both menus are open.</summary>
		private void CheckBothCancellation(TestGameClient client) {
			// Cancelling the picture menu leaves the gump available for a choice.
			var both = this.ShowBoth(client);
			client.SendItemMenuChoice(both.Menu.MenuUid, 0);
			this.AssertState(client, 2, 0, "none");
			client.SendGumpResponse(both.Gump.GumpUid, 1);
			this.AssertState(client, 2, 1, "choice=1");

			// Cancelling the gump consumes the selection and makes the picture answer stale.
			both = this.ShowBoth(client);
			client.SendGumpResponse(both.Gump.GumpUid, 0);
			client.SendItemMenuChoice(both.Menu.MenuUid, 1);
			this.AssertState(client, 2, 1, "cancel");
		}

		/// <summary>Opens the gump adapter and verifies its heading, choices and drawn response buttons.</summary>
		private (int GumpUid, string LayoutText, System.Collections.Generic.List<string> Strings) ShowDialog(TestGameClient client) {
			this.Scope.Ask(client, ".TestMenuStyleShow", "MENU_STYLE_SHOW: ready");
			var dialog = client.ReadGumpDialogWithStrings(Wait);
			Assert.Contains("Menu Style Test", dialog.Strings);
			Assert.Contains("Alpha", dialog.Strings);
			Assert.Contains("Beta", dialog.Strings);
			Assert.Matches(@"\bbutton\s+\d+\s+\d+\s+\d+\s+\d+\s+1\s+0\s+0\b", dialog.LayoutText);
			Assert.Matches(@"\bbutton\s+\d+\s+\d+\s+\d+\s+\d+\s+1\s+0\s+1\b", dialog.LayoutText);
			Assert.Matches(@"\bbutton\s+\d+\s+\d+\s+\d+\s+\d+\s+1\s+0\s+2\b", dialog.LayoutText);
			return dialog;
		}

		/// <summary>Opens a picture-menu adapter and verifies its fixed pictured rows.</summary>
		private (int MenuUid, string Header, System.Collections.Generic.List<(int Model, int Color, string Text)> Rows)
				ShowPictureMenu(TestGameClient client) {
			this.Scope.Ask(client, ".TestMenuStyleShow", "MENU_STYLE_SHOW: ready");
			var menu = client.ReadItemMenu(Wait);
			Assert.Equal("Menu Style Test", menu.Header);
			Assert.Equal(new[] { "Alpha", "Beta" }, menu.Rows.Select(row => row.Text));
			Assert.Equal(new[] { 0x2120, 0x20df }, menu.Rows.Select(row => row.Model));
			Assert.Equal(new[] { 0, 0 }, menu.Rows.Select(row => row.Color));
			return menu;
		}

		/// <summary>Reads both packets emitted when the style displays both adapters.</summary>
		private ((int GumpUid, string LayoutText, System.Collections.Generic.List<string> Strings) Gump,
				(int MenuUid, string Header, System.Collections.Generic.List<(int Model, int Color, string Text)> Rows) Menu)
				ShowBoth(TestGameClient client) {
			this.Scope.Ask(client, ".TestMenuStyleShow", "MENU_STYLE_SHOW: ready");
			var gump = client.ReadGumpDialogWithStrings(Wait);
			Assert.Contains("Menu Style Test", gump.Strings);
			Assert.Contains("Alpha", gump.Strings);
			Assert.Contains("Beta", gump.Strings);
			Assert.Matches(@"\bbutton\s+\d+\s+\d+\s+\d+\s+\d+\s+1\s+0\s+0\b", gump.LayoutText);
			Assert.Matches(@"\bbutton\s+\d+\s+\d+\s+\d+\s+\d+\s+1\s+0\s+1\b", gump.LayoutText);
			Assert.Matches(@"\bbutton\s+\d+\s+\d+\s+\d+\s+\d+\s+1\s+0\s+2\b", gump.LayoutText);
			var menu = client.ReadItemMenu(Wait);
			Assert.Equal("Menu Style Test", menu.Header);
			Assert.Equal(new[] { "Alpha", "Beta" }, menu.Rows.Select(row => row.Text));
			Assert.Equal(new[] { 0x2120, 0x20df }, menu.Rows.Select(row => row.Model));
			return (gump, menu);
		}

		/// <summary>Advances the real .menustyle command and confirms its message and stored style.</summary>
		private void CycleStyle(TestGameClient client, int expectedStyle) {
			client.SendSpeech(".menustyle");
			Assert.Equal(CycleMessages[expectedStyle], client.ReadSystemMessage(Wait));
			this.AssertState(client, expectedStyle, null, null);
		}

		/// <summary>Reads the current menu style from a command/report fence.</summary>
		private int ReadStyle(TestGameClient client) {
			string report = this.Scope.Ask(client, ".TestMenuStyleReport", "MENU_STYLE_REPORT:");
			return int.Parse(Regex.Match(report, @"style=(\d+)").Groups[1].Value, CultureInfo.InvariantCulture);
		}

		/// <summary>Checks menu style and, when provided, the callback count and last answer.</summary>
		private void AssertState(TestGameClient client, int style, int? count, string result) {
			string report = this.Scope.Ask(client, ".TestMenuStyleReport", "MENU_STYLE_REPORT:");
			Assert.Contains("style=" + style + " ", report);
			if (count.HasValue) {
				Assert.Contains("count=" + count.Value + " ", report);
			}
			if (result != null) {
				Assert.EndsWith("result=" + result, report);
			}
		}
	}
}
