/*
	This program is free software; you can redistribute it and/or modify
	it under the terms of the GNU General Public License as published by
	the Free Software Foundation; either version 2 of the License, or
	(at your option) any later version.

	This program is distributed in the hope that it will be useful,
	but WITHOUT ANY WARRANTY; without even the implied warranty of
	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
	GNU General Public License for more details.

	You should have received a copy of the GNU General Public License
	along with this program; if not, write to the Free Software
	Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA  02111-1307  USA
	Or visit http://www.gnu.org/copyleft/gpl.html
*/

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace SteamEngine.Scripting {
	public interface IUnloadable {
		void Unload();
		bool IsUnloaded { get; }
	}

	internal class CompiledScriptFileCollection : ScriptFileCollection {
		internal Assembly assembly;
		internal CompiledScriptFileCollection(string dirPath, string extension)
			: base(dirPath, extension) {
		}
	}

	/// <summary>
	/// The inventory of script files of some extensions below one directory, with the stamp (attributes, write time,
	/// length) each had when it was last loaded. Finding changes doesn't change the inventory; only
	/// <see cref="Commit"/> does, once the caller has loaded the files.
	/// </summary>
	internal class ScriptFileCollection {
		private readonly Dictionary<string, ScriptFileSnapshot> scriptFiles = new Dictionary<string, ScriptFileSnapshot>(StringComparer.Ordinal);
		private readonly List<string> extensions = new List<string>();
		private readonly DirectoryInfo mainDir;
		private readonly List<string> avoided = new List<string>();

		internal ScriptFileCollection(string dirPath, string extension) {
			this.mainDir = new DirectoryInfo(dirPath);
			this.extensions.Add(extension);
		}

		internal void AddExtension(string extension) {
			this.extensions.Add(extension);
		}

		[SuppressMessage("Microsoft.Performance", "CA1811:AvoidUncalledPrivateCode")]
		internal void AddAvoided(string folder) {
			this.avoided.Add(folder);
		}

		/// <summary>
		/// Compares the files on disk with the inventory and returns what was added, changed or deleted, each list
		/// sorted by path. The inventory isn't changed.
		/// </summary>
		internal ScriptFileChanges GetChanges() {
			// Every matching file below the directory, with its stamp now.
			var discovered = new Dictionary<string, ScriptFileSnapshot>(StringComparer.Ordinal);
			this.FindFiles(this.mainDir, discovered);

			var added = new List<ScriptFileSnapshot>();
			var changed = new List<ScriptFileSnapshot>();
			var deleted = new List<string>();
			// A file on disk is added when the inventory doesn't have it, and changed when its stamp differs.
			foreach (var current in discovered.Values) {
				if (this.scriptFiles.TryGetValue(current.FullName, out var previous)) {
					if (current != previous) changed.Add(current);
				} else {
					added.Add(current);
				}
			}

			// A file in the inventory but no longer on disk is deleted.
			foreach (var previous in this.scriptFiles.Values) {
				if (!discovered.ContainsKey(previous.FullName)) deleted.Add(previous.FullName);
			}

			return new ScriptFileChanges(
				added.OrderBy(file => file.FullName, StringComparer.Ordinal).ToArray(),
				changed.OrderBy(file => file.FullName, StringComparer.Ordinal).ToArray(),
				deleted.OrderBy(file => file, StringComparer.Ordinal).ToArray());
		}

		/// <summary>Takes every change into the inventory at once and returns the whole inventory, sorted by path.</summary>
		internal IReadOnlyList<ScriptFileSnapshot> GetAllFiles() {
			var changes = this.GetChanges();
			this.Commit(changes.Added.Concat(changes.Changed), changes.Deleted);
			return this.scriptFiles.Values.OrderBy(file => file.FullName, StringComparer.Ordinal).ToArray();
		}

		/// <summary>
		/// Records what the caller has applied: removes <paramref name="deletedFiles"/> and stores the stamp of each of
		/// <paramref name="loadedFiles"/>. A file left out keeps its old stamp and is reported again by the next
		/// <see cref="GetChanges"/>.
		/// </summary>
		internal void Commit(IEnumerable<ScriptFileSnapshot> loadedFiles, IEnumerable<string> deletedFiles) {
			foreach (var filename in deletedFiles) {
				this.scriptFiles.Remove(Path.GetFullPath(filename));
			}
			foreach (var file in loadedFiles) {
				this.scriptFiles[file.FullName] = file;
			}
		}

		/// <summary>Adds the stamp of every file with a tracked extension below <paramref name="dir"/>, skipping avoided folders.</summary>
		private void FindFiles(DirectoryInfo dir, IDictionary<string, ScriptFileSnapshot> files) {
			foreach (FileSystemInfo entry in dir.GetFileSystemInfos().OrderBy(entry => entry.FullName, StringComparer.Ordinal)) {
				if (entry is DirectoryInfo subdirectory) {
					if (!this.IsAvoidedDirectory(subdirectory)) this.FindFiles(subdirectory, files);
				} else if (this.IsRightExtension(entry.Extension)) {
					var file = ScriptFileSnapshot.Of((FileInfo) entry);
					files[file.FullName] = file;
				}
			}
		}

		/// <summary>Whether the folder's name is on the avoided list, ignoring case.</summary>
		private bool IsAvoidedDirectory(DirectoryInfo di) {
			foreach (string avoid in this.avoided) {
				if (string.Compare(di.Name, avoid, true, CultureInfo.InvariantCulture) == 0) { //ignore case
					return true;	//skip this folder
				}
			}
			return false;
		}

		/// <summary>Whether the extension is one of the tracked ones, ignoring case.</summary>
		private bool IsRightExtension(string tryThis) {
			foreach (string extension in this.extensions) {
				if (StringComparer.OrdinalIgnoreCase.Equals(tryThis, extension)) {
					return true;
				}
			}
			return false;
		}
	}

	/// <summary>A file's stamp at one moment: two snapshots of one file are equal when the file didn't change between them.</summary>
	internal sealed record ScriptFileSnapshot(string FullName, FileAttributes Attributes, DateTime LastWriteTime, long Length) {
		/// <summary>
		/// The file's stamp as its directory listing reported it. Nothing is read from the disk again, so a file deleted
		/// after the listing doesn't throw here.
		/// </summary>
		internal static ScriptFileSnapshot Of(FileInfo file) =>
			new ScriptFileSnapshot(file.FullName, file.Attributes, file.LastWriteTime, file.Length);
	}

	/// <summary>What <see cref="ScriptFileCollection.GetChanges"/> found: the new stamps of added and changed files, and the deleted paths.</summary>
	internal sealed record ScriptFileChanges(IReadOnlyList<ScriptFileSnapshot> Added,
		IReadOnlyList<ScriptFileSnapshot> Changed, IReadOnlyList<string> Deleted) {
		internal bool HasChanges => this.Added.Count != 0 || this.Changed.Count != 0 || this.Deleted.Count != 0;
	}
}
