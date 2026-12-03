using System;
using System.ComponentModel;
using System.IO;
using SteamEngine.Orchestration;

namespace SteamEngine.Persistence {
	[IniSection("files")]
	public sealed record WorldSaveConfiguration : ICoreSettings {
		[Description("Path to the save files")]
		public string savePath { get; init; } = "./saves/";

		[Description("Minutes between automatic world saves, 0 turns them off. A GM's .nextsave says when the next one is due. Shutting down with .exit saves too, .exitnosave doesn't.")]
		public int autosaveMinutes { get; init; } = 60;

		internal int AutosaveIntervalMinutes => Math.Max(0, autosaveMinutes);

		/// <summary>Returns the absolute path where world snapshots are stored.</summary>
		public string GetResolvedSavePath() => Path.GetFullPath(savePath);

		public void Validate() {
			if (string.IsNullOrWhiteSpace(savePath)) throw new InvalidDataException($"{nameof(savePath)} is required.");
		}
	}
}
