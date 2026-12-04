using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting {
	/// <summary>The <c>.scp</c>/<c>.def</c> files of one script generation: what is loaded, and resyncing it.</summary>
	internal interface IScriptFilesService : IScriptService {
		/// <summary>
		/// Finds the script files that were added, changed or deleted since they were last loaded and reads the changed
		/// ones, without unloading anything. Returns null, after telling whoever ran the command, when there is nothing to apply.
		/// </summary>
		ParsedFilesToReload PrepareResync();

		/// <summary>Unloads the files of <paramref name="resync"/>, loads their new contents and records their stamps.</summary>
		void ApplyResync(ParsedFilesToReload resync);
	}

	/// <summary>
	/// A resync read and ready to apply: the parsed replacements, the stamps to record once they are loaded, and the
	/// deleted files.
	/// </summary>
	internal sealed record ParsedFilesToReload(IReadOnlyList<ParsedScriptFile> Replacements,
		IReadOnlyList<ScriptFileSnapshot> Loaded, IReadOnlyList<string> Deleted);

	/// <summary>
	/// Owns one generation's script-file inventory and coordinates full load and resync. Reading and dispatching
	/// sections is left to <see cref="IScriptSectionLoader"/>; this service decides which files to load and when, and
	/// records the file stamps once a file is loaded. The caller pauses the game around <see cref="ApplyResync"/>.
	/// </summary>
	internal sealed class ScriptFilesService : IScriptFilesService {
		private readonly IScriptSectionLoader sectionLoader;
		private readonly BootConfiguration boot;
		private readonly ILogger log;
		private readonly ScriptFileCollection files;
		private bool published;

		public ScriptFilesService(ScriptFilesLoadContext context, IScriptSectionLoader sectionLoader,
				BootConfiguration boot, ILogger log) {
			this.sectionLoader = sectionLoader;
			this.boot = boot;
			this.log = log;
			this.files = CreateFileCollection(context.ScriptsDirectory);
		}

		/// <summary>
		/// Loads every script file below the scripts directory as a full load, records their stamps, and then publishes
		/// the service for static callers (<c>Globals.Resync</c>).
		/// </summary>
		public void Init() {
			// The inventory is empty, so every file found is reported as added.
			var addedFiles = this.files.GetChanges().Added;
			this.log.WriteLine("Loading " + LogStr.Number(addedFiles.Count) + " *.def and *.scp script files ("
				+ LogStr.Number(addedFiles.Sum(file => file.Length)) + " bytes).");
			this.sectionLoader.LoadFiles(this.ReadFiles(addedFiles), ScriptLoadingRoute.FullLoad);
			this.files.Commit(addedFiles, []);

			// Published last, so a static caller never sees a half-loaded inventory.
			Service<IScriptFilesService>.Register(this);
			this.published = true;
		}

		/// <summary>
		/// Reads every added or changed file while the old contents are still loaded. A file that can't be read is
		/// logged and left out: it keeps its old contents and its old stamp, so the next resync tries it again.
		/// </summary>
		public ParsedFilesToReload PrepareResync() {
			var changes = this.files.GetChanges();
			if (!changes.HasChanges) {
				WriteToSource("No files to resync.");
				return null;
			}

			// Read each changed file whole; a failed read skips only that file.
			var replacements = new List<ParsedScriptFile>();
			var loaded = new List<ScriptFileSnapshot>();
			foreach (var file in changes.Added.Concat(changes.Changed)) {
				try {
					replacements.Add(this.sectionLoader.ReadFile(file.FullName));
					loaded.Add(file);
				} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
					this.log.WriteWarning(e);
				}
			}

			// Nothing readable changed and nothing was deleted: leave everything as it is.
			if (replacements.Count == 0 && changes.Deleted.Count == 0) {
				WriteToSource("No changed script file could be read, nothing was resynced.");
				return null;
			}
			return new ParsedFilesToReload(replacements, loaded, changes.Deleted);
		}

		/// <summary>
		/// Swaps the prepared files in through the section loader, which unloads every affected file before loading any,
		/// then records the stamps of the loaded files and forgets the deleted ones.
		/// </summary>
		public void ApplyResync(ParsedFilesToReload resync) {
			ArgumentNullException.ThrowIfNull(resync);
			foreach (string filename in resync.Loaded.Select(file => file.FullName).Concat(resync.Deleted)) {
				Console.WriteLine("Resyncing file '" + LogStr.File(filename) + "'.");
			}
			this.sectionLoader.Resync(resync.Replacements, resync.Deleted);
			this.files.Commit(resync.Loaded, resync.Deleted);
		}

		/// <summary>Removes the static registration. What the files loaded is unloaded by the section handlers' own disposal.</summary>
		public void Dispose() {
			if (this.published) {
				Service<IScriptFilesService>.Unregister(this);
				this.published = false;
			}
		}

		/// <summary>
		/// Reads the given files in their order and shows the share of bytes read in the console title. A file deleted
		/// since it was listed is skipped. With <c>parallelStartUp</c>, files are read in parallel in batches of one per
		/// processor and yielded in their original order; the caller still loads their sections one at a time, because
		/// LScript compiling keeps static state.
		/// </summary>
		private IEnumerable<ParsedScriptFile> ReadFiles(IReadOnlyList<ScriptFileSnapshot> files) {
			var present = files.Where(file => File.Exists(file.FullName)).ToArray();
			long totalBytes = Math.Max(1, present.Sum(file => file.Length));
			long readBytes = 0;

			// A batch is read (in parallel when it has more than one file), then yielded in order before the next batch
			// starts, so at most one batch of parsed files is held in memory.
			int batchSize = this.boot.parallelStartUp ? Math.Max(1, Environment.ProcessorCount) : 1;
			try {
				foreach (var batch in present.Chunk(batchSize)) {
					ParsedScriptFile[] parsed = batch.Length == 1
						? [this.sectionLoader.ReadFile(batch[0].FullName)]
						: batch.AsParallel().AsOrdered().Select(file => this.sectionLoader.ReadFile(file.FullName)).ToArray();
					for (int i = 0; i < batch.Length; i++) {
						this.log.WriteDebug("Loading " + Path.GetFileName(batch[i].FullName));
						readBytes += batch[i].Length;
						this.log.SetTitle("Loading scripts: " + (readBytes * 100 / totalBytes) + " %");
						yield return parsed[i];
					}
				}
			} finally {
				this.log.SetTitle("");
			}
		}

		/// <summary>Tells whoever ran the command (a client, or the console when there's none) <paramref name="message"/>.</summary>
		private static void WriteToSource(string message) {
			ISrc src = Globals.Src;
			if (src != null) src.WriteLine(message);
			else Console.WriteLine(message);
		}

		/// <summary>The catalog of every <c>.scp</c> and <c>.def</c> file below the scripts directory.</summary>
		private static ScriptFileCollection CreateFileCollection(string scriptsDirectory) {
			var collection = new ScriptFileCollection(scriptsDirectory, ".scp");
			collection.AddExtension(".def");
			return collection;
		}
	}
}
