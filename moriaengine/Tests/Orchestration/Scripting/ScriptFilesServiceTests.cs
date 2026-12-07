using System;
using SteamEngine.Common;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Orchestration.Scripting {
	/// <summary>The script-file service against real files, with a recording section loader in place of the parser.</summary>
	[Collection(EngineCollection.Name)]
	public sealed class ScriptFilesServiceTests {
		/// <summary>
		/// Boot loads every script file; a resync hands the loader the added and changed files and the deleted ones in
		/// one step; with nothing changed there is nothing to apply.
		/// </summary>
		[Fact]
		public void ResyncAppliesAddedChangedAndDeletedFilesInOneStep() {
			using var scripts = new TemporaryDirectory();
			scripts.Write("a.scp", "one");
			scripts.Write("b.def", "one");
			scripts.Write("c.scp", "one");
			scripts.Write("ignored.txt", "one");
			var loader = new RecordingSectionLoader();
			using var service = Start(scripts.Path, loader, new RecordingLogger());
			Assert.Equal(["FullLoad: a.scp b.def c.scp"], loader.Calls);

			scripts.Write("a.scp", "changed");
			scripts.Write("d.scp", "new");
			File.Delete(System.IO.Path.Combine(scripts.Path, "c.scp"));
			service.ApplyResync(service.PrepareResync());
			Assert.Equal("Resync: a.scp d.scp, deleted c.scp", loader.Calls.Last());

			Assert.Null(service.PrepareResync());
		}

		/// <summary>
		/// A changed file that can't be read stays as it was loaded while the readable ones resync, and is resynced once
		/// it can be read. When no changed file can be read, there is nothing to apply.
		/// </summary>
		[Fact]
		public void UnreadableFileKeepsItsContentsUntilItCanBeRead() {
			using var scripts = new TemporaryDirectory();
			string locked = scripts.Write("a.scp", "one");
			scripts.Write("b.scp", "one");
			var loader = new RecordingSectionLoader();
			var logger = new RecordingLogger();
			using var service = Start(scripts.Path, loader, logger);

			scripts.Write("a.scp", "changed");
			scripts.Write("b.scp", "changed");
			loader.Unreadable.Add(locked);
			service.ApplyResync(service.PrepareResync());
			Assert.Equal("Resync: b.scp, deleted ", loader.Calls.Last());
			Assert.Contains(logger.Entries, entry => entry.Kind == LogKind.Warning && entry.Message is IOException);

			Assert.Null(service.PrepareResync());

			loader.Unreadable.Clear();
			service.ApplyResync(service.PrepareResync());
			Assert.Equal("Resync: a.scp, deleted ", loader.Calls.Last());
		}

		private static ScriptFilesService Start(string scripts, RecordingSectionLoader loader, RecordingLogger logger) {
			var service = new ScriptFilesService(
				new ScriptFilesLoadContext(scripts, new Dictionary<string, LegacyScriptBinding>(StringComparer.OrdinalIgnoreCase)),
				loader, logger);
			service.Init();
			return service;
		}

		/// <summary>Records each call as its route and file names; reading a file listed as unreadable throws.</summary>
		private sealed class RecordingSectionLoader : IScriptSectionLoader {
			internal List<string> Calls { get; } = [];
			internal HashSet<string> Unreadable { get; } = new(StringComparer.Ordinal);

			public ParsedScriptFile ReadFile(string filename) {
				string fullName = System.IO.Path.GetFullPath(filename);
				if (this.Unreadable.Contains(fullName)) throw new IOException("The file is locked.");
				return new ParsedScriptFile(fullName, []);
			}

			public void LoadFiles(IEnumerable<ParsedScriptFile> files, ScriptLoadingRoute route) =>
				this.Calls.Add(route + ": " + Names(files.Select(file => file.Filename)));

			public void Resync(IReadOnlyList<ParsedScriptFile> changedFiles, IReadOnlyList<string> deletedFiles) =>
				this.Calls.Add("Resync: " + Names(changedFiles.Select(file => file.Filename)) + ", deleted " + Names(deletedFiles));

			public void ReloadSections(IEnumerable<string> fileNames, string type) => throw new NotSupportedException();
			public void Init() { }
			public void Dispose() { }

			private static string Names(IEnumerable<string> files) =>
				string.Join(" ", files.Select(System.IO.Path.GetFileName).Order(StringComparer.Ordinal));
		}

		/// <summary>A directory under the temp path, deleted with everything in it on disposal.</summary>
		private sealed class TemporaryDirectory : IDisposable {
			internal string Path { get; } = Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(),
				"moria-script-files-" + Guid.NewGuid().ToString("N"))).FullName;

			/// <summary>Writes <paramref name="text"/> to the named file and returns its full path.</summary>
			internal string Write(string name, string text) {
				string file = System.IO.Path.Combine(this.Path, name);
				File.WriteAllText(file, text);
				return file;
			}

			public void Dispose() => Directory.Delete(this.Path, recursive: true);
		}
	}
}
