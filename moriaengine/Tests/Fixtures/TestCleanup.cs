using System;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>Runs owned teardown without losing a failure from the operation it follows.</summary>
	internal static class TestCleanup {
		/// <summary>Always runs cleanup and reports both errors if the operation and cleanup fail.</summary>
		internal static void Run(Action operation, Action cleanup) {
			Exception failure = null;
			try {
				operation();
			} catch (Exception error) {
				// Retain the operation error while finally performs its owned teardown.
				failure = error;
				throw;
			} finally {
				try {
					cleanup();
				} catch (Exception cleanupError) when (failure != null) {
					// Neither error may replace the other in the test report.
					throw new AggregateException("The operation and its cleanup both failed.", failure, cleanupError);
				}
			}
		}
	}
}
