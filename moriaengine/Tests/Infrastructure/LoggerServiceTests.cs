using System;
using System.Collections.Generic;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;
using Xunit.Abstractions;

namespace SteamEngine.Tests.Infrastructure {
	[Collection(EngineCollection.Name)]
	public class LoggerServiceTests {
		private readonly ITestOutputHelper output;

		public LoggerServiceTests(ITestOutputHelper output) {
			this.output = output;
		}

		private static string CaptureLegacyLog(Action action) {
			using var capture = new StringWriter();
			Logger.OnConsoleWriteLine += capture.WriteLine;
			try {
				action();
				return capture.ToString();
			} finally {
				Logger.OnConsoleWriteLine -= capture.WriteLine;
			}
		}

		/// <summary>
		/// Run this test by itself to verify first use: in the full suite, another test may already have started the logger.
		/// </summary>
		[Fact]
		public void ConsoleWritesAreLoggedWithoutStartingService() {
			var lines = new List<string>();
			Logger.OnConsoleWriteLine += lines.Add;
			try {
				Logger.StaticWriteLine("before file settings");
				Console.WriteLine("stdout before file settings");
				Console.Error.WriteLine("stderr before file settings");
			} finally {
				Logger.OnConsoleWriteLine -= lines.Add;
			}
			Assert.Equal(3, lines.Count);
			Assert.EndsWith(": before file settings", lines[0]);
			Assert.EndsWith(": stdout before file settings", lines[1]);
			Assert.EndsWith(": stderr before file settings", lines[2]);
		}

		/// <summary>
		/// The configured logger opens the legacy logger's file, preserves indentation, and closes the file at disposal,
		/// after which the legacy logger writes to the console only.
		/// </summary>
		[Fact]
		public void ConfiguredLoggerOwnsTheLegacyLogFile() {
			using var folder = new TempDirectory();
			using var service = new LoggerService();
			service.Configure(new LoggerConfiguration { LogPath = folder.Path });
			ILogger logger = service;
			Assert.Throws<InvalidOperationException>(() => logger.WriteLine("before initialization"));
			service.Init();
			var console = CaptureLegacyLog(() => logger.WriteLine("Logger service message."));
			Console.WriteLine("Raw console message.");
			using (logger.Indent()) {
				logger.WriteWarning("indented warning");
			}
			Assert.Contains("Logger service message.", console);
			service.Dispose();
			CaptureLegacyLog(() => Logger.StaticWriteLine("after the file is closed"));
			string text = File.ReadAllText(Assert.Single(Directory.GetFiles(folder.Path)));
			output.WriteLine(text);
			Assert.Contains("Logger service message.", text);
			Assert.Contains("Raw console message.", text);
			Assert.Contains("\tWARNING: indented warning", text);
			Assert.DoesNotContain("after the file is closed", text);
			Assert.Throws<ObjectDisposedException>(() => logger.WriteLine("after shutdown"));
		}

		/// <summary>Console-only logging works before any file configuration is supplied.</summary>
		[Fact]
		public void ConsoleLoggerWorksWithoutFileSettings() {
			var sink = new RecordingLogger();
			using var service = new LoggerService(sink);
			service.Init();
			((ILogger) service).WriteError("console message");
			Assert.Null(service.FilePath);
			Assert.Equal("console message", Assert.Single(sink.Entries).Message);
		}

		/// <summary>CoreLogger implements the logging contract without opening a file.</summary>
		[Fact]
		public void CoreLoggerWritesThroughInterfaceWithoutFile() {
			ILogger logger = new CoreLogger();
			string console = CaptureLegacyLog(() => {
				logger.WriteLine(LogStr.Warning("interface line"));
				using (logger.Indent()) {
					logger.WriteWarning("interface warning");
				}
			});
			Assert.Contains(LogStr.Warning("interface line").NiceString, console);
			Assert.Contains("\t" + LogStr.Warning("WARNING: ").NiceString + "interface warning", console);
		}

		/// <summary>Recording loggers keep their indentation independent of one another.</summary>
		[Fact]
		public void RecordingLoggerKeepsIndentationPerInstance() {
			var first = new RecordingLogger();
			var second = new RecordingLogger();
			using (first.Indent()) {
				((ILogger) first).WriteLine("indented");
				((ILogger) second).WriteLine("plain");
			}
			((ILogger) first).WriteLine("plain again");

			Assert.Equal("\tindented", first.Entries[0].Display);
			Assert.Equal("plain again", first.Entries[1].Display);
			Assert.Equal("plain", Assert.Single(second.Entries).Display);
		}

	}
}
