using System.ComponentModel;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.UoData {
	[IniSection("files")]
	public sealed record UoDataConfiguration : ICoreSettings {
		[Description("Path to the mul files")]
		public string MulPath { get; init; } = "../uo-files";

		[Description("Whether to load map and statics files and use them.")]
		public bool UseMap { get; init; } = true;

		[Description("Whether to use multi items...")]
		public bool UseMultiItems { get; init; } = true;

		[Description("If this is true/on/1, SteamEngine writes general information gathered from MUL files into the docs folder.")]
		public bool WriteMulDocsFiles { get; init; }

		[Description("Whether to read Bodyconv.def (a client file) in order to determine what character models lack defs (and then to write new ones for them to 'scripts/defaults/chardefs/newCharDefsFromMuls.def').")]
		public bool ReadBodyDefs { get; init; } = true;

		[Description("Path to the docs (Used when writing out some information from MUL files, like map tile info)")]
		public string DocsPath { get; init; } = "./docs/";

		[Description("Whether to generate missing scripts based on tiledata.")]
		public bool GenerateMissingDefs { get; init; }

		[Description("Path to the scripts folder")]
		public string ScriptsPath { get; init; } = Path.GetFullPath("./scripts/");

		/// <summary>Captures the legacy INI values used by the UO data catalogs.</summary>
		public static UoDataConfiguration FromGlobals() => new() {
			MulPath = Globals.MulPath,
			UseMap = Globals.UseMap,
			UseMultiItems = Globals.UseMultiItems,
			WriteMulDocsFiles = Globals.WriteMulDocsFiles,
			ReadBodyDefs = Globals.ReadBodyDefs,
			DocsPath = Globals.DocsPath,
			GenerateMissingDefs = Globals.GenerateMissingDefs,
			ScriptsPath = Globals.ScriptsPath
		};

		/// <summary>Checks the shared paths; each catalog checks its input files when loading.</summary>
		public void Validate() {
			if (string.IsNullOrWhiteSpace(MulPath)) {
				throw new SEException("The MulPath setting cannot be empty.");
			}
			if (WriteMulDocsFiles && string.IsNullOrWhiteSpace(DocsPath)) {
				throw new SEException("The DocsPath setting cannot be empty when WriteMulDocsFiles is enabled.");
			}
		}
	}
}
