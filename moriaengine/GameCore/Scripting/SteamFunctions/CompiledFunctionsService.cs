using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ExceptionServices;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting.SteamFunctions {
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
		/// Constructs each holder and records its registrations for generation cleanup. A failed constructor
		/// rolls back its own registrations before duplicate names are logged or other failures propagate.
		/// </summary>
		internal static void Construct(IEnumerable<Type> types, List<ScriptHolder> owned, ILogger log) {
			foreach (var type in types) {
				var constructor = type.GetConstructor(Type.EmptyTypes);
				if (constructor == null) continue;

				try {
					ScriptHolder.ConstructFunction(() => constructor.Invoke(null), owned);
				} catch (TargetInvocationException ex) when (ex.InnerException is ScriptHolder.FunctionAlreadyExistsException) {
					log.WriteError(type.FullName, ex.InnerException);
				} catch (TargetInvocationException ex) when (ex.InnerException != null) {
					ExceptionDispatchInfo.Throw(ex.InnerException);
				}
			}
		}
	}
}
