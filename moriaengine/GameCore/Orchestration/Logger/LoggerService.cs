using System;
using SteamEngine.Common;

namespace SteamEngine.Orchestration {
	internal sealed class LoggerService(ILogger output = null) : ICoreService, ILogger, IDisposable {
		private readonly object gate = new();
		private bool initialized;
		private bool disposed;
		private bool ownsLogFile;

		// The static logger is available for console output before file settings are loaded and if file startup fails.
		// The optional output is a test recording sink, not a replacement for this service.
		internal LoggerConfiguration Settings { get; private set; }

		/// <summary>Sets validated settings before initialization; a running logger cannot be reconfigured.</summary>
		internal void Configure(LoggerConfiguration configuration) {
			lock (gate) {
				ObjectDisposedException.ThrowIf(disposed, this);
				if (initialized) throw new InvalidOperationException("Logger has already been initialized.");
				if (Settings != null) throw new InvalidOperationException("Logger has already been configured.");
				Settings = configuration ?? throw new ArgumentNullException(nameof(configuration));
			}
		}

		internal string FilePath { get; private set; }

		/// <summary>
		/// Creates an initialized, file-less facade for services started through legacy entry points.
		/// It forwards to the static logger and owns no resources.
		/// </summary>
		internal static LoggerService CreateLegacyFacade() {
			var facade = new LoggerService();
			facade.Init();
			return facade;
		}

		/// <summary>
		/// Starts file logging when validated settings enable it. Console logging remains usable if the file cannot be opened.
		/// </summary>
		public void Init() {
			lock (gate) {
				ObjectDisposedException.ThrowIf(disposed, this);
				if (initialized) throw new InvalidOperationException("Logger has already been initialized.");
				initialized = true;
				if (Settings?.LogToFiles == true) {
					FilePath = CoreLogger.StartLoggingToFile(Settings.ResolvedLogPath);
					ownsLogFile = true;
				}
			}
		}

		private void EnsureReady() {
			lock (gate) {
				ObjectDisposedException.ThrowIf(disposed, this);
				if (!initialized) throw new InvalidOperationException("Logger has not been initialized.");
			}
		}

		/// <summary>Stops the legacy logger's file logging if this service started it; it then writes to the console only.</summary>
		public void Dispose() {
			lock (gate) {
				disposed = true;
				if (ownsLogFile) Logger.StopLoggingToFile();
				ownsLogFile = false;
			}
		}

		/// <summary>Creates an indentation scope on the output sink or the legacy logger.</summary>
		public IDisposable Indent() {
			EnsureReady();
			if (output != null) return output.Indent();
			return PushLegacyIndentation();
		}

		/// <summary>Increases legacy indentation until the returned scope is disposed.</summary>
		internal static IDisposable PushLegacyIndentation() {
			string previous = Logger.indentation;
			Logger.indentation = previous + "\t";
			return new IndentationScope(previous);
		}

		private sealed class IndentationScope(string previous) : IDisposable {
			private bool disposed;

			public void Dispose() {
				if (disposed) return;
				Logger.indentation = previous;
				disposed = true;
			}
		}

		/// <summary>Forwards an entry to the test sink or the legacy logger.</summary>
		public void Emit(LogKind kind, object message, string file = null, int line = 0) {
			EnsureReady();
			if (output != null) {
				output.Emit(kind, message, file, line);
				return;
			}
			// Keep the legacy logger's formatting and file/line handling for each kind.
			switch (kind) {
				case LogKind.Line: Logger.StaticWriteLine(message); break;
				case LogKind.Fragment: Logger.Write(message as LogStr ?? LogStr.Raw(message)); break;
				case LogKind.FileOnly: Logger.Log(message?.ToString()); break;
				case LogKind.Debug: Logger.WriteDebug(message); break;
				case LogKind.Info: Logger.WriteInfo(true, message); break;
				case LogKind.Warning:
					if (file == null) Logger.WriteWarning(message); else Logger.WriteWarning(file, line, message);
					break;
				case LogKind.Error:
					if (file == null) Logger.WriteError(message); else Logger.WriteError(file, line, message);
					break;
				case LogKind.Critical:
					if (file == null) Logger.WriteCritical(message); else Logger.WriteCritical(file, line, message);
					break;
				case LogKind.Fatal:
					if (file == null) Logger.WriteFatal(message); else Logger.WriteFatal(file, line, message);
					break;
				default: throw new ArgumentOutOfRangeException(nameof(kind));
			}
		}
	}
}
