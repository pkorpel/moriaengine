using System;
using System.Diagnostics;

namespace SteamEngine.Common {
	public enum LogKind { Line, Fragment, FileOnly, Debug, Info, Warning, Error, Critical, Fatal }

	public interface ILogger {
		void Emit(LogKind kind, object message, string file = null, int line = 0);
		IDisposable Indent();

		void WriteLine(object message) => Emit(LogKind.Line, message);
		void Write(LogStr message) => Emit(LogKind.Fragment, message);
		void SetTitle(string title) => Write(LogStr.Title(title));
		void Log(string message) => Emit(LogKind.FileOnly, message);
		void WriteWarning(object message, string file = null, int line = 0) => Emit(LogKind.Warning, message, file, line);
		void WriteWarning(string context, Exception error) =>
			Emit(LogKind.Warning, LogStr.Concat(LogStr.Raw(context), LogStr.Raw(": "), LogStr.Raw(error)));
		void WriteError(object message, string file = null, int line = 0) => Emit(LogKind.Error, message, file, line);
		void WriteError(string context, Exception error) =>
			Emit(LogKind.Error, LogStr.Concat(LogStr.Raw(context), LogStr.Raw(": "), LogStr.Raw(error)));
		void WriteCritical(object message, string file = null, int line = 0) => Emit(LogKind.Critical, message, file, line);
		void WriteCritical(string context, Exception error) =>
			Emit(LogKind.Critical, LogStr.Concat(LogStr.Raw(context), LogStr.Raw(": "), LogStr.Raw(error)));
		void WriteFatal(object message, string file = null, int line = 0) => Emit(LogKind.Fatal, message, file, line);
	}

	public static class LoggerExtensions {
		[Conditional("DEBUG")]
		public static void WriteDebug(this ILogger logger, object message) => logger.Emit(LogKind.Debug, message);

		[Conditional("TRACE")]
		public static void WriteInfo(this ILogger logger, bool enabled, object message) {
			if (enabled) logger.Emit(LogKind.Info, message);
		}
	}
}
