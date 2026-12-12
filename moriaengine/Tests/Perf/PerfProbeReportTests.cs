using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Xunit;

using SteamEngine.Tests.Protocol;

namespace SteamEngine.Tests.Perf {
	/// <summary>#1220 - the perf harness report's longest GC pause: a forced blocking gen2 after .TestPerf start shows up as a
	/// full blocking GC with a pause above 0. Owns its server pair, so the probe's thread and timer end with it. Server side:
	/// scripts/Tests/PerfProbe.cs. Run it with scripts/test-perf.sh PerfProbeReportTests.</summary>
	[Collection(PerfCollection.Name)]
	public class PerfProbeReportTests {
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

		/// <summary>Starts a measuring window, forces a blocking gen2 and reads the report: it counts the GC as full blocking and
		/// measures a pause above 0.</summary>
		[PerfFact]
		public void ReportSamplesTheLongestGcPause() {
			using (var fixture = new GameServerPairFixture())
			using (var client = TestCommands.Connect("perfprobe", "Perf Prober")) {
				TestCommands.Ask(fixture, client, ".TestPerf \"start\"", "PERF_PROBE: start ok");
				TestCommands.Ask(fixture, client, ".TestPerf \"gc\"", "PERF_PROBE: gc ok");
				string report = ProbeLine(fixture, client, "report gctest");

				Assert.Matches(@"\btimers=\d+\b", report);
				Match m = Regex.Match(report, @"gcMaxPauseMs=([0-9.]+) \(([^)]*)\) gcSampled=([0-9]+) background=[0-9]+ fullBlocking=([0-9]+)");
				Assert.True(m.Success, "no GC pause sampling in: " + report);
				Assert.True(int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) >= 1, "the forced gen2 wasn't counted: " + report);
				Assert.True(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) > 0, "no pause measured: " + report);
			}
		}

		/// <summary>Sends a .TestPerf mode and returns its whole report line: the probe ends every line with " |", which is
		/// waited for so a line still being written isn't cut short.</summary>
		private static string ProbeLine(GameServerPairFixture fixture, TestGameClient client, string args) {
			string marker = "PERF_PROBE: " + args.Split(' ')[0] + " ";
			int mark = fixture.GameOutputSnapshot().Length;
			client.SendSpeech(".TestPerf \"" + args + "\"");
			Assert.True(fixture.WaitForGameOutputSince(marker, mark, Wait), "No '" + marker + "' after " + args);
			int start = fixture.GameOutputSnapshot().IndexOf(marker, mark, StringComparison.Ordinal);
			Assert.True(fixture.WaitForGameOutputSince(" |", start, Wait), "No end of the '" + marker + "' line");
			string output = fixture.GameOutputSnapshot();
			return output.Substring(start, output.IndexOf(" |", start, StringComparison.Ordinal) - start);
		}
	}
}
