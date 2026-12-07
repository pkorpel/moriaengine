using System;
using SteamEngine.Common;
using System.Globalization;
using System.IO;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;
using Xunit.Abstractions;

namespace SteamEngine.Tests.Orchestration {
	[Collection(EngineCollection.Name)]
	public sealed class LoggerBootstrapTests {
		private readonly ITestOutputHelper output;

		public LoggerBootstrapTests(ITestOutputHelper output) {
			this.output = output;
		}

		/// <summary>Usable settings initialize the logger before it is used for later startup work.</summary>
		[Fact]
		public void ConfiguredLoggerStartsWithItsSettings() {
			var store = new InMemoryConfigStore();
			var configuration = new LoggerConfiguration { LogToFiles = false };
			store.WriteDefaults(configuration);
			var sink = new RecordingLogger();
			using var logger = new LoggerService(sink);

			Assert.Null(LoggerBootstrap.Initialize(store, logger, out bool existingConfiguration));
			Assert.True(existingConfiguration);
			Assert.Same(configuration, logger.Settings);
			((ILogger) logger).WriteLine("Configured logger is ready.");
			Assert.Contains(sink.Entries, entry => entry.Message?.ToString() == "Configured logger is ready.");
			Print(sink);
		}

		/// <summary>Malformed or invalid input is reported through console logging without rewriting it.</summary>
		[Theory]
		[InlineData("[broken")]
		[InlineData("[files]\nLogPath=x\nLogToFiles=not-a-bool\n")]
		[InlineData("[files]\nLogPath=\nLogToFiles=true\n")]
		public void UnusableConfigurationIsReportedByConsoleLogger(string content) {
			using var folder = new TempDirectory();
			string path = Path.Combine(folder.Path, "steamengine.ini");
			File.WriteAllText(path, content);
			var sink = new RecordingLogger();
			using var logger = new LoggerService(sink);

			Assert.Equal(nameof(LoggerConfiguration), LoggerBootstrap.Initialize(new SharpConfigStore(path), logger, out _).Source);
			Assert.Null(logger.Settings);
			Assert.Contains("without file logging", sink.Entries[0].Display);
			Assert.Equal(LogKind.Error, sink.Entries[1].Kind);
			Assert.Equal(content, File.ReadAllText(path));
			Print(sink);
		}

		/// <summary>A failure opening the configured log file is reported through the available console logger.</summary>
		[Fact]
		public void FailedLogFileOpenLeavesConsoleLoggerUsable() {
			using var folder = new TempDirectory();
			var today = DateTime.Today;
			// The validation probe can succeed, but opening the dated log file must fail, even across midnight.
			for (int offset = -1; offset <= 1; offset++) {
				string name = string.Format(CultureInfo.InvariantCulture,
					"SteamEngine.GameServer.{0:yyyy-MM-dd}.log", today.AddDays(offset));
				Directory.CreateDirectory(Path.Combine(folder.Path, name));
			}
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogPath = folder.Path });
			var sink = new RecordingLogger();
			using var logger = new LoggerService(sink);

			Assert.Equal("LoggerService.Init", LoggerBootstrap.Initialize(store, logger, out _).Source);
			Assert.Same(store.Read(typeof(LoggerConfiguration)), logger.Settings);
			Assert.Contains(sink.Entries, entry => entry.Kind == LogKind.Warning && entry.Display.Contains("without file logging"));
			Assert.Contains(sink.Entries, entry => entry.Kind == LogKind.Error && entry.Display.Contains(folder.Path));
			((ILogger) logger).WriteLine("console logger remains usable");
			Assert.Contains(sink.Entries, entry => entry.Message?.ToString() == "console logger remains usable");
			Print(sink);
		}

		private void Print(RecordingLogger logger) {
			foreach (var entry in logger.Entries) {
				output.WriteLine($"{entry.Kind}: {entry.Display}");
			}
		}
	}
}
