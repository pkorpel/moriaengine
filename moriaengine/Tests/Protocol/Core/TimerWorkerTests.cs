using System;
using System.Text.RegularExpressions;
using System.Threading;
using Xunit;

using SteamEngine.Tests.Protocol;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>The timer thread in a running server: it keeps running through bursts of changes, slows down evenly when
	/// overloaded, and after a recompile runs the reloaded world's timers and none of the old one's. Server-side commands:
	/// scripts/Tests/TimerWorkerTests.cs. The parts that run without the thread are in Timers.TimerSchedulerTests.</summary>
	[Collection(TimerWorkerCollection.Name)]
	public class TimerWorkerTests {
		// A fresh server creates only its first account, so the tests sharing it log in to one, a character each.
		private const string Account = "timertests";
		private static readonly TimeSpan FireWait = TimeSpan.FromSeconds(15);
		private static readonly TimeSpan RecompileWait = TimeSpan.FromSeconds(240);
		private readonly GameServerPairFixture fixture;

		public TimerWorkerTests(GameServerPairFixture servers) {
			this.fixture = servers;
		}

		/// <summary>#960 - game threads can queue tens of thousands of timer changes faster than the timer thread takes them
		/// in. The change queue grows under the thread, and the thread must keep firing timers afterwards.</summary>
		[Fact]
		public void ABurstOfTimerChangesLeavesTheThreadRunning() {
			using var client = CommandPermissionTests.Connect(Account, "Burst Tester");
			// Each round arms and deletes a door's close timer 20000 times: about 20000 queued changes a round.
			for (int round = 0; round < 3; round++) {
				Ask(client, ".TestTimerBurst", "TIMER_BURST: done");
			}

			// An opened door's close timer, due in a second, closes it only if the thread still runs.
			string armed = Ask(client, ".TestTimerAfterBurst", "TIMER_ARMED:");
			Assert.Contains("open=True", armed);
			int uid = ParseInt(armed, "uid");
			try {
				string state = AskUntil(client, ".TestTimerDoorAt " + uid, "TIMER_DOOR:", "open=False", FireWait);
				Assert.True(state != null, "The door never answered:\n" + this.fixture.GameOutputSnapshot());
				Assert.Contains("found=True", state);
				Assert.Contains("open=False", state);
			} finally {
				Ask(client, ".TestTimerProbeRemove " + uid, "TIMER_PROBE: removed");
			}
			Assert.DoesNotContain("Timer thread dying", this.fixture.GameOutputSnapshot());
		}

		/// <summary>#1194 - with more due timers than the thread can run, a round of the timer thread stops after 20 ms and
		/// takes in the re-armed timers before going on. Every timer slows down evenly: one due every tenth of a second keeps
		/// firing every few tenths, not seconds apart.</summary>
		[Fact]
		public void AFrequentTimerKeepsFiringThroughAnOverload() {
			using var client = CommandPermissionTests.Connect(Account, "Flood Tester");
			// 2000 timers a second, each busy for 1 ms: twice what the thread can run. Beside them a probe due every 0.1 s
			// records its longest gap between two fires.
			string started = Ask(client, ".TestTimerFloodStart \"2000 1\"", "TIMER_FLOOD: started");
			int uid = ParseInt(started, "uid");
			string report;
			try {
				Thread.Sleep(8000); // the measuring window
				report = Ask(client, ".TestTimerFloodReport", "TIMER_FLOOD: fires=");
			} finally {
				Ask(client, ".TestTimerProbeRemove " + uid, "TIMER_PROBE: removed");
			}

			// At half speed the probe fires about every 200 ms, about 40 times in the window.
			Assert.True(ParseInt(report, "maxGapMs") < 1000, report);
			Assert.True(ParseInt(report, "fires") >= 20, report);
			Assert.DoesNotContain("Timer thread dying", this.fixture.GameOutputSnapshot());
		}

		/// <summary>A recompile saves the world and loads it again while the timer thread keeps running. #1187 - the loaded
		/// timers reach that thread, so a door opened before the recompile closes after it. #1188 - the thread drops the old
		/// world's timers, including one it holds while the recompile has globalLock.</summary>
		[Fact]
		public void ARecompileHandsTheThreadTheReloadedTimersOnly() {
			using var client = CommandPermissionTests.Connect(Account, "Recompile Tester");
			// A saved door whose close timer is due after the recompile.
			string armed = Ask(client, ".TestTimerArmSaved 20", "TIMER_SAVED:");
			Assert.Contains("open=True", armed);
			int uid = ParseInt(armed, "uid");
			try {
				// 500 timers on Globals firing every tenth of a second keep the thread busy when the recompile takes
				// globalLock. The recompile replaces Globals, so one firing for an instance that isn't current is an old-world
				// timer.
				Assert.Equal(500, ParseInt(Ask(client, ".TestStaleProbeArm 500", "STALE_ARMED:"), "count"));

				int mark = this.fixture.GameOutputSnapshot().Length;
				client.SendSpeech(".serv.recompile");
				Assert.True(this.fixture.WaitForGameOutputSince("Recompiling scripts...", mark, TimeSpan.FromSeconds(30)),
					"No recompile:\n" + this.fixture.GameOutputSnapshot().Substring(mark));

				// Commands wait while it recompiles: ask until the reloaded door has closed.
				string state = AskUntil(client, ".TestTimerDoorAt " + uid, "TIMER_DOOR:", "open=False", RecompileWait);
				Assert.True(state != null, "The server never answered after the recompile:\n" + this.fixture.GameOutputSnapshot().Substring(mark));
				Assert.Contains("found=True", state); // the door came back from the save
				Assert.Contains("open=False", state); // and its timer, loaded during the recompile, fired

				// Every probe came back from the save, the reloaded ones fired (their count restarts with the new scripts),
				// and no old one did.
				string stopped = Ask(client, ".TestStaleProbeStop 500", "STALE_STOPPED:");
				Assert.Equal(500, ParseInt(stopped, "found"));
				Assert.True(ParseInt(stopped, "fired") > 0, stopped);
				Assert.DoesNotContain("STALE_PROBE: a timer of the old world fired", this.fixture.GameOutputSnapshot().Substring(mark));
				Assert.DoesNotContain("Timer thread dying", this.fixture.GameOutputSnapshot());
			} finally {
				// The probes and the door would load the server's other tests; stopping twice is harmless.
				Ask(client, ".TestStaleProbeStop 500", "STALE_STOPPED:");
				Ask(client, ".TestTimerProbeRemove " + uid, "TIMER_PROBE: removed");
			}
		}

		private string Ask(TestGameClient client, string speech, string marker) {
			return CommandPermissionTests.Ask(this.fixture, client, speech, marker);
		}

		/// <summary>Repeats a command until its answer contains expected or the limit passes. Returns the last answer, or null
		/// if none came. Unlike Ask, a missing answer doesn't fail: the server may be busy (a recompile) for a while.</summary>
		private string AskUntil(TestGameClient client, string speech, string marker, string expected, TimeSpan limit) {
			DateTime until = DateTime.UtcNow + limit;
			string answer = null;
			while (DateTime.UtcNow < until) {
				int mark = this.fixture.GameOutputSnapshot().Length;
				client.SendSpeech(speech);
				if (this.fixture.WaitForGameOutputSince(marker, mark, TimeSpan.FromSeconds(10))) {
					string output = this.fixture.GameOutputSnapshot();
					int index = output.LastIndexOf(marker, StringComparison.Ordinal);
					int end = output.IndexOf('\n', index);
					answer = (end < 0) ? output.Substring(index) : output.Substring(index, end - index);
					if (answer.Contains(expected)) {
						return answer;
					}
				}
				Thread.Sleep(500);
			}
			return answer;
		}

		/// <summary>The non-negative number after "name=" in an answer; fails the test if there's none.</summary>
		private static int ParseInt(string answer, string name) {
			Match match = Regex.Match(answer, @"\b" + name + @"=(\d+)");
			Assert.True(match.Success, "No " + name + " in: " + answer);
			return int.Parse(match.Groups[1].Value);
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public class TimerWorkerCollection : ICollectionFixture<GameServerPairFixture> {
		public const string Name = "TimerWorker";
	}
}
