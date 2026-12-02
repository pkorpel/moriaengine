using System;
using System.IO;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;

namespace SteamEngine.Tests.UoData {
	public sealed class CharDataCatalogTests {
		/// <summary>
		/// Only 4-column lines name a model; comments, blank and 2-column lines are skipped and repeats read once.
		/// Disposal unpublishes the catalog.
		/// </summary>
		[Fact]
		public void LoadsEachBodyconvModelOnceUntilDisposed() {
			using var folder = new TempDirectory();
			File.WriteAllText(Path.Combine(folder.Path, "Bodyconv.def"),
				"# header\n" +
				"\n" +
				"400 -1 -1 -1 # human\n" +
				"151 3\n" +
				"0x190 -1 -1 -1\n" +
				"1001 300 -1 -1\n");
			using var catalog = new CharDataCatalog(new UoDataConfiguration { MulPath = folder.Path }, new RecordingLogger());
			catalog.Init();

			Assert.Equal(new[] { 400, 1001 }, catalog.BodyModels);
			Assert.Same(catalog, Service<ICharDataCatalog>.I);

			catalog.Dispose();
			Assert.Throws<ObjectDisposedException>(() => catalog.BodyModels);
			Assert.Throws<SEBugException>(() => Service<ICharDataCatalog>.I);
		}

		/// <summary>A missing Bodyconv.def is reported and leaves the catalog empty, so no chardefs are generated.</summary>
		[Fact]
		public void MissingBodyconvIsReportedAndLeavesNoModels() {
			using var folder = new TempDirectory();
			var logger = new RecordingLogger();
			using var catalog = new CharDataCatalog(new UoDataConfiguration { MulPath = folder.Path }, logger);
			catalog.Init();

			Assert.Empty(catalog.BodyModels);
			Assert.Contains(logger.Entries, entry => entry.Kind == LogKind.Critical && entry.Display.Contains("Bodyconv.def"));
		}

		[Fact]
		public void GeneratesMissingDefsUnderConfiguredScriptsPath() {
			using var folder = new TempDirectory();
			File.WriteAllText(Path.Combine(folder.Path, "Bodyconv.def"), "2147483646 -1 -1 -1\n");
			string scriptsPath = Path.Combine(folder.Path, "custom-scripts");
			using var catalog = new CharDataCatalog(
				new UoDataConfiguration { MulPath = folder.Path, ScriptsPath = scriptsPath }, new RecordingLogger());
			catalog.Init();

			catalog.GenerateMissingDefs();

			string generatedDefs = Path.Combine(scriptsPath, "defaults", "chardefs", "newCharDefsFromMuls.def");
			Assert.Contains("[Character 0x7ffffffe]", File.ReadAllText(generatedDefs));
		}
	}
}
