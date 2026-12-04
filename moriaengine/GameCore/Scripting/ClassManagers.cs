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

	/// <summary>Knows the types of the core assemblies, scanned by reflection.</summary>
	internal sealed class CoreClassManager(CoreAssemblies assemblies) : ICoreService {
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
	internal sealed class ScriptsClassManager(CoreClassManager core, ScriptAssemblies assemblies) : IScriptService {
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
