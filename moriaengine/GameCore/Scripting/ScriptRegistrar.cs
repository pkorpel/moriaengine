using System;
using System.Collections.Generic;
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
		/// Registers a trigger group (speech included) under its defname. A taken name is logged and returns false, and the
		/// earlier script stays.
		/// </summary>
		bool TryAddTriggerGroup(TriggerGroup group);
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
	/// Calls <see cref="IScriptBootstrap.Bootstrap"/> on the loaded script types, records what they register, and removes
	/// it when the scripts unload. Registers through the core catalogs without exposing them.
	/// </summary>
	internal sealed class ScriptRegistrar(IScriptsClassManager classes, ITriggerGroupCatalog triggerGroups, ILogger log) :
			IScriptService, IScriptRegistrar {
		private readonly List<TriggerGroup> addedTriggerGroups = [];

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

		public bool TryAddTriggerGroup(TriggerGroup group) {
			ArgumentNullException.ThrowIfNull(group);
			if (!triggerGroups.TryAdd(group)) {
				log.WriteError($"{group.GetType().FullName}: Script '{group.Defname}' already exists; Cannot create a TriggerGroup with the same name.");
				return false;
			}
			this.addedTriggerGroups.Add(group);
			return true;
		}

		/// <summary>Removes everything registered through this registrar, including after a partial load.</summary>
		public void Dispose() {
			foreach (var group in this.addedTriggerGroups) triggerGroups.Remove(group);
			this.addedTriggerGroups.Clear();
		}
	}
}
