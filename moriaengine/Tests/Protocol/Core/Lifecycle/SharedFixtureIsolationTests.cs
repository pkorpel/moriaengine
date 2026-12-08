using System;
using System.Net.Sockets;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core.Lifecycle {
	/// <summary>Owns separate pairs so deliberate fixture damage cannot contaminate the shared collection.</summary>
	public sealed class SharedFixtureIsolationTests {
		/// <summary>A real administrator connection failure makes every subsequent fixture entry point reject work.</summary>
		[Fact]
		public void FailedAdministratorSetupBlocksAllFixtureEntryPoints() {
			using var fixture = new GameServerPairWithAdminFixture();
			var servers = fixture.Servers;

			// Removing only this pair's login peer makes the next scope fail during administrator setup.
			servers.StopAuxiliary();
			var failure = Assert.Throws<SocketException>(() => fixture.Run(_ => Assert.Fail("Setup must fail before the scenario.")));
			AssertFixtureUnusable(fixture, failure);
		}

		/// <summary>Failed restoration still releases other resources, retains both errors and poisons subsequent fixture access.</summary>
		[Fact]
		public void FailedCleanupContinuesAndBlocksAllFixtureEntryPoints() {
			using var fixture = new GameServerPairWithAdminFixture();
			var servers = fixture.Servers;
			var scenarioFailure = new InvalidOperationException("deliberate scenario failure");
			var cleanupFailure = new InvalidOperationException("deliberate restoration failure");
			bool restored = false;
			string account = null;
			int mark = servers.GameOutputSnapshot().Length;

			// Reverse-order restoration encounters a failure before a separate successful cleanup callback.
			var reported = Assert.Throws<AggregateException>(() => fixture.Run(scope => {
				account = scope.NewAccount();
				scope.CreateCharacter(account, "Isolation Probe");
				scope.RegisterCleanup(() => restored = true);
				scope.RegisterCleanup(() => throw cleanupFailure);
				throw scenarioFailure;
			}));

			// Socket/account cleanup must also finish, not just the callback after the injected failure.
			Assert.True(restored);
			Assert.Contains("SESSION_ACCOUNT_CLEANED: " + account + " removed=True", servers.GameOutputSnapshot().Substring(mark));
			Assert.Same(scenarioFailure, reported.InnerExceptions[0]);
			var cleanupReport = Assert.IsType<AggregateException>(reported.InnerExceptions[1]);
			Assert.Same(cleanupFailure, Assert.Single(cleanupReport.InnerExceptions));
			AssertFixtureUnusable(fixture, cleanupReport);
		}

		/// <summary>Checks all shared-fixture entry points and verifies that each retains the first isolation error.</summary>
		private static void AssertFixtureUnusable(GameServerPairWithAdminFixture fixture, Exception cause) {
			var serversFailure = Assert.Throws<InvalidOperationException>(() => { _ = fixture.Servers; });
			var adminFailure = Assert.Throws<InvalidOperationException>(() => fixture.ConnectAdmin());
			var scenarioFailure = Assert.Throws<InvalidOperationException>(() => fixture.Run(_ => Assert.Fail("An unusable fixture must reject work.")));
			Assert.Same(cause, serversFailure.InnerException);
			Assert.Same(cause, adminFailure.InnerException);
			Assert.Same(cause, scenarioFailure.InnerException);
		}
	}
}
