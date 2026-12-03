using System;
using System.Collections.Generic;
using SteamEngine.Common;

namespace SteamEngine.Orchestration {
	/// <summary>A complete parsed replacement for one changed or newly added script file.</summary>
	internal sealed record ParsedScriptFile(string Filename, IReadOnlyList<PropsSection> Sections);

	/// <summary>
	/// A service that loads one or more section types of the <c>.scp</c>/<c>.def</c> script files. The loader parses
	/// each file once and hands every section to the handler of its type.
	/// </summary>
	internal interface IScriptSectionHandler {
		/// <summary>The lower-case header types this handler loads, such as <c>function</c>.</summary>
		IReadOnlyCollection<string> SectionTypes { get; }

		/// <summary>Whether the body of these sections is LScript code rather than <c>key=value</c> lines.</summary>
		bool StartsAsScript { get; }

		/// <summary>
		/// Loads one section of <paramref name="file"/>. Sections load one at a time: LScript compiling keeps static state. An invalid
		/// section throws; the loader logs it and goes on with the next section.
		/// </summary>
		void Load(string file, PropsSection section);

		/// <summary>Unloads what was loaded from <paramref name="file"/>, before the file is loaded again or because it is gone.</summary>
		void Unload(string file);

		/// <summary>Called once all changed files are loaded, at boot or after a resync.</summary>
		void LoadingFinished();
	}

	/// <summary>
	/// Loads the script files of one script load and dispatches their sections to the <see cref="IScriptSectionHandler"/>
	/// services. Skeleton: the dispatch is in place, reading the files is not.
	/// </summary>
	internal sealed class DraftScriptFileLoader : IScriptService {
		private readonly Dictionary<string, IScriptSectionHandler> handlersByType = new(StringComparer.OrdinalIgnoreCase);
		private readonly IReadOnlyList<IScriptSectionHandler> handlers;
		private readonly ILogger log;

		/// <summary>Maps each section type to its handler; two handlers of one type are a composition error.</summary>
		public DraftScriptFileLoader(IEnumerable<IScriptSectionHandler> handlers, ILogger log) {
			this.handlers = [.. handlers];
			this.log = log;
			foreach (var handler in this.handlers) {
				foreach (var type in handler.SectionTypes) {
					if (!handlersByType.TryAdd(type, handler)) {
						throw new SEException($"Section type '{type}' has two handlers: {handlersByType[type].GetType().Name} and {handler.GetType().Name}.");
					}
				}
			}
		}

		/// <summary>
		/// Will find the script files, load each with <see cref="LoadFile"/>, then call
		/// <see cref="FinishLoading"/>. Does nothing yet.
		/// </summary>
		public void Init() { }

		/// <summary>
		/// Applies a text resync within the current script lifetime. The caller supplies parsed added/changed files and
		/// deleted filenames, and must pause script execution for the operation. File discovery, change detection and
		/// parsing are outside this skeleton. Section failures are logged and skipped; this is not an atomic transaction.
		/// </summary>
		internal void Resync(IReadOnlyList<ParsedScriptFile> changedFiles, IReadOnlyList<string> deletedFiles) {
			ArgumentNullException.ThrowIfNull(changedFiles);
			ArgumentNullException.ThrowIfNull(deletedFiles);
			if (changedFiles.Count == 0 && deletedFiles.Count == 0) return;

			// Unload the entire affected set before loading, so functions can move between files without collisions.
			foreach (var file in changedFiles) UnloadFile(file.Filename);
			foreach (var file in deletedFiles) UnloadFile(file);

			// Unchanged files and the script services themselves stay alive.
			foreach (var file in changedFiles) LoadFile(file.Filename, file.Sections);
			FinishLoading();
		}

		/// <summary>Whether sections of <paramref name="type"/> start as code; the parser needs it before reading the body.</summary>
		internal bool StartsAsScript(string type) =>
			handlersByType.TryGetValue(type, out var handler) && handler.StartsAsScript;

		/// <summary>Loads every section of one parsed file, logging and skipping a section that fails or has no handler.</summary>
		internal void LoadFile(string file, IEnumerable<PropsSection> sections) {
			foreach (var section in sections) {
				if (string.IsNullOrEmpty(section.HeaderName) && StringComparer.OrdinalIgnoreCase.Equals(section.HeaderType, "eof")) {
					continue;
				}
				if (!handlersByType.TryGetValue(section.HeaderType, out var handler)) {
					log.WriteError("Unknown section " + LogStr.Ident(section.HeaderType), section.Filename, section.HeaderLine);
					continue;
				}
				try {
					handler.Load(file, section);
				} catch (FatalException) {
					throw;
				} catch (Exception e) {
					log.WriteError(e, section.Filename, section.HeaderLine);
				}
			}
		}

		/// <summary>Unloads what every handler loaded from <paramref name="file"/>.</summary>
		internal void UnloadFile(string file) {
			foreach (var handler in handlers) handler.Unload(file);
		}

		/// <summary>Tells every handler that the files of this load or resync are loaded.</summary>
		internal void FinishLoading() {
			foreach (var handler in handlers) handler.LoadingFinished();
		}

		// The handlers are services of the same load and are disposed by the orchestrator.
		public void Dispose() { }
	}
}
