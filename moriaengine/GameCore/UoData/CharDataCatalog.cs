using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.UoData {
	public interface ICharDataCatalog {
		IReadOnlyList<int> BodyModels { get; }
		void GenerateMissingDefs();
	}

	/// <summary>Owns the character body models listed in Bodyconv.def.</summary>
	public sealed class CharDataCatalog : ICharDataCatalog, ICoreService, IDisposable {
		private const string BodyconvFileName = "Bodyconv.def";

		private readonly UoDataConfiguration settings;
		private readonly ILogger log;
		private IReadOnlyList<int> bodyModels;
		private bool disposed;

		internal CharDataCatalog(UoDataConfiguration settings, ILogger log) {
			this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
			this.log = log ?? throw new ArgumentNullException(nameof(log));
		}

		/// <summary>Starts the catalog with the supplied settings and returns it to the caller that owns shutdown.</summary>
		internal static CharDataCatalog LegacyInit(UoDataConfiguration settings) {
			var catalog = new CharDataCatalog(settings, LoggerService.CreateLegacyFacade());
			catalog.Init();
			return catalog;
		}

		/// <summary>
		/// Reads the body models when the ReadBodyDefs setting is on, then publishes the catalog. A missing file is
		/// logged and leaves the catalog empty.
		/// </summary>
		public void Init() {
			ObjectDisposedException.ThrowIf(disposed, this);
			if (bodyModels != null) throw new SEBugException("CharDataCatalog has already been initialized.");

			bodyModels = Load();
			Service<ICharDataCatalog>.Register(this);
		}

		/// <summary>Each body model of Bodyconv.def once, in file order.</summary>
		public IReadOnlyList<int> BodyModels {
			get {
				ObjectDisposedException.ThrowIf(disposed, this);
				if (bodyModels == null) throw new SEBugException("CharDataCatalog has not been initialized.");
				return bodyModels;
			}
		}

		/// <summary>
		/// Writes a basic chardef for each body model that has no chardef in the scripts. It runs apart from
		/// <see cref="Init"/> because it needs the loaded script defs.
		/// </summary>
		public void GenerateMissingDefs() {
			var models = BodyModels;
			if (models.Count == 0) {
				return;
			}

			string chardefsPath = Tools.CombineMultiplePaths(settings.ScriptsPath, "defaults", "chardefs");
			Tools.EnsureDirectory(chardefsPath, true);
			Console.WriteLine("Checking " + LogStr.File("Bodyconv.def") + " to find character models for which we lack chardefs.");
			int numWritten = 0;
			using (StreamWriter scr = File.AppendText(Path.Combine(chardefsPath, "newCharDefsFromMuls.def"))) {
				foreach (int model in models) {
					if (ThingDef.FindCharDef(model) != null) {
						continue;
					}
					if (numWritten == 0) {
						scr.WriteLine("\n\n\n//-------------- Written " + DateTime.Now + " --------------//\n");
					}
					numWritten++;
					scr.WriteLine("");
					scr.WriteLine("[Character 0x" + model.ToString("x", CultureInfo.InvariantCulture) + "]");
					scr.WriteLine("model=0x" + model.ToString("x", CultureInfo.InvariantCulture));
					scr.WriteLine("name=Unknown");
				}
			}
			if (numWritten > 0) {
				Console.WriteLine("Wrote " + numWritten + " basic chardefs (for which there were no chardefs in the scripts), to " + Path.Combine(chardefsPath, "newCharDefsFromMuls.def") + ".");
			}
		}

		/// <summary>Unpublishes the catalog without disposing the injected logger.</summary>
		public void Dispose() {
			Service<ICharDataCatalog>.Unregister(this);
			disposed = true;
			bodyModels = null;
		}

		private IReadOnlyList<int> Load() {
			if (!settings.ReadBodyDefs) {
				return [];
			}
			string path = Path.Combine(settings.MulPath, BodyconvFileName);
			if (!File.Exists(path)) {
				log.WriteCritical("Unable to locate " + BodyconvFileName + ".");
				return [];
			}
			using var reader = new StreamReader(path);
			return ReadBodyconvModels(reader);
		}

		/// <summary>
		/// Returns each body model of Bodyconv.def once, in file order. Only 4-column lines name a model; the
		/// older client's file has 2 columns and no model to add (#937).
		/// </summary>
		internal static List<int> ReadBodyconvModels(TextReader reader) {
			var seen = new HashSet<int>();
			var models = new List<int>();
			string line;
			while ((line = reader.ReadLine()) != null) {
				int comment = line.IndexOf('#');
				if (comment > -1) {
					line = line.Substring(0, comment);
				}
				line = line.Trim();
				if (line.Length == 0) {
					continue;
				}
				string[] args = Utility.SplitSphereString(line, true);
				if (args.Length != 4) {
					continue;
				}
				int model = ConvertTools.ParseInt32(args[0]);
				if (seen.Add(model)) {
					models.Add(model);
				}
			}
			return models;
		}
	}
}
