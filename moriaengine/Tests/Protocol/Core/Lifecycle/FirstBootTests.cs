using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SteamEngine.Common;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core.Lifecycle {
	/// <summary>A GameCore's first boot in a folder without an INI. It runs in a temporary folder and needs no server pair.</summary>
	[Collection(FirstBootCollection.Name)]
	public class FirstBootTests {
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);
		private static readonly Regex ProblemRE = new Regex(@"\b(ERROR|WARNING|CRITICAL|FATAL):");

		/// <summary>
		/// A GameCore started without an INI writes defaults and exits before script compilation. The banner comes once,
		/// before the settings are loaded, so even this run shows which build wrote the file.
		/// </summary>
		[Fact]
		public async Task FirstBootWritesDefaultsAndExitsBeforeCompiling() {
			using var folder = new TempDirectory();
			Directory.CreateDirectory(Path.Combine(folder.Path, "scripts"));
			using var game = GameServerPairFixture.StartIsolatedGameCore(folder.Path);
			var stdout = game.StandardOutput.ReadToEndAsync();
			var stderr = game.StandardError.ReadToEndAsync();
			try {
				using var timeout = new CancellationTokenSource(Wait);
				await game.WaitForExitAsync(timeout.Token);
			} finally {
				GameServerPairFixture.TryKill(game);
			}

			string output = await stdout + await stderr;
			Assert.True(game.ExitCode == 0, output);
			Assert.Contains("has written a default 'steamengine.ini'", output);
			int banner = output.IndexOf("Starting SteamEngine (", StringComparison.Ordinal);
			Assert.True(banner >= 0 && banner < output.IndexOf("Loading settings...", StringComparison.Ordinal), output);
			Assert.Equal(banner, output.LastIndexOf("Starting SteamEngine (", StringComparison.Ordinal));
			Assert.DoesNotContain("Compiling scripts...", output);
			Assert.DoesNotContain("Init done.", output);
			Assert.DoesNotMatch(ProblemRE, output);
			var ini = new IniFile(Path.Combine(folder.Path, "steamengine.ini"));
			Assert.True(ini.FileExists);
			Assert.False(ini.GetSection("files").GetValue<bool>("generateMissingDefs"));
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public class FirstBootCollection {
		public const string Name = "FirstBoot";
	}
}
