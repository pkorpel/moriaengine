using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using SteamEngine.Orchestration;
using SteamEngine.Scripting.TriggerGroups;

namespace SteamEngine.Scripting {
	/// <summary>
	/// What a script type's <see cref="IScriptBootstrap.Bootstrap"/> registers its scripts with. Everything registered
	/// here belongs to the loaded scripts and is removed when they unload.
	/// </summary>
	public interface IScriptRegistrar {
		/// <summary>
		/// Registers a trigger group, including speech, under its defname. A taken name throws.
		/// </summary>
		void Register(TriggerGroup group);
	}

	/// <summary>
	/// A script type that registers scripts it constructs itself, such as several named instances of one class. The
	/// registrar calls <see cref="Bootstrap"/> once per script load, on each type that implements it itself.
	/// </summary>
	public interface IScriptBootstrap {
		/// <summary>Constructs this type's scripts and registers them with <paramref name="registrar"/>.</summary>
		static abstract void Bootstrap(IScriptRegistrar registrar);
	}

	/// <summary>
	/// Calls <see cref="IScriptBootstrap.Bootstrap"/> on loaded script types and forwards registrations to their owners.
	/// </summary>
	internal sealed class ScriptRegistrar(IScriptsClassManager classes, ICompiledTriggerGroupsRegistrar triggerGroups) :
			IScriptService, IScriptRegistrar {

		/// <summary>
		/// Bootstraps every script type that implements <see cref="IScriptBootstrap"/> itself. A type that only inherits
		/// the implementation is skipped, so the implementing type's registrations run once. An exception fails the load.
		/// </summary>
		public void Init() {
			foreach (var type in classes.ScriptTypes) {
				if (type.IsInterface || type.ContainsGenericParameters || !typeof(IScriptBootstrap).IsAssignableFrom(type)) continue;

				// The interface map gives the implementing method, including an explicit implementation.
				var bootstrap = type.GetInterfaceMap(typeof(IScriptBootstrap)).TargetMethods.Single();
				if (bootstrap.DeclaringType != type) continue;

				// Static fields such as defs made in code exist before Bootstrap runs, as for the parameterless Bootstrap().
				RuntimeHelpers.RunClassConstructor(type.TypeHandle);
				bootstrap.Invoke(null, BindingFlags.DoNotWrapExceptions, null, [this], null);
			}
		}

		public void Register(TriggerGroup group) => triggerGroups.Register(group);

		public void Dispose() { }
	}
}
