using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting {
	// The assemblies of the core, given to the host as an external.
	internal sealed record CoreAssemblies(IReadOnlyList<Assembly> Assemblies);

	// The assemblies of one script load, given to LoadScripts as a load external.
	internal sealed record ScriptAssemblies(IReadOnlyList<Assembly> Assemblies);

	internal interface ICoreClassManager {
		/// <summary>All types discovered in the core assemblies.</summary>
		IReadOnlyList<Type> Types { get; }

		/// <summary>Returns the concrete, non-generic core types derived from <typeparamref name="T"/>.</summary>
		IEnumerable<Type> ConcreteSubclassesOf<T>();
	}

	internal interface IScriptsClassManager {
		/// <summary>All types of this script load's assemblies, without the core types.</summary>
		IReadOnlyList<Type> ScriptTypes { get; }

		/// <summary>Returns the concrete, non-generic types derived from <typeparamref name="T"/> in this script load.</summary>
		IEnumerable<Type> ConcreteScriptSubclassesOf<T>();
	}

	/// <summary>Knows the types of the core assemblies, scanned by reflection.</summary>
	internal sealed class CoreClassManager(CoreAssemblies assemblies) : ICoreService, ICoreClassManager {
		public IReadOnlyList<Type> Types { get; private set; } = [];

		public void Init() => Types = assemblies.Assemblies.SelectMany(a => a.GetTypes()).ToList();

		/// <summary>The concrete, non-generic core types deriving from <typeparamref name="T"/>.</summary>
		public IEnumerable<Type> ConcreteSubclassesOf<T>() => ConcreteSubclassesOf<T>(Types);

		internal static IEnumerable<Type> ConcreteSubclassesOf<T>(IEnumerable<Type> types) =>
			types.Where(t => t.IsSubclassOf(typeof(T)) && !t.IsAbstract && !t.ContainsGenericParameters);
	}

	/// <summary>
	/// Knows the types of the core and of the loaded script assemblies, scanned by reflection, so hand-written types
	/// are found as well as generated ones.
	/// </summary>
	internal sealed class ScriptsClassManager(ICoreClassManager core, ScriptAssemblies assemblies) : IScriptService, IScriptsClassManager {
		/// <summary>The types of this load's script assemblies only.</summary>
		public IReadOnlyList<Type> ScriptTypes { get; private set; } = [];

		/// <summary>The core types followed by the script types.</summary>
		public IEnumerable<Type> Types => core.Types.Concat(ScriptTypes);

		public void Init() => ScriptTypes = assemblies.Assemblies.SelectMany(a => a.GetTypes()).ToList();

		/// <summary>The concrete, non-generic script types deriving from <typeparamref name="T"/>; core types are left out.</summary>
		public IEnumerable<Type> ConcreteScriptSubclassesOf<T>() => CoreClassManager.ConcreteSubclassesOf<T>(ScriptTypes);

		public void Dispose() => ScriptTypes = [];
	}
}
