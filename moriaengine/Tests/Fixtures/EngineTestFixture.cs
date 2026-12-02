using System;
using System.IO;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>
	/// Runs engine tests in a temporary working directory so relative paths do not use a local shard's files.
	/// The directory starts without a steamengine.ini, so Globals uses default settings if first initialized here.
	/// </summary>
	public sealed class EngineTestFixture : IDisposable {
		private readonly string originalDirectory = Environment.CurrentDirectory;

		public string TempDir { get; }

		public EngineTestFixture() {
			this.TempDir = Path.Combine(Path.GetTempPath(), "steamengine-tests-" + Guid.NewGuid());
			Directory.CreateDirectory(this.TempDir);
			Environment.CurrentDirectory = this.TempDir;
		}

		public void Dispose() {
			Environment.CurrentDirectory = this.originalDirectory;
			try {
				Directory.Delete(this.TempDir, true);
			} catch (IOException) {
				// best-effort cleanup; not worth failing a test run over
			} catch (UnauthorizedAccessException) {
			}
		}
	}
}
