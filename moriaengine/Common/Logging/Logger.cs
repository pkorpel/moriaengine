/*
	This program is free software; you can redistribute it and/or modify
	it under the terms of the GNU General Public License as published by
	the Free Software Foundation; either version 2 of the License, or
	(at your option) any later version.

	This program is distributed in the hope that it will be useful,
	but WITHOUT ANY WARRANTY; without even the implied warranty of
	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
	GNU General Public License for more details.

	You should have received a copy of the GNU General Public License
	along with this program; if not, write to the Free Software
	Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA  02111-1307  USA
	Or visit http://www.gnu.org/copyleft/gpl.html
*/

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security;
using System.Text;

namespace SteamEngine.Common {
	public delegate void StringToSendEventHandler(string data);

	public class Logger : TextWriter, ILogger {
		static readonly TextWriter console;
		static TextWriter file;
		static DateTime filedate;
		static Logger instance;

		[SuppressMessage("Microsoft.Usage", "CA2211:NonConstantFieldsShouldNotBeVisible")]
		public static string indentation = "";

		private const string timeFormat = "HH:mm:ss";

		//#815 - lock order: Console.Out before lockObject. Console.Out is this logger wrapped in .NET's
		//synchronized TextWriter, which locks itself around every call (so Console.WriteLine already
		//holds it when it gets to our WriteLine), and on Unix .NET's console stream locks Console.Out
		//again while writing (ConsolePal.UpdatedCachedCursorPosition). Taking lockObject first and then
		//writing to the console was the opposite order - two threads logging at once deadlocked.
		private static readonly object lockObject = new object();

		[SuppressMessage("Microsoft.Design", "CA1009:DeclareEventHandlersCorrectly")]
		public static event StringToSendEventHandler OnConsoleWriteLine;
		[SuppressMessage("Microsoft.Design", "CA1009:DeclareEventHandlersCorrectly")]
		public static event StringToSendEventHandler OnConsoleWrite;

		static Logger() {
			// Keep the original output and one console adapter even when a file logger takes over.
			console = Console.Out;
			instance = new Logger();
			var writer = Synchronized(instance);
			Console.SetOut(writer);
			Console.SetError(writer);
		}

		protected Logger() : base(CultureInfo.InvariantCulture) { }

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

		//Used by Statistics.cs to output pretty messages.
		public static void WriteLogStr(LogStr data) {
			WriteLine(data);
		}

		public static void Show(string comment, object toshow) {
			StaticWriteLine(comment + " : " + Tools.ObjToString(toshow));
		}
		public static void Show(object toshow) {
			StaticWriteLine(Tools.ObjToString(toshow));
		}

		#region WriteFatal
		public static void WriteFatal(string file, object line, object data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteFatal(string file, object line, string data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteFatal(string file, object line, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteFatal(string file, object line, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteFatal(string file, object line, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteFatal(LogStr msg, object data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteFatal(LogStr msg, string data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteFatal(LogStr msg, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteFatal(LogStr msg, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteFatal(LogStr msg, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteFatal(string msg, object data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteFatal(string msg, string data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteFatal(string msg, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteFatal(string msg, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteFatal(string msg, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteFatal(object data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), ErrText(data)));
		}

		public static void WriteFatal(string data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), ErrText(data)));
		}

		public static void WriteFatal(LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), ErrText(data)));
		}

		public static void WriteFatal(Exception data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), ErrText(data)));
		}

		public static void WriteFatal(StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Fatal("FATAL: "), ErrText(data)));
		}

		#endregion WriteFatal

		#region WriteCritical
		public static void WriteCritical(string file, object line, object data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteCritical(string file, object line, string data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteCritical(string file, object line, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteCritical(string file, object line, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteCritical(string file, object line, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteCritical(LogStr msg, object data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteCritical(LogStr msg, string data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteCritical(LogStr msg, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteCritical(LogStr msg, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteCritical(LogStr msg, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteCritical(string msg, object data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteCritical(string msg, string data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteCritical(string msg, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteCritical(string msg, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteCritical(string msg, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteCritical(object data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), ErrText(data)));
		}

		public static void WriteCritical(string data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), ErrText(data)));
		}

		public static void WriteCritical(LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), ErrText(data)));
		}

		public static void WriteCritical(Exception data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), ErrText(data)));
		}

		public static void WriteCritical(StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Critical("CRITICAL: "), ErrText(data)));
		}

		#endregion WriteCritical

		#region WriteError
		public static void WriteError(string file, object line, object data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteError(string file, object line, string data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteError(string file, object line, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteError(string file, object line, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteError(string file, object line, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteError(LogStr msg, object data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteError(LogStr msg, string data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteError(LogStr msg, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteError(LogStr msg, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteError(LogStr msg, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteError(string msg, object data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteError(string msg, string data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteError(string msg, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteError(string msg, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteError(string msg, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteError(object data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), ErrText(data)));
		}

		public static void WriteError(string data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), ErrText(data)));
		}

		public static void WriteError(LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), ErrText(data)));
		}

		public static void WriteError(Exception data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), ErrText(data)));
		}

		public static void WriteError(StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Error("ERROR: "), ErrText(data)));
		}

		#endregion WriteError

		#region WriteWarning
		public static void WriteWarning(string file, object line, object data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteWarning(string file, object line, string data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteWarning(string file, object line, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteWarning(string file, object line, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteWarning(string file, object line, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), LogStrFileLine(file, line), ErrText(data)));
		}

		public static void WriteWarning(LogStr msg, object data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteWarning(LogStr msg, string data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteWarning(LogStr msg, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteWarning(LogStr msg, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteWarning(LogStr msg, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), msg, LogStr.Raw(": "), ErrText(data)));
		}

		public static void WriteWarning(string msg, object data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteWarning(string msg, string data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteWarning(string msg, LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteWarning(string msg, Exception data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteWarning(string msg, StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), LogStr.Raw(msg + ": "), ErrText(data)));
		}

		public static void WriteWarning(object data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), ErrText(data)));
		}

		public static void WriteWarning(string data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), ErrText(data)));
		}

		public static void WriteWarning(LogStr data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), ErrText(data)));
		}

		public static void WriteWarning(Exception data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), ErrText(data)));
		}

		public static void WriteWarning(StackTrace data) {
			WriteLine(LogStr.Concat(LogStr.Warning("WARNING: "), ErrText(data)));
		}

		#endregion WriteWarning

		#region WriteDebug
		[Conditional("DEBUG")]
		public static void WriteDebug(object data) {
			WriteLine(LogStr.Debug("(D) " + ErrText(data)));
		}

		[Conditional("DEBUG")]
		public static void WriteDebug(string data) {
			WriteLine(LogStr.Debug("(D) " + ErrText(data)));
		}

		[Conditional("DEBUG")]
		public static void WriteDebug(LogStr data) {
			WriteLine(LogStr.Debug("(D) " + ErrText(data)));
		}

		[Conditional("DEBUG")]
		public static void WriteDebug(Exception data) {
			WriteLine(LogStr.Debug("(D) " + ErrText(data)));
		}

		[Conditional("DEBUG")]
		public static void WriteDebug(StackTrace data) {
			WriteLine(LogStr.Debug("(D) " + ErrText(data)));
		}
		#endregion WriteDebug

		#region WriteInfo
		//An informational message, intended for use with something like: bool GameConnTracingOn = TagMath.GetBool(ConfigurationSettings.AppSettings["GameConn Tracing"]));
		//And something in the app config file like:
		//<appdata>
		//	<add key="GameConn Tracing" value="on" />
		//</appdata>
		[Conditional("TRACE")]
		public static void WriteInfo(bool ifTrue, object txt) {
			if (ifTrue) {
				WriteLine("Info: " + LogStr.Highlight(txt));
			}
		}
		[Conditional("TRACE")]
		public static void WriteInfo(bool ifTrue, string txt) {
			if (ifTrue) {
				WriteLine("Info: " + LogStr.Highlight(ErrText(txt)));
			}
		}
		[Conditional("TRACE")]
		public static void WriteInfo(bool ifTrue, LogStr txt) {
			if (ifTrue) {
				WriteLine("Info: " + LogStr.Highlight(txt));
			}
		}
		[Conditional("TRACE")]
		public static void WriteInfo(bool ifTrue, Exception txt) {
			if (ifTrue) {
				WriteLine("Info: " + LogStr.Highlight(ErrText(txt)));
			}
		}
		[Conditional("TRACE")]
		public static void WriteInfo(bool ifTrue, StackTrace txt) {
			if (ifTrue) {
				WriteLine("Info: " + LogStr.Highlight(txt));
			}
		}
		#endregion WriteInfo

		#region ErrText
		private static LogStr ErrText(object data) {
			Exception e = data as Exception;
			if (e != null) {
				return ErrText(e);
			}
			LogStr ls = data as LogStr;
			if (ls != null) {
				return ErrText(ls);
			}
			StackTrace stackTrace = data as StackTrace;
			if (stackTrace != null) {
				return ErrText(stackTrace);
			}
			return ErrText(string.Concat(data));
		}

		private static LogStr ErrText(LogStr data) {
			return data;
		}

		private static LogStr ErrText(string data) {
			return LogStr.Raw(data);
		}

		private static LogStr ErrText(Exception e)
		{
			if (e != null) {
				LogStrBuilder builder = new LogStrBuilder();
				string str = "\t";
				RenderException(ref str, builder, e);
				return builder.ToLogStr();
			}
			return LogStr.Raw("");
		}

		public static LogStr ErrText(StackTrace stackTrace)
		{
			if (stackTrace != null) {
				LogStrBuilder builder = new LogStrBuilder();
				RenderStackTrace("\t", builder, stackTrace);
				return builder.ToLogStr();
			}
			return LogStr.Raw("");
		}

		internal static void RenderException(ref string leftPad, LogStrBuilder builder, Exception e) {
			Exception innerEx = e.InnerException;
			if (innerEx != null) {
				RenderException(ref leftPad, builder, innerEx);
				//builder.Append(Environment.NewLine);
				//builder.Append(leftPad);
				builder.Append(" ---> ");
			}
			
			SEException see = e as SEException;
			if (see != null) {
				builder.Append(see.NiceMessage);
			} else {
				builder.Append(e.Message);
			}
			
			StackTrace trace = new StackTrace(e, true);
			RenderStackTrace(leftPad, builder, trace);
			leftPad += "\t";
		}

		private static void RenderStackTrace(string leftPad, LogStrBuilder builder, StackTrace trace) {
			int n = trace.FrameCount;
			
			for (int i = 0; i < n; i++) {
				StackFrame frame = trace.GetFrame(i);
				MethodBase methodBase = frame.GetMethod();
				if (methodBase != null) {
					builder.Append(Environment.NewLine);
					builder.Append(leftPad);
					builder.Append("at ");
					
					Type declaringType = methodBase.DeclaringType;
					if (declaringType != null) {
						builder.Append(Tools.TypeToString(declaringType));
						builder.Append(".");
					}
					builder.Append(methodBase.Name);
					
					MethodInfo method = methodBase as MethodInfo;
					if ((method != null) && method.IsGenericMethod) {
						Type[] genericArguments = method.GetGenericArguments();
						builder.Append("<");
						int index = 0;
						bool displayComma = true;
						while (index < genericArguments.Length) {
							if (!displayComma) {
								builder.Append(",");
							} else {
								displayComma = false;
							}
							builder.Append(Tools.TypeToString(genericArguments[index]));
							index++;
						}
						builder.Append(">");
					}
					builder.Append("(");
					ParameterInfo[] parameters = methodBase.GetParameters();
					bool commaDisplayed = true;
					for (int j = 0; j < parameters.Length; j++) {
						if (!commaDisplayed) {
							builder.Append(", ");
						} else {
							commaDisplayed = false;
						}
						string name = "<UnknownType>";
						if (parameters[j].ParameterType != null) {
							name = Tools.TypeToString(parameters[j].ParameterType);
						}
						builder.Append(name + " " + parameters[j].Name);
					}
					builder.Append(") ");
					
					if (frame.GetILOffset() != -1) {
						string fileName = null;
						try {
							fileName = frame.GetFileName();
						} catch (SecurityException) {
						}
						if (fileName != null) {
							builder.Append(' ');
							builder.Append(LogStr.FileLine(fileName, frame.GetFileLineNumber()));
						}
					}
				}
			}
		}

		[SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes")]
		public static LogStr LogStrFileLine(string file, object line) {
			try {
				int lineInt = Convert.ToInt32(line, CultureInfo.InvariantCulture);
				return LogStr.FileLine(file, lineInt);
			} catch {
			}
			return LogStr.Raw(FileString(file, line));
		}

		static string FileString(string filename, object line) {
			return "(" + filename + ", " + line + ") ";
		}
		#endregion ErrText

		public static void SetTitle(string title) {
			Write(LogStr.Title(title));
		}

		/// <summary>Opens the supplied logger's file and selects that logger for file rotation.</summary>
		protected static string OpenFile(Logger fileLogger) {
			lock (Console.Out)
			lock (lockObject) {
				if (file != null) throw new InvalidOperationException("The log file is already open.");
				return OpenFileLocked(fileLogger);
			}
		}

		/// <summary>Opens and initializes the writer before publishing it to the logging paths.</summary>
		private static string OpenFileLocked(Logger fileLogger) {
			string pathname = fileLogger.GetFilepath();
			string dirname = Path.GetDirectoryName(pathname);
			Tools.EnsureDirectory(dirname, true);
			StreamWriter opened = null;
			try {
				opened = File.AppendText(pathname);
				opened.WriteLine("Log file open");
				opened.Flush();
				WriteConsoleLine("");
				WriteConsoleLine("");
				WriteConsoleLine("Log file open - " + pathname);
				filedate = DateTime.Today;
				instance = fileLogger;
				file = opened;
				opened = null;
				return pathname;
			} catch (Exception e) when (e is IOException or UnauthorizedAccessException) {
				throw new ShowMessageAndExitException("Unable to open log file - SteamEngine is already running? (" + e.Message + ")", "This is NOT an Error -9! *wink*");
			} finally {
				opened?.Dispose();
			}
		}

		private static void WriteConsoleLine(string text) {
			console.WriteLine(text);
			OnConsoleWriteLine?.Invoke(text);
		}

		/// <summary>Stops writing lines to the log file; from then on they are written to the console only.</summary>
		public static void StopLoggingToFile() {
			lock (lockObject) {
				CloseFileLocked();
			}
		}

		private static void CloseFileLocked() {
			var opened = file;
			file = null;
			opened?.Dispose();
		}

		[SuppressMessage("Microsoft.Design", "CA1024:UsePropertiesWhereAppropriate")]
		protected virtual string GetFilepath() => throw new InvalidOperationException("A console-only logger has no file path.");

		static void Rotate() {
			file.Flush();
			if (filedate != DateTime.Today) {
				CloseFileLocked();
				OpenFileLocked(instance);
			}
		}

		//method: Log
		//similar to WriteLine, only it does not show the string on the console - 
		//it only writes it to file
		public static void Log(string data) {
			lock (Console.Out)
			lock (lockObject) {
				if (file != null) {
					file.WriteLine(DateTime.Now.ToString(timeFormat, CultureInfo.InvariantCulture) + ": " + data);
					Rotate();
				}
			}
		}

		public static void StaticWriteLine(object value) {
			WriteLine(ErrText(value));
		}

		public override void WriteLine(string value) {
			lock (Console.Out) //#815 lock order, see lockObject
			lock (lockObject) {
				string printline = string.Concat(DateTime.Now.ToString(timeFormat, CultureInfo.InvariantCulture), ": ", indentation, value);
				console.WriteLine(printline);
				if (OnConsoleWriteLine != null) {
					OnConsoleWriteLine(printline);
				}
				if (file != null) {
					file.WriteLine(printline);
					Rotate();
				}
			}
		}

		public override void WriteLine(object value) {
			WriteLine(ErrText(value));
		}

		public static void WriteLine(LogStr value) {
			lock (Console.Out) //#815 lock order, see lockObject
			lock (lockObject) {
				LogStr printline = LogStr.Concat((LogStr) DateTime.Now.ToString(timeFormat, CultureInfo.InvariantCulture), (LogStr) ": ", (LogStr) indentation, value);
				console.WriteLine(printline.RawString);
				if (OnConsoleWriteLine != null) {
					OnConsoleWriteLine(printline.NiceString);
				}
				if (file != null) {
					file.WriteLine(printline.RawString);
					Rotate();
				}
			}
		}

		public override void Write(string value) {
			lock (Console.Out) //#815 lock order, see lockObject
			lock (lockObject) {
				console.Write(value);
				if (OnConsoleWrite != null) {
					OnConsoleWrite(value);
				}
				if (file != null) {
					file.Write(value);
					Rotate();
				}
			}
		}

		public override void Write(object value) {
			Write(ErrText(value));
		}

		[SuppressMessage("Microsoft.Design", "CA1062:ValidateArgumentsOfPublicMethods")]
		public static void Write(LogStr value) {
			lock (Console.Out) //#815 lock order, see lockObject
			lock (lockObject) {
				console.Write(value.RawString);
				if (OnConsoleWrite != null) {
					OnConsoleWrite(value.NiceString);
				}
				if (file != null) {
					file.Write(value.RawString);
					Rotate();
				}
			}
		}

		public override Encoding Encoding {
			//they made me override it
			get { return (null); }
		}
	}
}
