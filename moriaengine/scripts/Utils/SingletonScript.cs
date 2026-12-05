
using SteamEngine.Orchestration;

namespace SteamEngine.CompiledScripts {

	/// <summary>Generic-based store for singleton AbstractScript descendants, for easy access in C# scripts.</summary>
	public static class SingletonScript<T> where T : AbstractScript {
		private static T instance;

		/// <summary>Gets the unique matching registered script, caching it when found and retrying if none is registered yet.</summary>
		public static T Instance {
			get {
				if (instance == null) {
					instance = FindSingletonInstance();
					if (instance == null) {
						throw new SEException("No instance found of class " + typeof(T) + ".");
					}
				}
				return instance;
			}
		}

		/// <summary>Finds the unique registered instance assignable to <typeparamref name="T"/>.</summary>
		private static T FindSingletonInstance() {
			T found = null;
			foreach (AbstractScript script in Service<IScriptCatalog>.I.All) {
				if (script is not T candidate) continue;

				// One instance can appear under multiple catalog names; only distinct instances violate the singleton contract.
				if (found != null && !ReferenceEquals(found, candidate)) {
					throw new SEException(typeof(T) + " is not a singleton script class, you can't use it as such.");
				}
				found = candidate;
			}
			return found;
		}
	}
}