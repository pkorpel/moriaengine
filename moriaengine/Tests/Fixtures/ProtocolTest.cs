using System;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>Gives each xUnit test its own sessions and cleanup while its collection owns the server pair.</summary>
	public abstract class ProtocolTest : IDisposable {
		private protected GameTestScope Scope { get; }
		private protected GameServerPairFixture Servers { get; }

		/// <summary>Creates the per-test context against the collection's existing server pair.</summary>
		protected ProtocolTest(GameServerPairWithAdminFixture fixture) {
			this.Servers = fixture.Servers;
			this.Scope = fixture.CreateScope();
		}

		/// <summary>Releases this test's owned resources when xUnit disposes the test instance.</summary>
		public void Dispose() => this.Scope.Dispose();
	}
}
