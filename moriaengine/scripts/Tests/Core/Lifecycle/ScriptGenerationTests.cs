using System;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.CompiledScripts {
	public static class ScriptGenerationTests {
		[SteamFunction]
		public static void TestScriptGenerationFunction(Character self) {
			var legacy = Service<IFunctionRegistry>.I.Find("f_test_script_generation");
			var resynced = Service<IFunctionRegistry>.I.Find("f_test_script_generation_resync");
			string resyncedValue = resynced == null ? "missing" : resynced.IsUnloaded ? "unloaded" : resynced.Run(self)?.ToString();
			Console.WriteLine("SCRIPT_GENERATION_FUNCTION: legacy=" + legacy?.Run(self) + " resync=" + resyncedValue +
				" assembly=" + typeof(ScriptGenerationTests).Assembly.GetName().Name + " |");
		}

		[SteamFunction]
		public static void TestScriptGenerationResync() {
			Globals.Resync();
			Console.WriteLine("SCRIPT_GENERATION_RESYNC: complete");
		}
	}

	internal sealed class TestScriptGenerationService : IScriptService {
		/// <summary>Lets the protocol fixture fail this generation without editing the script sources.</summary>
		public void Init() {
			if (Environment.GetEnvironmentVariable(TestHarness.CommandsVariable) != "1") {
				return;
			}
			string parent = Environment.GetEnvironmentVariable(ParentProcessWatchdog.EnvironmentVariable);
			if (!string.IsNullOrEmpty(parent) &&
					File.Exists(Path.Combine(Path.GetTempPath(), $"moria-script-generation-fail-{parent}"))) {
				throw new InvalidOperationException("SCRIPT_GENERATION_SERVICE: forced failure");
			}
			Report("started");
		}

		public void Dispose() => Report("disposed");

		private static void Report(string step) {
			if (Environment.GetEnvironmentVariable(TestHarness.CommandsVariable) == "1") {
				Console.WriteLine("SCRIPT_GENERATION_SERVICE: " + step);
			}
		}
	}
}
