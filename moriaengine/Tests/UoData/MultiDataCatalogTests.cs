using System;
using System.IO;
using System.Linq;
using SteamEngine;
using SteamEngine.Common;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;
using Xunit.Abstractions;

namespace SteamEngine.Tests.UoData {
	public sealed class MultiDataCatalogTests {
		private readonly ITestOutputHelper output;

		public MultiDataCatalogTests(ITestOutputHelper output) {
			this.output = output;
		}

		/// <summary>Validation identifies both files needed to load enabled multi data.</summary>
		[Fact]
		public void MissingMultiFilesFailValidationWithTheirPaths() {
			using var folder = new TempDirectory();
			var settings = new MultiDataCatalogConfiguration { MulPath = folder.Path };

			var error = Assert.Throws<SEException>(settings.Validate);
			Assert.Contains(Path.Combine(folder.Path, "multi.idx"), error.Message);
			Assert.Contains(Path.Combine(folder.Path, "multi.mul"), error.Message);
		}

		/// <summary>The catalog reads real multi data and rejects use after disposal.</summary>
		[Fact]
		public void LoadsRealMultiDataAndClearsItOnDispose() {
			string root = FindRepositoryRoot();
			string mulPath = Path.Combine(root, "uo-files");
			var settings = new MultiDataCatalogConfiguration { MulPath = mulPath };
			var logger = new RecordingLogger();
			using var service = new MultiDataCatalog(settings, logger);

			// Test the real reader directly, without starting an orchestrator.
			settings.Validate();
			service.Init();
			Print(logger);

			// Find any nonempty entry rather than depending on a particular client-data model.
			var catalog = service;
			long slots = new FileInfo(Path.Combine(mulPath, "multi.idx")).Length / 12;
			var loaded = Enumerable.Range(0, checked((int) slots))
				.Select(slot => (Model: 0x4000 + slot, Data: catalog.GetByModel(0x4000 + slot)))
				.FirstOrDefault(entry => entry.Data is { Count: > 0 });
			Assert.NotNull(loaded.Data);
			Assert.True(loaded.Data.Count > 0);
			int model = loaded.Model;
			Assert.Same(loaded.Data, service.GetByModel(model));

			Assert.Contains(logger.Entries, entry =>
				entry.Message?.ToString().StartsWith("Num of multiItem slots: ", StringComparison.Ordinal) == true);

			service.Dispose();
			Assert.Throws<ObjectDisposedException>(() => service.GetByModel(model));
		}

		/// <summary>A truncated multi file fails loading rather than returning partial data.</summary>
		[Fact]
		public void TruncatedMultiFileFailsLoading() {
			using var folder = new TempDirectory();
			using (var index = new BinaryWriter(File.Create(Path.Combine(folder.Path, "multi.idx")))) {
				index.Write(0);
				index.Write(12);
				index.Write(0);
			}
			File.WriteAllBytes(Path.Combine(folder.Path, "multi.mul"), Array.Empty<byte>());
			using var catalog = new MultiDataCatalog(
				new MultiDataCatalogConfiguration { MulPath = folder.Path }, new RecordingLogger());

			Assert.Throws<EndOfStreamException>(catalog.Init);
		}

		private static string FindRepositoryRoot() {
			for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent) {
				if (File.Exists(Path.Combine(directory.FullName, "uo-files", "multi.idx"))) {
					return directory.FullName;
				}
			}
			throw new DirectoryNotFoundException("Could not locate the repository's uo-files directory.");
		}

		private void Print(RecordingLogger logger) {
			foreach (var entry in logger.Entries) {
				output.WriteLine($"{entry.Kind}: {entry.Display}");
			}
		}
	}
}
