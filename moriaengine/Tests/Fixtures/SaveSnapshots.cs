using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>Remembers the save snapshots that existed before a lifecycle test, so teardown removes only the ones it made.</summary>
	/// <remarks>
	/// A lifecycle test saves, restarts or recompiles its own servers, and every save adds a timestamped snapshot under
	/// <c>saves/&lt;date&gt;/&lt;time&gt;</c>. Record the baseline while the test's first pair runs, after its boot cleared
	/// stale snapshots, and remove the new ones after the test's last pair has stopped.
	/// </remarks>
	internal sealed class SaveSnapshots {
		private readonly string saves;
		private readonly HashSet<string> snapshots;
		private readonly HashSet<string> dates;

		/// <summary>Records the existing snapshots and date directories under <paramref name="saves"/>.</summary>
		private SaveSnapshots(string saves) {
			this.saves = saves;
			this.snapshots = SnapshotDirectories(saves).ToHashSet(StringComparer.Ordinal);
			this.dates = Directory.GetDirectories(saves).ToHashSet(StringComparer.Ordinal);
		}

		/// <summary>Records the snapshots and date folders the running pair's save root holds now.</summary>
		internal static SaveSnapshots Record(GameServerPairFixture servers) => new(Path.Combine(servers.RepoRoot, "saves"));

		/// <summary>Deletes the snapshots absent from the record, then the date folders they leave empty. Stop the servers first.</summary>
		internal void RemoveCreated() {
			foreach (string snapshot in SnapshotDirectories(this.saves).Except(this.snapshots).ToArray()) {
				Directory.Delete(snapshot, recursive: true);
			}
			// A date folder that existed before keeps its place even when empty, as it did before the test.
			foreach (string date in Directory.GetDirectories(this.saves).Except(this.dates).ToArray()) {
				if (!Directory.EnumerateFileSystemEntries(date).Any()) {
					Directory.Delete(date);
				}
			}
		}

		/// <summary>Enumerates timestamped snapshots inside the save root's date folders, not the date folders themselves.</summary>
		private static IEnumerable<string> SnapshotDirectories(string saves) =>
			Directory.GetDirectories(saves).SelectMany(Directory.GetDirectories);
	}
}
