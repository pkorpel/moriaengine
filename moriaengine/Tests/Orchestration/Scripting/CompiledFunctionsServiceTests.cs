using System;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.Orchestration.Scripting {
	// The only CompiledScriptHolder in the test assembly, so scanning it finds exactly this function.
	public sealed class SpikeFunction : CompiledScriptHolder {
		internal const string FunctionName = "di_spike_function";

		// Set by a test to make the constructor fail for a reason other than a duplicate name.
		internal static bool FailConstruction;

		public SpikeFunction()
			: base(FunctionName, "Test function of the steam function DI spike.") {
			if (FailConstruction) throw new InvalidOperationException("broken holder");
			this.RegisterAsFunction();
		}

		public override object Run(object self, ScriptArgs sa) => "ran";
	}

	[Collection(EngineCollection.Name)]
	public sealed class CompiledFunctionsServiceTests {
		private static readonly Type[] Scripts = [typeof(ScriptsClassManager), typeof(CompiledFunctionsService)];

		/// <summary>A script load registers the scanned holders in the core registry; unloading removes them.</summary>
		[Fact]
		public void LoadedFunctionsAreFoundAndRemovedOnUnload() {
			using var host = Host();
			var registry = Start(host);

			var loaded = host.LoadScripts<Root<CompiledFunctionsService>>(Scripts, allCandidates: false, ScriptsOfThisAssembly());
			Assert.IsType<ScriptLoadResult<Root<CompiledFunctionsService>>.Loaded>(loaded);
			var function = registry.Find(SpikeFunction.FunctionName);
			Assert.IsType<SpikeFunction>(function);
			Assert.Same(function, ScriptHolder.GetFunction(SpikeFunction.FunctionName.ToUpperInvariant()));
			Assert.Equal("ran", function.Run(null));

			host.UnloadScripts();
			Assert.Null(registry.Find(SpikeFunction.FunctionName));
		}

		/// <summary>The core's functions are registered at start and survive a script load and unload.</summary>
		[Fact]
		public void CoreFunctionsStayAcrossScriptReloads() {
			// Here the test assembly is a core assembly, so its holder belongs to the registry.
			using var host = Host(typeof(SpikeFunction).Assembly);
			var registry = Start(host);
			var function = Assert.IsType<SpikeFunction>(registry.Find(SpikeFunction.FunctionName));

			var loaded = host.LoadScripts<Root<CompiledFunctionsService>>(Scripts, allCandidates: false, new ScriptAssemblies([]));
			Assert.IsType<ScriptLoadResult<Root<CompiledFunctionsService>>.Loaded>(loaded);
			host.UnloadScripts();
			Assert.Same(function, registry.Find(SpikeFunction.FunctionName));

			host.Dispose();
			Assert.Null(ScriptHolder.GetFunction(SpikeFunction.FunctionName));
		}

		/// <summary>A duplicate is logged and skipped without failing the load or removing the earlier function.</summary>
		[Fact]
		public void DuplicateNameIsLoggedAndKeepsTheEarlierFunction() {
			var logger = new RecordingLogger();
			using var host = new ServiceOrchestrator([typeof(CoreClassManager), typeof(FunctionRegistry)],
				new CoreAssemblies([typeof(ScriptHolder).Assembly]), logger);
			var registry = Start(host);
			var earlier = new SpikeFunction();
			try {
				var result = host.LoadScripts<Root<CompiledFunctionsService>>(Scripts, allCandidates: false, ScriptsOfThisAssembly());

				Assert.IsType<ScriptLoadResult<Root<CompiledFunctionsService>>.Loaded>(result);
				Assert.Contains(logger.Entries, entry => entry.Kind == LogKind.Error
					&& entry.Display.Contains("already exists"));
				host.UnloadScripts();
				Assert.Same(earlier, registry.Find(SpikeFunction.FunctionName));
			} finally {
				registry.Remove(earlier);
			}
		}

		/// <summary>A holder failing for another reason fails the load, and nothing stays registered.</summary>
		[Fact]
		public void OtherConstructorFailureFailsTheLoad() {
			using var host = Host();
			var registry = Start(host);
			SpikeFunction.FailConstruction = true;
			try {
				var result = host.LoadScripts<Root<CompiledFunctionsService>>(Scripts, allCandidates: false, ScriptsOfThisAssembly());

				var failed = Assert.IsType<ScriptLoadResult<Root<CompiledFunctionsService>>.Failed>(result);
				Assert.Contains(failed.Errors, error => error.Exception is InvalidOperationException);
				Assert.Null(registry.Find(SpikeFunction.FunctionName));
			} finally {
				SpikeFunction.FailConstruction = false;
			}
		}

		private static ServiceOrchestrator Host(params System.Reflection.Assembly[] extraCore) =>
			new([typeof(CoreClassManager), typeof(FunctionRegistry)],
				new CoreAssemblies([typeof(ScriptHolder).Assembly, .. extraCore]), new RecordingLogger());

		private static FunctionRegistry Start(ServiceOrchestrator host) {
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			var result = host.Start<Root<FunctionRegistry>>(store, allCandidates: true);
			return Assert.IsType<StartupResult<Root<FunctionRegistry>>.Running>(result).Root.Service;
		}

		private static ScriptAssemblies ScriptsOfThisAssembly() => new([typeof(SpikeFunction).Assembly]);
	}
}
