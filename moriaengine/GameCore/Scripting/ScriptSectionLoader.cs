using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting {
	/// <summary>One script file, read and parsed, its sections not loaded yet.</summary>
	internal sealed record ParsedScriptFile(string Filename, IReadOnlyList<PropsSection> Sections);

	/// <summary>The two ways script files are loaded; each runs its own handler hooks.</summary>
	internal enum ScriptLoadingRoute {
		FullLoad,
		Resync
	}

	/// <summary>
	/// A service that loads one or more section types of the <c>.scp</c>/<c>.def</c> script files. The loader parses
	/// each file once and hands every section to the handler of its type.
	/// </summary>
	internal interface IScriptSectionHandler {
		/// <summary>The header types this handler loads, such as <c>function</c>; they are matched ignoring case.</summary>
		IReadOnlyCollection<string> SectionTypes { get; }

		/// <summary>Whether the body of these sections is LScript code rather than <c>key=value</c> lines.</summary>
		bool StartsAsScript(string sectionType);

		/// <summary>
		/// Loads one section of <paramref name="file"/>. Sections load one at a time: LScript compiling keeps static state. An invalid
		/// section throws; the loader logs it and goes on with the next section.
		/// </summary>
		void Load(string file, PropsSection section);

		/// <summary>
		/// Loads a section during region recovery (<see cref="IScriptSectionLoader.ReloadSections"/>) without recording it
		/// as loaded from <paramref name="file"/>. A handler whose sections are never recovered throws.
		/// </summary>
		void LoadForRecovery(string file, PropsSection section);

		/// <summary>Unloads what was loaded from <paramref name="file"/>, before the file is loaded again or because it is gone.</summary>
		void Unload(string file);

		/// <summary>Starts the handler-specific phase for a full load or a resync.</summary>
		void LoadingStarted(ScriptLoadingRoute route);

		/// <summary>Completes the handler-specific phase for a full load or a resync.</summary>
		void LoadingFinished(ScriptLoadingRoute route);
	}

	/// <summary>Parses script files and dispatches their sections to the <see cref="IScriptSectionHandler"/> of each type.</summary>
	internal interface IScriptSectionLoader : IScriptService {
		/// <summary>Reads and parses a whole file without loading any of it.</summary>
		ParsedScriptFile ReadFile(string filename);

		/// <summary>Loads parsed files between the route's start and finish hooks.</summary>
		void LoadFiles(IEnumerable<ParsedScriptFile> files, ScriptLoadingRoute route);

		/// <summary>Replaces changed files and unloads deleted ones, with the resync hooks.</summary>
		void Resync(IReadOnlyList<ParsedScriptFile> changedFiles, IReadOnlyList<string> deletedFiles);

		/// <summary>Loads again only the sections of <paramref name="type"/> from the given files, for region recovery.</summary>
		void ReloadSections(IEnumerable<string> fileNames, string type);
	}

	/// <summary>
	/// Loads the script files of one script load and dispatches their sections to the <see cref="IScriptSectionHandler"/>
	/// services. The section-type table is fixed when the loader is built.
	/// </summary>
	internal sealed class ScriptSectionLoader : IScriptSectionLoader {
		private readonly Dictionary<string, IScriptSectionHandler> handlersByType = new(StringComparer.OrdinalIgnoreCase);
		private readonly IReadOnlyList<IScriptSectionHandler> handlers;
		private readonly ILogger log;
		private bool published;

		/// <summary>Maps each section type to its handler; two handlers of one type are a composition error.</summary>
		public ScriptSectionLoader(IEnumerable<IScriptSectionHandler> handlers, ILogger log) {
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
		/// Reads a complete file and returns its sections without loading them, so a caller can read every replacement
		/// before unloading anything. Each section's body is parsed as code or as <c>key=value</c> lines, as its
		/// handler says.
		/// </summary>
		public ParsedScriptFile ReadFile(string filename) {
			string fullName = Path.GetFullPath(filename);
			using var stream = new StreamReader(fullName, Encoding.Default);
			var sections = PropsFileParser.Load(fullName, stream, this.StartsAsScript, false).ToArray();
			return new ParsedScriptFile(fullName, sections);
		}

		/// <summary>Publishes the loader for static callers (region recovery).</summary>
		public void Init() {
			Service<IScriptSectionLoader>.Register(this);
			this.published = true;
		}

		/// <summary>Loads a full set of parsed files with the route's lifecycle hooks.</summary>
		public void LoadFiles(IEnumerable<ParsedScriptFile> files, ScriptLoadingRoute route) {
			this.LoadingStarted(route);
			foreach (var file in files) this.LoadFile(file.Filename, file.Sections);
			this.FinishLoading(route);
		}

		/// <summary>
		/// Applies a text resync within the current script lifetime. The caller supplies parsed added/changed files and
		/// deleted filenames, and must pause script execution for the operation. Every affected file is unloaded first,
		/// so a section moved from one file to another finds its old owner already unloaded. Section failures are logged
		/// and skipped; this is not an atomic transaction.
		/// </summary>
		public void Resync(IReadOnlyList<ParsedScriptFile> changedFiles, IReadOnlyList<string> deletedFiles) {
			ArgumentNullException.ThrowIfNull(changedFiles);
			ArgumentNullException.ThrowIfNull(deletedFiles);
			if (changedFiles.Count == 0 && deletedFiles.Count == 0) return;

			// Unload the whole affected set before loading any of it.
			this.UnloadFiles(changedFiles.Select(file => file.Filename).Concat(deletedFiles));
			// Then load the replacements between the resync hooks.
			this.LoadingStarted(ScriptLoadingRoute.Resync);
			foreach (var file in changedFiles) this.LoadFile(file.Filename, file.Sections);
			this.FinishLoading(ScriptLoadingRoute.Resync);
		}

		/// <summary>Whether sections of <paramref name="type"/> start as code; the parser needs it before reading the body.</summary>
		internal bool StartsAsScript(string type) =>
			this.handlersByType.TryGetValue(type, out var handler) && handler.StartsAsScript(type);

		/// <summary>Loads every section of one parsed file, logging and skipping a section that fails or has no handler.</summary>
		private void LoadFile(string file, IEnumerable<PropsSection> sections) {
			file = Path.GetFullPath(file);
			foreach (var section in sections) {
				// A bare [eof] ends a file and loads nothing.
				if (string.IsNullOrEmpty(section.HeaderName) && StringComparer.OrdinalIgnoreCase.Equals(section.HeaderType, "eof")) {
					continue;
				}
				if (!handlersByType.TryGetValue(section.HeaderType, out var handler)) {
					log.WriteError("Unknown section " + LogStr.Ident(section), section.Filename, section.HeaderLine);
					continue;
				}
				this.LoadSection(handler, file, section);
			}
		}

		/// <summary>Unloads what every handler loaded from <paramref name="file"/>.</summary>
		internal void UnloadFile(string file) {
			file = Path.GetFullPath(file);
			foreach (var handler in this.handlers) handler.Unload(file);
		}

		/// <summary>Unloads each path once, after every replacement has been parsed.</summary>
		internal void UnloadFiles(IEnumerable<string> files) {
			foreach (var file in files.Distinct(StringComparer.Ordinal)) this.UnloadFile(file);
		}

		/// <summary>
		/// Reads the given files again and loads only their sections of <paramref name="type"/>, through the handler's
		/// recovery load: the sections don't become owned by their file, and no lifecycle hooks run. Used after a failed
		/// world load cleared what those sections made (the static regions). A file that can't be read is logged and skipped.
		/// </summary>
		public void ReloadSections(IEnumerable<string> fileNames, string type) {
			if (!this.handlersByType.TryGetValue(type, out var handler)) return;
			foreach (var fileName in fileNames) {
				try {
					// Only the sections of the requested type are loaded; everything else in the file is left alone.
					var file = this.ReadFile(fileName);
					foreach (var section in file.Sections) {
						if (StringComparer.OrdinalIgnoreCase.Equals(section.HeaderType, type)) {
							this.LoadSection(handler, file.Filename, section, forRecovery: true);
						}
					}
				} catch (FatalException) {
					throw;
				} catch (Exception e) {
					// Recovery runs from a failed world load: a script that went missing must not take the boot down.
					this.log.WriteError("Reloading " + type + " sections from " + fileName + " failed: " + e.Message);
				}
			}
		}

		/// <summary>Runs lifecycle hooks in handler order.</summary>
		internal void LoadingStarted(ScriptLoadingRoute route) {
			foreach (var handler in this.handlers) handler.LoadingStarted(route);
		}

		/// <summary>Runs lifecycle hooks in handler order.</summary>
		internal void FinishLoading(ScriptLoadingRoute route) {
			foreach (var handler in this.handlers) handler.LoadingFinished(route);
		}

		/// <summary>Removes the static registration. The handlers are services of the same load and are disposed by the orchestrator.</summary>
		public void Dispose() {
			if (this.published) {
				Service<IScriptSectionLoader>.Unregister(this);
				this.published = false;
			}
		}

		/// <summary>
		/// Loads one section through its handler, normally or for recovery. A failing section is logged with its file and
		/// line and skipped; only a <see cref="FatalException"/> stops the load.
		/// </summary>
		private void LoadSection(IScriptSectionHandler handler, string file, PropsSection section, bool forRecovery = false) {
			try {
				if (forRecovery) handler.LoadForRecovery(file, section);
				else handler.Load(file, section);
			} catch (FatalException) {
				throw;
			} catch (Exception e) {
				this.log.WriteError(e, section.Filename, section.HeaderLine);
			}
		}
	}
}
