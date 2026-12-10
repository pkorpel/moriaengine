using System;
using System.Text.RegularExpressions;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Exercises command authority and coordinate parsing through real player speech.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class CommandTests : ProtocolTest {
		public CommandTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Commands respect disposable accounts' maximum privilege and the harness-only test gate.</summary>
		[Fact]
		public void CommandAuthorityFollowsMaximumPlevel() {
			string account = this.Scope.NewAccount();
			var player = this.Scope.CreateCharacter(account, "Permission Player");
			this.Scope.RegisterCleanup(() =>
				Assert.Contains("True", this.Scope.Ask(this.Scope.Admin, ".TestPermissionCleanup", "PERMISSION_CLEANED:")));
			Assert.Contains("True", this.Scope.Ask(this.Scope.Admin, ".TestPermissionBegin " + this.Scope.Uid(player), "PERMISSION_BEGIN:"));
			this.Scope.Ask(player, ".TestPermissionMe", "PERMISSION_ME:");

			// A player can open the real player dialog but cannot mutate protected properties.
			player.SendSpeech(".explevel");
			player.ReadGumpDialog(TimeSpan.FromSeconds(30));
			this.TryProtectedWrites(player);
			Assert.Contains("level=0 rank=Novice name=Permission Player plevel=1 exp=0", this.Report());

			// The more capable parser below GM must still reject the same writes.
			this.SetPlevel(3);
			this.TryProtectedWrites(player);
			Assert.Contains("level=0 rank=Novice name=Permission Player plevel=3 exp=0", this.Report());

			// The GM boundary permits ordinary administrative properties.
			this.SetPlevel(4);
			player.SendSpeech(".level 7");
			this.Fence(player);
			Assert.Contains("level=7", this.Report());
			this.Scope.Ask(this.Scope.Admin, ".TestPermissionCurrentPlevel 1", "PERMISSION_CURRENT: 1");
			player.SendSpeech(".level 8");
			this.Fence(player);
			Assert.Contains("level=8", this.Report());
			// Deleting the connected account reaches the admin-only guard without destroying it.
			int mark = this.Servers.GameOutputSnapshot().Length;
			player.SendSpeech(".show Account.Delete");
			this.Fence(player);
			Assert.Contains("No permission", this.Servers.GameOutputSnapshot().Substring(mark));
			this.SetPlevel(5);
			mark = this.Servers.GameOutputSnapshot().Length;
			player.SendSpeech(".show Account.Delete");
			this.Fence(player);
			Assert.Contains("Cannot delete a connected account", this.Servers.GameOutputSnapshot().Substring(mark));

			// The test-only command bypass closes without changing the permanent admin's authority.
			this.SetPlevel(1);
			this.Scope.Ask(player, ".TestPermissionProbe", "PERMISSION_PROBE: Permission Player");
			this.Scope.Ask(this.Scope.Admin, ".TestPermissionCloseTestCommands", "PERMISSION_CLOSED:");
			mark = this.Servers.GameOutputSnapshot().Length;
			player.SendSpeech(".TestPermissionProbe");
			player.SendSpeech(".TestPromoteToGM");
			// Wait for the second denied command, not an unrelated response on another connection.
			Assert.True(this.Servers.WaitForGameOutputSince("'" + account + "' commands 'TestPromoteToGM'. ERR",
				mark, TimeSpan.FromSeconds(30)));
			Assert.DoesNotContain("PERMISSION_PROBE: Permission Player", this.Servers.GameOutputSnapshot().Substring(mark));
			Assert.Contains("plevel=1", this.Report());
		}

		/// <summary>The real admin's .go accepts coordinate formats and preserves the omitted plane.</summary>
		[Fact]
		public void GoCommandTakesZAndPlane() {
			var admin = this.Scope.Admin;
			string original = this.Scope.Ask(admin, ".TestCommandPosition", "COMMAND_POSITION:");
			var position = Regex.Match(original, @"x=(-?\d+) y=(-?\d+) z=(-?\d+) m=(\d+)");
			Assert.True(position.Success, original);
			string coordinates = string.Join(" ", position.Groups[1].Value, position.Groups[2].Value,
				position.Groups[3].Value, position.Groups[4].Value);
			this.Scope.RegisterCleanup(() => Assert.Equal(original,
				this.Scope.Ask(admin, $".TestRestoreCommandPosition \"{coordinates}\"", "COMMAND_POSITION:")));

			string first = this.GoAndReport(".go 1,1,1,10");
			Assert.Contains("x=1 y=1 ", first);
			Assert.Contains(" m=10", first);
			Assert.Contains("x=19 y=1196 z=-10 m=2", this.GoAndReport(".go 19 1196 -10 2"));
			Assert.DoesNotContain("z=-10", this.GoAndReport(".go 1 1 2"));
			Assert.Contains("x=19 y=1196 z=-10 m=2", this.GoAndReport(".go 19 1196 -10"));
			Assert.Contains("x=2771 y=2761", this.GoAndReport(".go 2771,2761,0,0"));
			string three = this.GoAndReport(".go 2772 2761 0");
			Assert.Contains("x=2772 y=2761", three);
			Assert.Contains("m=0", three);
			// This site has a floor at 45 above street level, making the Z argument observable.
			Assert.DoesNotContain("z=45", this.GoAndReport(".go 2946 1229"));
			Assert.Contains("x=2946 y=1229 z=45 m=0", this.GoAndReport(".go 2946 1229 45"));
			Assert.Contains("m=10", this.GoAndReport(".go 5331 2745 10 10"));
			string two = this.GoAndReport(".go 5332 2745");
			Assert.Contains("x=5332 y=2745", two);
			Assert.Contains("m=10", two);
		}

		/// <summary>Sends property writes followed by an ordered command fence.</summary>
		private void TryProtectedWrites(TestGameClient player) {
			foreach (string command in new[] { ".level 200", ".skillrank 3", ".experience 99999",
				".name \"Cheater\"", ".set_Level 200", ".plevel 7" }) {
				player.SendSpeech(command);
			}
			this.Fence(player);
		}

		private void Fence(TestGameClient player) =>
			this.Scope.Ask(player, ".TestPermissionProbe", "PERMISSION_PROBE:");

		private void SetPlevel(int level) =>
			this.Scope.Ask(this.Scope.Admin, ".TestPermissionPlevel " + level, "PERMISSION_PLEVEL: " + level);

		private string Report() =>
			this.Scope.Ask(this.Scope.Admin, ".TestPermissionReport", "PERMISSION_REPORT:");

		/// <summary>Runs a real go command and reads the resulting position on the same connection.</summary>
		private string GoAndReport(string command) {
			this.Scope.Admin.SendSpeech(command);
			return this.Scope.Ask(this.Scope.Admin, ".TestCommandPosition", "COMMAND_POSITION:");
		}
	}

	/// <summary>Isolates setup-command denials from the shared world if authorization regresses.</summary>
	[Collection(CommandSetupPermissionCollection.Name)]
	public class CommandSetupPermissionTests : ProtocolTest {
		public CommandSetupPermissionTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>
		/// Every world setup command and every way to shut the server down rejects a GM below the administrator boundary,
		/// a shutdown also when nested in another command: authorization checks more than the first word.
		/// </summary>
		[Fact]
		public void SetupsAndShutdownsRequireAdministrator() {
			string account = this.Scope.NewAccount();
			var player = this.Scope.CreateCharacter(account, "Setup Permission Player");
			this.Scope.RegisterCleanup(() =>
				Assert.Contains("True", this.Scope.Ask(this.Scope.Admin, ".TestPermissionCleanup", "PERMISSION_CLEANED:")));
			Assert.Contains("True", this.Scope.Ask(this.Scope.Admin, ".TestPermissionBegin " + this.Scope.Uid(player), "PERMISSION_BEGIN:"));
			this.Scope.Ask(player, ".TestPermissionMe", "PERMISSION_ME:");
			this.Scope.Ask(this.Scope.Admin, ".TestPermissionPlevel 4", "PERMISSION_PLEVEL: 4");

			// A dedicated pair confines any setup or shutdown that unexpectedly gets through authorization.
			string[] setups = { "SetupWorld", "SetupHouses", "SetupTowns", "SetupDungeonEntrances",
				"SetupExpertQuest", "SetupMasterQuest", "SetupGrandmasterQuest" };
			string[] shutdowns = { "exitnosave", "serv.exitnosave", "show exitnosave", "exit", "serv.exit" };
			int mark = this.Servers.GameOutputSnapshot().Length;
			foreach (string command in setups) {
				player.SendSpeech("." + command);
			}
			foreach (string command in shutdowns) {
				player.SendSpeech("." + command);
			}
			this.Scope.Ask(player, ".TestPermissionProbe", "PERMISSION_PROBE:");
			string output = this.Servers.GameOutputSnapshot().Substring(mark);
			foreach (string command in setups) {
				Assert.Contains("'" + account + "' commands '" + command +
					"'. ERR: No permission to run that command", output);
			}

			// The fence answered after all of them, so the server is up, and none of them began a save or an exit.
			// A nested shutdown is refused inside the outer call, so its error is that call's exception.
			foreach (string command in shutdowns) {
				string refusal = command.Contains('.') || command.Contains(' ') ? "'. ERR: " : "'. ERR: No permission to run that command";
				Assert.Contains("'" + account + "' commands '" + command + refusal, output);
			}
			Assert.DoesNotContain("Exiting without saving", output);
			Assert.DoesNotContain("Saving world data", output);
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public class CommandSetupPermissionCollection : ICollectionFixture<GameServerPairWithAdminFixture> {
		public const string Name = "CommandSetupPermission";
	}
}
