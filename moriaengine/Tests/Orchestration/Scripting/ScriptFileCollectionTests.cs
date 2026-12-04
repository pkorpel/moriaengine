using System;
using System.IO;
using SteamEngine.Orchestration;
using Xunit;

namespace SteamEngine.Tests.Orchestration.Scripting {
	public sealed class ScriptFileCollectionTests {
		[Fact]
		public void ChangesRemainUncommittedUntilApplied() {
			string directory = CreateTemporaryDirectory();
			try {
				string script = Path.Combine(directory, "one.scp");
				File.WriteAllText(script, "[function one]\nreturn 1\n");
				var files = new ScriptFileCollection(directory, ".scp");

				var added = files.GetChanges();
				Assert.Single(added.Added);
				Assert.Empty(added.Changed);
				Assert.Empty(added.Deleted);
				Assert.Single(files.GetChanges().Added);
				files.Commit(added.Added, added.Deleted);
				Assert.False(files.GetChanges().HasChanges);

				File.WriteAllText(script, "[function one]\nreturn 123456\n");
				var changed = files.GetChanges();
				Assert.Single(changed.Changed);
				Assert.Single(files.GetChanges().Changed);
				files.Commit(changed.Changed, changed.Deleted);
				Assert.False(files.GetChanges().HasChanges);

				File.Delete(script);
				var deleted = files.GetChanges();
				Assert.Equal(Path.GetFullPath(script), Assert.Single(deleted.Deleted));
				Assert.Single(files.GetChanges().Deleted);
				files.Commit([], deleted.Deleted);
				Assert.False(files.GetChanges().HasChanges);
			} finally {
				Directory.Delete(directory, recursive: true);
			}
		}

		private static string CreateTemporaryDirectory() {
			string path = Path.Combine(Path.GetTempPath(), "moria-script-files-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(path);
			return path;
		}
	}
}
