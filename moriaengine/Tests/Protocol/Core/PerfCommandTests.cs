using System;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>#1179 - the GM perf commands drive the process-wide counters in a live server: .perfon counts what holds the
	/// global lock (here a speech packet) and the waits for it, .perfoff stops counting and keeps the counts, .perfreset clears
	/// them. The counters' own on/off/reset semantics are covered in the fast tier (PerfCountersTests). Server side:
	/// scripts/Basic/administration/PerfCommands.cs.</summary>
	[Collection(GameServerPairCollection.Name)]
	public class PerfCommandTests : ProtocolTest {
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

		public PerfCommandTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
		}

		/// <summary>Each command reaches the counters with real admin authority, and a live packet and lock wait get counted.</summary>
		[Fact]
		public void PerfCommandsDriveLiveCounters() {
			this.OwnPerfCounters();
			var admin = this.Scope.Admin;

			// Off first, so the .perfon packet itself starts uncounted whatever the server booted with. A packet handled while on is
			// counted before the next packet's .perf runs: AsyncCore records it inside the lock.
			this.Scope.Ask(admin, ".perfoff", "PERF: counters off");
			this.Scope.Ask(admin, ".perfon", "PERF: counters on");
			admin.SendSpeech("hello there");
			string on = this.Report();
			Assert.StartsWith("PERF: perfCounters on", on);
			Assert.Contains("TalkRequestInPacket: n=", on);
			Assert.Contains("lockWait n=", on);

			// Off stops counting and keeps what was counted readable.
			this.Scope.Ask(admin, ".perfoff", "PERF: counters off");
			string off = this.Report();
			Assert.StartsWith("PERF: perfCounters off", off);
			Assert.Contains("TalkRequestInPacket: n=", off);

			// Reset clears the counts.
			this.Scope.Ask(admin, ".perfreset", "PERF: counters reset");
			string reset = this.Report();
			Assert.DoesNotContain("InPacket: n=", reset);
			Assert.DoesNotContain("lockWait", reset);
		}

		/// <summary>Records whether the counters were on and registers their restoration before this test changes them. Counts
		/// from before the test can't come back: .perfon always opens a fresh window, so an "on" state restores with new counts.</summary>
		private void OwnPerfCounters() {
			bool wasOn = this.Report().StartsWith("PERF: perfCounters on", StringComparison.Ordinal);
			this.Scope.RegisterCleanup(() => {
				if (wasOn) {
					this.Scope.Ask(this.Scope.Admin, ".perfon", "PERF: counters on");
				} else {
					this.Scope.Ask(this.Scope.Admin, ".perfoff", "PERF: counters off");
					this.Scope.Ask(this.Scope.Admin, ".perfreset", "PERF: counters reset");
				}

				// Verify the restored state, so a failure marks the shared fixture unusable.
				string restored = this.Report();
				Assert.StartsWith(wasOn ? "PERF: perfCounters on" : "PERF: perfCounters off", restored);
				if (!wasOn) {
					Assert.DoesNotContain("InPacket: n=", restored);
					Assert.DoesNotContain("lockWait", restored);
				}
			});
		}

		/// <summary>.perf's report as the server logs it, from its first line to the command's end marker.</summary>
		private string Report() {
			int mark = this.Servers.GameOutputSnapshot().Length;
			this.Scope.Admin.SendSpeech(".perf");
			Assert.True(this.Servers.WaitForGameOutputSince("commands 'perf'", mark, Wait), "No end of .perf");
			string output = this.Servers.GameOutputSnapshot();
			int start = output.IndexOf("PERF: perfCounters", mark, StringComparison.Ordinal);
			Assert.True(start >= 0, "No report after .perf:" + Environment.NewLine + output.Substring(mark));
			int end = output.IndexOf("commands 'perf'", start, StringComparison.Ordinal);
			return output.Substring(start, end - start);
		}
	}
}
