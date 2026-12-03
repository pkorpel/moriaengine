using System;
using System.ComponentModel;
using System.IO;
using SharpConfig;
using SteamEngine.Common;
using SteamEngine.Networking;
using SteamEngine.Orchestration;
using SteamEngine.Persistence;
using SteamEngine.Tests.Fixtures;
using SteamEngine.UoData;
using Xunit;

namespace SteamEngine.Tests.Orchestration {
	public class SharpConfigStoreTests {
		[IniSection("files")]
		internal sealed record MulSettings : ICoreSettings {
			[Description("Path to the mul files")]
			public string mulPath { get; init; } = "../uo-files";

			public void Validate() { }
		}

		[IniSection("scripts")]
		internal sealed record ModelSettings : ICoreSettings {
			[Description("Default item model")]
			public ushort defaultItemModel { get; init; } = 0xeed;

			public void Validate() { }
		}

		[IniSection("text")]
		internal sealed record LanguageSettings : ICoreSettings {
			[Description("Default connection language")]
			public Language defaultLanguage { get; init; } = Language.English;

			public void Validate() { }
		}

		private static IConfigStore Loaded(string path) {
			IConfigStore store = new SharpConfigStore(path);
			store.Load();
			return store;
		}

		/// <summary>Syntax errors name the file and line; conversion errors name the file, section, and value.</summary>
		[Theory]
		[InlineData("[files]\nmulPath=x\n[broken\n", typeof(LanguageSettings), new[] { "steamengine.ini, 3" })]
		[InlineData("[text]\ndefaultLanguage=unknown\n", typeof(LanguageSettings), new[] { "[text]", "unknown" })]
		[InlineData("[scripts]\ndefaultItemModel=not-a-number\n", typeof(ModelSettings), new[] { "[scripts]", "not-a-number" })]
		public void ErrorsReportWhereTheyAreWithoutWriting(string content, Type type, string[] expected) {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			File.WriteAllText(path, content);
			IConfigStore store = new SharpConfigStore(path);
			var error = Assert.Throws<SEException>(() => {
				store.Load();
				store.Read<MulSettings>();
				store.Read(type);
			});
			string message = error.NiceMessage.RawString + " " + error.InnerException?.Message;
			Assert.Contains(path, message);
			foreach (string fragment in expected) Assert.Contains(fragment, message);
			Assert.Equal(content, File.ReadAllText(path));
		}

		/// <summary>Missing or existing files gain described defaults only when saved.</summary>
		[Theory]
		[InlineData(null)]
		[InlineData("")]
		[InlineData("[unrelated]\nkey=value\n")]
		public void WritesDescribedDefaultsFromSeveralTypesIntoOneSection(string content) {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			IConfigStore store = new SharpConfigStore(path);
			if (content != null) File.WriteAllText(path, content);
			Assert.Equal(content != null, store.Load());

			Assert.Equal(new LoggerConfiguration(), store.Read<LoggerConfiguration>());
			Assert.Equal(new MulSettings(), store.Read<MulSettings>());
			if (content == null) Assert.False(File.Exists(path));
			else Assert.Equal(content, File.ReadAllText(path));
			store.Save();

			var ini = Configuration.LoadFromFile(path);
			if (content == "[unrelated]\nkey=value\n") Assert.Equal("value", ini["unrelated"]["key"].StringValue);
			else Assert.Single(ini);
			Assert.Equal("Path to the log files", ini["files"]["LogPath"].PreComment);
			Assert.Equal("Whether to log console output to a file", ini["files"]["LogToFiles"].PreComment);
			Assert.Equal("Path to the mul files", ini["files"]["mulPath"].PreComment);
			Assert.Equal("../uo-files", new IniFile(path).GetSection("files").GetValue<string>("mulPath"));
			var reloaded = Loaded(path);
			Assert.Equal(new LoggerConfiguration(), reloaded.Read<LoggerConfiguration>());
			Assert.Equal(new MulSettings(), reloaded.Read<MulSettings>());
		}

		/// <summary>Automatic additions preserve operator values, comments, and unrelated settings.</summary>
		[Fact]
		public void PartialSectionAddsOnlyMissingKeysAndPreservesOperatorValuesAndComments() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			const string original = "[files]\n# operator comment\nlogPath=custom/logs\nunknown=keep\n[unrelated]\nkey=value\n";
			File.WriteAllText(path, original);
			var store = Loaded(path);
			Assert.Equal(new LoggerConfiguration { LogPath = "custom/logs" }, store.Read<LoggerConfiguration>());
			Assert.Equal(new MulSettings(), store.Read<MulSettings>());
			Assert.Equal(original, File.ReadAllText(path));
			store.Save();

			var ini = Configuration.LoadFromFile(path);
			Assert.Equal("operator comment", ini["files"]["logPath"].PreComment);
			Assert.Equal("keep", ini["files"]["unknown"].StringValue);
			Assert.Equal("value", ini["unrelated"]["key"].StringValue);
			Assert.Equal(new LoggerConfiguration { LogPath = "custom/logs" }, store.Read<LoggerConfiguration>());
			string written = File.ReadAllText(path);
			store.Read<LoggerConfiguration>();
			store.Save();
			Assert.Equal(written, File.ReadAllText(path));
		}

		/// <summary>Saving unchanged settings leaves a complete existing file untouched.</summary>
		[Fact]
		public void CompleteConfigurationIsNotRewritten() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			const string original = "[files]\nmulPath = custom/path\n";
			File.WriteAllText(path, original);
			var store = Loaded(path);
			Assert.Equal("custom/path", store.Read<MulSettings>().mulPath);
			store.Save();
			Assert.Equal(original, File.ReadAllText(path));
		}

		/// <summary>Standalone UO-data loading reads existing values without writing defaults.</summary>
		[Fact]
		public void StandaloneUoDataReadDoesNotPersistMissingDefaults() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			const string original = "[files]\nmulPath=custom/path\nwriteMulDocsFiles=off\ndocsPath=\n";
			File.WriteAllText(path, original);

			var settings = UoDataConfiguration.ReadFromIni(path);

			Assert.Equal("custom/path", settings.MulPath);
			Assert.Equal(original, File.ReadAllText(path));
		}

		/// <summary>Legacy hex numbers and on/off flags retain their native INI parsing.</summary>
		[Fact]
		public void ReadsLegacyNumericAndBooleanValues() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			File.WriteAllText(path, "[text]\nserverMessageColor=0x21\n[files]\nwriteMulDocsFiles=on\n");
			var store = Loaded(path);

			Assert.Equal((ushort) 0x21, store.Read<ClientTextConfiguration>().serverMessageColor);
			Assert.True(store.Read<UoDataConfiguration>().WriteMulDocsFiles);
		}

		/// <summary>Both readers agree on legacy values before and after the store adds missing settings.</summary>
		[Fact]
		public void RoundTripsLegacyCommentsAndLiteralStrings() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			const string name = "\"Moria; Test\"";
			File.WriteAllText(path, "// operator settings\n[login] // login settings\nmaxConnections 123 // cap\n" +
				"[setup]\nname=" + name + " // shard\n[files]\nlogPath=logs;archive\n");
			var store = Loaded(path);
			Assert.Equal(123, store.Read<GameLoginConfiguration>().maxConnections);
			Assert.Equal(name, store.Read<ShardConfiguration>().name);
			Assert.Equal("logs;archive", store.Read<LoggerConfiguration>().LogPath);
			store.Save();

			var reloaded = Loaded(path);
			var legacy = new IniFile(path);
			Assert.Equal(123, reloaded.Read<GameLoginConfiguration>().maxConnections);
			Assert.Equal(123, legacy.GetSection("login").GetValue<int>("maxConnections"));
			Assert.Equal(name, reloaded.Read<ShardConfiguration>().name);
			Assert.Equal(name, legacy.GetSection("setup").GetValue<string>("name"));
			Assert.Equal("logs;archive", reloaded.Read<LoggerConfiguration>().LogPath);
			Assert.Equal("logs;archive", legacy.GetSection("files").GetValue<string>("logPath"));
			var saved = Configuration.LoadFromFile(path);
			Assert.Equal("operator settings", saved["login"].PreComment);
			Assert.Equal("cap", saved["login"]["maxConnections"].Comment);
			Assert.True(saved["files"]["LogToFiles"].BoolValue);
		}

		/// <summary>Staging defaults doesn't rewrite text inside unrelated multiline settings.</summary>
		[Fact]
		public void PreservesMultilineValuesWhenAddingDefaults() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			string notes = string.Join(Environment.NewLine, "[[", "  First line // literal", "Second line", "]]");
			File.WriteAllText(path, "[unrelated]\nnotes=" + notes + "\n");

			var store = Loaded(path);
			store.Read<WorldSaveConfiguration>();
			store.Save();

			var saved = Configuration.LoadFromFile(path);
			Assert.Equal(notes, saved["unrelated"]["notes"].RawValue);
		}

		/// <summary>An out-of-range legacy hex number is reported as an invalid setting.</summary>
		[Fact]
		public void OutOfRangeHexValueIsReported() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			File.WriteAllText(path, "[plevels]\nmaximalPlevel=0x100\n");
			var store = Loaded(path);

			Assert.Throws<SEException>(() => store.Read<PrivilegeConfiguration>());
		}

		/// <summary>Replacing an existing INI preserves its Unix file permissions.</summary>
		[Fact]
		public void SavingPreservesUnixPermissions() {
			if (OperatingSystem.IsWindows()) return;
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			File.WriteAllText(path, "[unrelated]\nkey=value\n");
			const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite
				| UnixFileMode.GroupRead | UnixFileMode.GroupWrite;
			File.SetUnixFileMode(path, mode);
			var store = Loaded(path);
			store.Read<MulSettings>();
			store.Save();
			Assert.Equal(mode, File.GetUnixFileMode(path));
		}

		[IniSection("missing-description")]
		internal sealed record UndocumentedSettings {
			public string value { get; init; } = "default";
		}

		/// <summary>Programmer-authored settings require documentation before their defaults are written.</summary>
		[Fact]
		public void EveryValueRequiresADescriptionBeforeAnythingIsWritten() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			var store = Loaded(path);
			Assert.Throws<SEException>(() => store.Read<UndocumentedSettings>());
			Assert.False(File.Exists(path));
		}

		/// <summary>A failed save leaves staged defaults available for a retry without leaving a partial file.</summary>
		[Fact]
		public void FailedWriteCanBeRetried() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			var store = Loaded(path);
			Assert.Equal(new MulSettings(), store.Read<MulSettings>());

			// Block the save with a directory; retrying while blocked must still attempt the write.
			Directory.CreateDirectory(path);
			Assert.Contains(path, Assert.Throws<SEException>(() => store.Save()).Message);
			Assert.Throws<SEException>(() => store.Save());
			Assert.Single(Directory.EnumerateFileSystemEntries(folder.Path));

			// Once the obstruction is removed, defaults can be persisted by the original store.
			Directory.Delete(path);
			store.Save();
			Assert.Equal(new MulSettings(), Loaded(path).Read<MulSettings>());
			Assert.Single(Directory.EnumerateFileSystemEntries(folder.Path));
		}

		/// <summary>The reference section models use the same native mapping and described defaults.</summary>
		[Fact]
		public void ReferenceSectionsCanStillProduceTheDocumentedIni() {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			var store = Loaded(path);
			Assert.Equal("Unnamed SteamEngine Shard", store.Read<ShardConfiguration>().name);
			Assert.Equal(60, store.Read<WorldSaveConfiguration>().autosaveMinutes);
		}
	}
}
