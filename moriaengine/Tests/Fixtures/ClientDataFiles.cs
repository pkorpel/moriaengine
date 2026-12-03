using System;
using System.IO;

namespace SteamEngine.Tests.Fixtures {
	internal static class ClientDataFiles {
		/// <summary>Finds the checked-in UO client files from the test assembly's output directory.</summary>
		internal static string FindMulPath() {
			for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent) {
				string path = Path.Combine(directory.FullName, "uo-files");
				if (File.Exists(Path.Combine(path, "tiledata.mul"))) {
					return path;
				}
			}
			throw new DirectoryNotFoundException("Could not locate the repository's uo-files directory.");
		}
	}
}
