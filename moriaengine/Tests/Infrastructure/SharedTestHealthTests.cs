using System;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Infrastructure {
	public sealed class SharedTestHealthTests {
		/// <summary>Ordinary scenario failures do not poison a healthy fixture unless restoration failed.</summary>
		[Fact]
		public void SuccessfulCleanupAllowsFurtherWork() {
			var health = new SharedTestHealth();
			var failure = new InvalidOperationException("scenario");
			Assert.Throws<InvalidOperationException>(() => TestCleanup.Run(() => throw failure, health.Check));
			health.Check();
		}

		/// <summary>Cleanup failure blocks later work and keeps the original isolation failure.</summary>
		[Fact]
		public void IsolationFailureBlocksSubsequentWork() {
			var health = new SharedTestHealth();
			var failure = new InvalidOperationException("cleanup");
			health.Fail(failure);
			health.Fail(new InvalidOperationException("later failure"));
			var reported = Assert.Throws<InvalidOperationException>(health.Check);
			Assert.Same(failure, reported.InnerException);
		}
	}
}
