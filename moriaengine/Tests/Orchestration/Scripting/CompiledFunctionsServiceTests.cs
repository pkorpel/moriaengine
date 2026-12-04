using System;
using System.Linq;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Tests.Fixtures;
using Xunit;
using static SteamEngine.Tests.Orchestration.OrchestratorTestServices;

namespace SteamEngine.Tests.Orchestration.Scripting {
	// The only CompiledScriptHolder with a public parameterless constructor in the test assembly.
	public sealed class TestCompiledFunction : CompiledScriptHolder {
		internal const string FunctionName = "di_test_compiled_function";

		// Set by a test to make the constructor fail for a reason other than a duplicate name.
		internal static bool FailConstruction;

		public TestCompiledFunction()
			: base(FunctionName, "Test compiled function.") {
			if (FailConstruction) throw new InvalidOperationException("broken holder");
		}

		internal sealed class PrivateConstructorFunction<T> : CompiledScriptHolder {
			private PrivateConstructorFunction() : base("di_private_function", "Not eligible for discovery.") =>
				throw new InvalidOperationException("The private constructor must not run.");

			public override object Run(object self, ScriptArgs sa) => null;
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
			var function = registry.Find(TestCompiledFunction.FunctionName);
			Assert.IsType<TestCompiledFunction>(function);
			Assert.Same(function, Service<IFunctionRegistry>.I.Find(TestCompiledFunction.FunctionName.ToUpperInvariant()));
			Assert.Contains(function, ScriptHolder.AllFunctions);
			Assert.Equal("ran", function.Run(null));

			host.UnloadScripts();
			Assert.Null(registry.Find(TestCompiledFunction.FunctionName));
		}

		/// <summary>The core's functions are registered at start and survive a script load and unload.</summary>
		[Fact]
		public void CoreFunctionsStayAcrossScriptReloads() {
			// Here the test assembly is a core assembly, so its holder belongs to the registry.
			using var host = Host(typeof(TestCompiledFunction).Assembly);
			var registry = Start(host);
			var function = Assert.IsType<TestCompiledFunction>(registry.Find(TestCompiledFunction.FunctionName));

			var loaded = host.LoadScripts<Root<CompiledFunctionsService>>(Scripts, allCandidates: false, new ScriptAssemblies([]));
			Assert.IsType<ScriptLoadResult<Root<CompiledFunctionsService>>.Loaded>(loaded);
			host.UnloadScripts();
			Assert.Same(function, registry.Find(TestCompiledFunction.FunctionName));

			host.Dispose();
			Assert.Null(registry.Find(TestCompiledFunction.FunctionName));
			Assert.Throws<SEBugException>(() => Service<IFunctionRegistry>.I.Find(TestCompiledFunction.FunctionName));
		}

		/// <summary>Entries added to an isolated registry do not appear in the host or its legacy lookups.</summary>
		[Fact]
		public void EntriesBelongToTheirRegistryInstance() {
			using var host = Host();
			Start(host);
			using var isolated = new FunctionRegistry(new CoreClassManager(new CoreAssemblies([])), new RecordingLogger());
			var holder = new TestCompiledFunction();

			Assert.True(isolated.TryAdd(holder));
			Assert.Same(holder, isolated.Find(holder.Name));
			Assert.Null(Service<IFunctionRegistry>.I.Find(holder.Name));
		}

		/// <summary>A duplicate is logged and skipped without failing the load or removing the earlier function.</summary>
		[Fact]
		public void DuplicateNameIsLoggedAndKeepsTheEarlierFunction() {
			var logger = new RecordingLogger();
			using var host = new ServiceOrchestrator([typeof(CoreClassManager), typeof(FunctionRegistry)],
				new CoreAssemblies([typeof(ScriptHolder).Assembly]), logger);
			var registry = Start(host);
			var earlier = new TestCompiledFunction();
			Assert.True(registry.TryAdd(earlier));

			var result = host.LoadScripts<Root<CompiledFunctionsService>>(Scripts, allCandidates: false, ScriptsOfThisAssembly());

			Assert.IsType<ScriptLoadResult<Root<CompiledFunctionsService>>.Loaded>(result);
			Assert.Contains(logger.Entries, entry => entry.Kind == LogKind.Error
				&& entry.Display.Contains(TestCompiledFunction.FunctionName) && entry.Display.Contains("already exists"));
			host.UnloadScripts();
			Assert.Same(earlier, registry.Find(TestCompiledFunction.FunctionName));
		}

		/// <summary>A requested type without a public parameterless constructor reports which type is invalid.</summary>
		[Fact]
		public void MissingPublicConstructorIsAnError() {
			// Assembly discovery excludes the open generic; pass a closed type to construction explicitly.
			var type = typeof(TestCompiledFunction.PrivateConstructorFunction<int>);
			var error = Assert.Throws<SEException>(() => ClassManager.ConstructInstances<CompiledScriptHolder>([type]).ToArray());
			Assert.Contains(type.FullName, error.Message);
			Assert.Contains("public parameterless constructor", error.Message);
		}

		/// <summary>A holder failing for another reason fails the load without preventing a retry.</summary>
		[Fact]
		public void OtherConstructorFailureAllowsRetry() {
			using var host = Host();
			var registry = Start(host);
			TestCompiledFunction.FailConstruction = true;
			try {
				var result = host.LoadScripts<Root<CompiledFunctionsService>>(Scripts, allCandidates: false, ScriptsOfThisAssembly());

				var failed = Assert.IsType<ScriptLoadResult<Root<CompiledFunctionsService>>.Failed>(result);
				Assert.Contains(failed.Errors, error => error.Exception is InvalidOperationException);
				Assert.Null(registry.Find(TestCompiledFunction.FunctionName));
			} finally {
				TestCompiledFunction.FailConstruction = false;
			}

			var retried = host.LoadScripts<Root<CompiledFunctionsService>>(Scripts, allCandidates: false, ScriptsOfThisAssembly());
			Assert.IsType<ScriptLoadResult<Root<CompiledFunctionsService>>.Loaded>(retried);
			Assert.Equal("ran", registry.Find(TestCompiledFunction.FunctionName).Run(null));
		}

		private static ServiceOrchestrator Host(params System.Reflection.Assembly[] extraCore) =>
			new([typeof(CoreClassManager), typeof(FunctionRegistry)],
				new CoreAssemblies([typeof(ScriptHolder).Assembly, .. extraCore]), new RecordingLogger());

		private static IFunctionRegistry Start(ServiceOrchestrator host) {
			var store = new InMemoryConfigStore();
			store.WriteDefaults(new LoggerConfiguration { LogToFiles = false });
			var result = host.Start<Root<IFunctionRegistry>>(store, allCandidates: true);
			return Assert.IsType<StartupResult<Root<IFunctionRegistry>>.Running>(result).Root.Service;
		}

		private static ScriptAssemblies ScriptsOfThisAssembly() => new([typeof(TestCompiledFunction).Assembly]);
	}
}
