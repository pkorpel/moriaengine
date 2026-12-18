using System;
using System.Text.RegularExpressions;
using System.Threading;
using Xunit;

namespace SteamEngine.Tests.Protocol {
	/// <summary>#962 - Begging, Spirit Speak, Herding, and a fire from kindling.</summary>
	[Collection(SmallSkillCollection.Name)]
	public class SmallSkillTests {
		private const int Begging = 6, SpiritSpeak = 32;
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
		private readonly GameServerPairFixture fixture;

		public SmallSkillTests(GameServerPairFixture servers) {
			this.fixture = servers;
		}

		private string Ask(TestGameClient client, string speech, string marker, TimeSpan? timeout = null) {
			return TestCommands.Ask(this.fixture, client, speech, marker, timeout);
		}

		private static void Expect(TestGameClient client, params string[] patterns) {
			DateTime deadline = DateTime.UtcNow + Wait;
			foreach (string pattern in patterns) {
				string seen = "";
				try {
					string message;
					while (!Regex.IsMatch(message = client.ReadSystemMessage(deadline - DateTime.UtcNow), pattern)) {
						seen += message + " | ";
					}
				} catch (TimeoutException) {
					throw new TimeoutException("No '" + pattern + "', only: " + seen);
				}
			}
		}

		/// <summary>Asks for the sheep's report until the herding roll has given it a goal, failing after <see cref="Wait"/>.</summary>
		private void PollUntilHerded(TestGameClient client, uint sheep) {
			DateTime deadline = DateTime.UtcNow + Wait;
			while (true) {
				TimeSpan remaining = deadline - DateTime.UtcNow;
				Assert.True(remaining > TimeSpan.Zero, "The sheep was never herded.");
				// Bound each fenced server report by the same overall deadline.
				string report = this.Ask(client, ".TestSmallReport " + sheep, "SMALL_REPORT:", remaining);
				Assert.True(DateTime.UtcNow <= deadline, "The sheep's herding report arrived after the deadline: " + report);
				Match hasGoal = Regex.Match(report, @"hasGoal=(True|False)");
				Assert.True(hasGoal.Success, "Malformed sheep report: " + report);
				// An explicit true state proves the herding action set a goal.
				if (hasGoal.Groups[1].Value == "True") {
					return;
				}
				Thread.Sleep(250);
			}
		}

		private static uint Uid(string line) {
			return uint.Parse(Regex.Match(line, @"#(\d+)").Groups[1].Value);
		}

		[Fact]
		public void EachDoesItsLittle() {
			using var client = TestCommands.Connect("smalltest", "Small Tester");
			Match spot = Regex.Match(this.Ask(client, ".TestSmallPrepare", "SMALL_PREPARED:"), @"x=(\d+) y=(\d+) z=(-?\d+)");
			uint sheep = Uid(this.Ask(client, ".TestSmallThing \"c_a_jackrabbit\"", "SMALL_THING:"));

			client.SendSkillUse(Begging);
			client.SendTargetUid(sheep);
			Expect(client, "U koho chces zebrat", "You grovel at Test Sheep's feet");

			client.SendSkillUse(SpiritSpeak);
			Thread.Sleep(3000);
			Assert.Contains("spirits=True", this.Ask(client, ".TestSmallReport " + sheep, "SMALL_REPORT:"));

			uint crook = Uid(this.Ask(client, ".TestSmallCrook", "SMALL_CROOK:"));
			client.SendDoubleClick(crook);
			Expect(client, "What would you like to herd");
			client.SendTargetUid(sheep);
			Expect(client, "Where do you want them to go");
			//a spot the sheep has to walk to: on arrival its AI clears the goal again
			client.SendTargetGround(int.Parse(spot.Groups[1].Value) + 7, int.Parse(spot.Groups[2].Value), int.Parse(spot.Groups[3].Value));
			this.PollUntilHerded(client, sheep);

			uint kindling = Uid(this.Ask(client, ".TestSmallThing \"i_kindling\"", "SMALL_THING:"));
			client.SendDoubleClick(kindling);
			Thread.Sleep(500);
			Assert.Contains("True", this.Ask(client, ".TestSmallFire", "SMALL_FIRE:"));
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public class SmallSkillCollection : ICollectionFixture<GameServerPairFixture> {
		public const string Name = "SmallSkills";
	}
}
