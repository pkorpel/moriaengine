using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ExceptionServices;
using SteamEngine.CompiledScripts;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// Constructs one instance of every concrete <see cref="CompiledScriptHolder"/> in the loaded script assemblies,
	/// which registers it as a function, and removes exactly those instances when the scripts are unloaded. The
	/// core's holders belong to <see cref="FunctionRegistry"/> and stay.
	/// </summary>
	internal sealed class CompiledFunctionsService(ScriptsClassManager classes, FunctionRegistry registry, ILogger log) : IScriptService {
		private readonly List<ScriptHolder> holders = [];

		/// <summary>Constructs the holders, logging and skipping duplicate function names.</summary>
		public void Init() => CompiledHolders.Construct(classes.ConcreteScriptSubclassesOf<CompiledScriptHolder>(), holders, log);

		public void Dispose() {
			foreach (var holder in holders) registry.Remove(holder);
			holders.Clear();
		}
	}

	internal static class CompiledHolders {
		/// <summary>
		/// Constructs each holder type, whose constructor registers it, and adds every constructed holder to
		/// <paramref name="constructed"/> before the next one, so a failure leaves only what was registered there.
		/// </summary>
		internal static void Construct(IEnumerable<Type> types, List<ScriptHolder> constructed, ILogger log) {
			foreach (var type in types) {
				try {
					constructed.Add((ScriptHolder) Activator.CreateInstance(type, nonPublic: true));
				} catch (TargetInvocationException ex) when (ex.InnerException is ScriptHolder.FunctionAlreadyExistsException) {
					log.WriteError(type.FullName, ex.InnerException);
				} catch (TargetInvocationException ex) when (ex.InnerException != null) {
					ExceptionDispatchInfo.Throw(ex.InnerException);
				}
			}
		}
	}
}
