using System;

namespace SteamEngine.Common {
	/// <summary>Forwards the logger contract to the process-wide logger.</summary>
	public sealed class LegacyLogger : ILogger {
		public IDisposable Indent() {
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

		/// <summary>Writes an entry using the process logger's formatting.</summary>
		public void Emit(LogKind kind, object message, string file = null, int line = 0) {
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
