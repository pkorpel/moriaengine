using System;
using System.Collections.Generic;
using System.IO;
using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Persistence;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Persistence {
	/// <summary>
	/// Regression coverage for the save-format versioning and atomic-write fixes (enhancements
	/// Phase 13 / issue #28) - a crash mid-write used to truncate the previous save, and there
	/// was no way to detect a save file written by an incompatible future version.
	/// </summary>
	[Collection(EngineCollection.Name)]
	public class PersistenceTests : IDisposable {
		/// <summary>Supplies the empty script catalog that saving globals enumerates for registered defs.</summary>
		private readonly PublishedScriptCatalogs catalogs = PublishedScriptCatalogs.PublishEmpty();

		public void Dispose() => this.catalogs.Withdraw();

		/// <summary>Checks that an unsaveable entry is reported and does not stop the next queued object from saving.</summary>
		[Fact]
		public void FlushCacheReportsAnUnsaveableEntryAndWritesTheNextObject() {
			if (!ObjectSaver.IsSaveableType(typeof(List<>))) {
				ObjectSaver.RegisterImplementor(new GenericListSaver());
			}
			using var saved = new StringWriter();
			using var log = new StringWriter();
			ObjectSaver.StartingSaving();
			Logger.OnConsoleWriteLine += log.WriteLine;
			try {
				// The first list fails while writing its contents; the second list is already queued.
				ObjectSaver.Save(new List<object> { new object() });
				ObjectSaver.Save(new List<int> { 42 });
				ObjectSaver.FlushCache(new SaveStream(saved));
			} finally {
				Logger.OnConsoleWriteLine -= log.WriteLine;
				ObjectSaver.StartingSaving();
			}

			Assert.Contains("The object is of an unsaveable type System.Object", log.ToString());
			Assert.Contains("0=42" + Environment.NewLine, saved.ToString());
		}

		[Fact]
		public void SaveGlobalsWritesCurrentSaveFormatVersion() {
			using var settings = new ShardSettingsScope();
			var writer = new StringWriter();
			var stream = new SaveStream(writer);
			Globals.SaveGlobals(stream);

			Assert.Contains("saveFormatVersion=" + Globals.CurrentSaveFormatVersion, writer.ToString());
		}

		[Fact]
		public void LoadGlobalsAcceptsItsOwnWrittenSaveFormatVersionWithoutThrowing() {
			using var settings = new ShardSettingsScope();
			string dir = Path.Combine(Path.GetTempPath(), "steamengine-version-roundtrip-" + Guid.NewGuid());
			Directory.CreateDirectory(dir);
			try {
				string filePath = Path.Combine(dir, "globals.sav");
				using (StreamWriter fileWriter = new StreamWriter(File.Create(filePath))) {
					var stream = new SaveStream(fileWriter);
					stream.WriteComment("Textual SteamEngine save");
					Globals.SaveGlobals(stream);
					stream.WriteLine("[EOF]");
				}

				bool foundGlobalsSection = false;
				using (StreamReader reader = new StreamReader(File.OpenRead(filePath))) {
					foreach (PropsSection section in PropsFileParser.Load(filePath, reader, _ => false, false)) {
						if (string.Equals(section.HeaderType, "globals", StringComparison.OrdinalIgnoreCase)) {
							Globals.LoadGlobals(section); // must not throw for a version this same build wrote
							foundGlobalsSection = true;
							break;
						}
					}
				}
				Assert.True(foundGlobalsSection, "No Globals section found in the written save file.");
			} finally {
				Directory.Delete(dir, true);
			}
		}

		private sealed class ShardSettingsScope : IDisposable {
			private readonly ShardConfiguration settings = new();

			public ShardSettingsScope() {
				ConfigurationRegistry.Register(typeof(ShardConfiguration), this.settings);
			}

			public void Dispose() {
				ConfigurationRegistry.Unregister(typeof(ShardConfiguration), this.settings);
			}
		}

		[Fact]
		public void SaveStreamAtomicWrite_OnlyReplacesFinalFileOnSuccessfulClose() {
			string dir = Path.Combine(Path.GetTempPath(), "steamengine-atomic-save-" + Guid.NewGuid());
			Directory.CreateDirectory(dir);
			try {
				string finalPath = Path.Combine(dir, "test.sav");
				string tempPath = finalPath + ".tmp";
				File.WriteAllText(finalPath, "old content");

				var stream = new SaveStream(new StreamWriter(File.Create(tempPath)), tempPath, finalPath);
				stream.WriteLine("new content");
				stream.Close();

				Assert.False(File.Exists(tempPath), "Temp file should be gone after a successful Close().");
				Assert.Equal("new content" + Environment.NewLine, File.ReadAllText(finalPath));
			} finally {
				Directory.Delete(dir, true);
			}
		}
	}
}
