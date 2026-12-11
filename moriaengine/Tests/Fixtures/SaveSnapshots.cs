using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SteamEngine.Tests.Fixtures {
	/// <summary>Remembers existing save snapshots so teardown removes only the ones the owned test run made.</summary>
	/// <remarks>
	/// Every save adds a timestamped snapshot under <c>saves/&lt;date&gt;/&lt;time&gt;</c>. Record the baseline after a
	/// pair's boot cleared stale snapshots, then remove new snapshots only after its save writers have stopped.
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

		/// <summary>Runs a test across one restart, retaining its snapshots until the final pair stops.</summary>
		internal static void AcrossRestart(Action<GameServerPairFixture> beforeRestart, Action<GameServerPairFixture> afterRestart) {
			SaveSnapshots snapshots;
			using (var first = new GameServerPairFixture()) {
				snapshots = Record(first);
				// If setup or an assertion fails, there is no second boot to consume these snapshots.
				bool preserveForRestart = false;
				first.RegisterAfterShutdownCleanup(() => {
					if (!preserveForRestart) {
						snapshots.RemoveCreated();
					}
				});
				beforeRestart(first);
				preserveForRestart = true;
			}

			// Register cleanup even for a restart that fails partway through boot.
			using var second = GameServerPairFixture.BootPreservingSaves(snapshots.RemoveCreated);
			afterRestart(second);
		}

		/// <summary>Deletes snapshots absent from the record, then date folders they leave empty. Stop the servers first.</summary>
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
