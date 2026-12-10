using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Protocol.Skills {
	/// <summary>Checks that real Tracking, Summon Creature and Polymorph menus retain their gameplay content.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class MenuGameplayTests : ProtocolTest {
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

		public MenuGameplayTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Follows real Tracking, Summon and Polymorph selections through their gameplay menus.</summary>
		[Fact]
		public void TrackingSummonAndPolymorphKeepTheirGameplayChoices() {
			string account = this.Scope.NewAccount();
			TestGameClient player = this.Scope.CreateCharacter(account, "Menu Gameplay Player");
			uint uid = this.Scope.Uid(player);
			this.Scope.RegisterCleanup(() => Assert.EndsWith(": True", this.Scope.Ask(this.Scope.Admin,
				".TestMenuGameplayCleanup " + uid, "MENU_GAMEPLAY_CLEANUP: uid=" + uid)));

			// GM status bypasses Tracking range/target limits and Magery's mana, reagent, light,
			// fizzle/hunger and cast-time gates; this test focuses on the menu choices themselves.
			this.Scope.Ask(player, ".TestPromoteToGM", "PROMOTE_TO_GM:");
			string setup = this.Scope.Ask(player, ".TestMenuGameplaySetup", "MENU_GAMEPLAY_SETUP:");
			string npcName = Regex.Match(setup, @"npc=(.*?) daemon=").Groups[1].Value;
			Assert.NotEmpty(npcName);

			// Track the owned animal via the actual skill dialog and verify its plugin target.
			this.SetMenuStyle(player, 1);
			// Cancelling the real Tracking category menu aborts the active skill.
			player.SendSpeech(".TestMenuGameplayTrack");
			var cancelled = player.ReadItemMenu(Wait);
			player.SendItemMenuChoice(cancelled.MenuUid, 0);
			ExpectMessage(player, "Tracking aborted");
			var names = this.TrackingNames(player);
			int row = names.Rows.FindIndex(entry => entry.Text == npcName);
			Assert.True(row >= 0, "The owned target must appear in the Tracking menu.");
			Assert.All(names.Rows, entry => Assert.NotEqual(0, entry.Model));
			player.SendItemMenuChoice(names.MenuUid, row + 1);
			this.WaitForReport(player, line =>
				line.Contains("tracking=True", StringComparison.Ordinal) &&
				line.Contains("target=" + npcName, StringComparison.Ordinal));

			// Summon offers its real pictured creature rows.
			this.Scope.Ask(player, ".TestMenuGameplayAbort", "MENU_GAMEPLAY_ABORTED:");
			this.SetMenuStyle(player, 1);
			player.SendSpeech(".TestMenuGameplaySummon");
			var summon = player.ReadItemMenu(Wait);
			Assert.Equal("What do you want to summon ?", summon.Header);
			Assert.Equal(7, summon.Rows.Count);
			Assert.Contains(summon.Rows, choice => choice.Text == "Black Bear");
			Assert.All(summon.Rows, choice => Assert.NotEqual(0, choice.Model));
			player.SendItemMenuChoice(summon.MenuUid, 0);
			this.Scope.Ask(player, ".TestMenuGameplayAbort", "MENU_GAMEPLAY_ABORTED:");

			// A Polymorph selection resolves to the corresponding actual character model.
			this.SetMenuStyle(player, 0);
			player.SendSpeech(".TestMenuGameplayPolymorph");
			var polymorph = player.ReadGumpDialogWithStrings(Wait);
			Assert.Contains("Daemon", polymorph.Strings);
			Assert.Matches(@"\bbutton\s+\d+\s+\d+\s+\d+\s+\d+\s+1\s+0\s+6\b", polymorph.LayoutText);
			player.SendGumpResponse(polymorph.GumpUid, 6);
			string daemon = Regex.Match(setup, @"daemon=(\d+)").Groups[1].Value;
			Assert.NotEmpty(daemon);
			this.WaitForReport(player, line =>
				line.Contains("polymorphed=True", StringComparison.Ordinal) &&
				line.Contains("model=" + daemon, StringComparison.Ordinal));
		}

		/// <summary>Cycles the player's menu style until it reaches the requested adapter.</summary>
		private void SetMenuStyle(TestGameClient player, int expected) {
			string report = this.Report(player);
			int style = int.Parse(Regex.Match(report, @"style=(\d+)").Groups[1].Value,
				System.Globalization.CultureInfo.InvariantCulture);
			Assert.InRange(style, 0, 2);
			// The three menu styles cycle in a fixed order, so at most two transitions are needed.
			int transitions = (expected - style + 3) % 3;
			for (int index = 0; index < transitions; index++) {
				player.SendSpeech(".menustyle");
			}
			Assert.Equal(expected, int.Parse(Regex.Match(this.Report(player), @"style=(\d+)").Groups[1].Value,
				System.Globalization.CultureInfo.InvariantCulture));
		}

		/// <summary>Seeks animals through the real picture menu, retrying a failed skill roll.</summary>
		private (int MenuUid, string Header, System.Collections.Generic.List<(int Model, int Color, string Text)> Rows)
				TrackingNames(TestGameClient player) {
			// A failed skill roll does not produce a target menu; retry within a fixed bound.
			for (int attempt = 0; attempt < 5; attempt++) {
				player.SendSpeech(".TestMenuGameplayTrack");
				var categories = player.ReadItemMenu(Wait);
				Assert.Equal("Tracking", categories.Header);
				Assert.Equal(new[] { "Animals", "Monsters", "Humans", "Players", "Anything that moves" },
					categories.Rows.Select(entry => entry.Text));
				Assert.Equal(new[] { 0x2120, 0x20df, 0x2106, 0x20cd, 0x2100 },
					categories.Rows.Select(entry => entry.Model));
				player.SendItemMenuChoice(categories.MenuUid, 1);
				try {
					return player.ReadItemMenu(TimeSpan.FromSeconds(4));
				} catch (TimeoutException) when (attempt < 4) {
					// Tracking's skill roll can fail without opening the second menu.
				}
			}
			throw new InvalidOperationException("Tracking never opened its target menu.");
		}

		/// <summary>Polls gameplay state until the requested effect appears or the deadline expires.</summary>
		private string WaitForReport(TestGameClient player, Func<string, bool> predicate) {
			DateTime deadline = DateTime.UtcNow + Wait;
			string report;
			// Effects may be scheduled after the selection packet has been handled.
			do {
				report = this.Report(player);
				if (predicate(report)) {
					return report;
				}
				Thread.Sleep(100);
			} while (DateTime.UtcNow < deadline);
			Assert.Fail("Gameplay state did not reach the expected result. Last report: " + report);
			return report;
		}

		/// <summary>Waits for the tracking abort message, skipping unrelated client messages.</summary>
		private static void ExpectMessage(TestGameClient player, string expected) {
			DateTime deadline = DateTime.UtcNow + Wait;
			// The message is the observable effect of the real cancellation callback.
			while (DateTime.UtcNow < deadline) {
				if (player.ReadSystemMessage(deadline - DateTime.UtcNow) == expected) {
					return;
				}
			}
			Assert.Fail("Expected message: " + expected);
		}

		private string Report(TestGameClient player) =>
			this.Scope.Ask(player, ".TestMenuGameplayReport", "MENU_GAMEPLAY_REPORT:");
	}
}
