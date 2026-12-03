using System;
using System.Threading;

namespace SteamEngine.Orchestration {
	/// <summary>Transitional access to an initialized service for callers not using constructor injection.</summary>
	public static class Service<T> where T : class {
		private static T instance;

		public static T Instance => Volatile.Read(ref instance)
			?? throw new SEBugException($"Service {typeof(T).FullName} has not been initialized.");

		public static T I => Instance;

		/// <summary>Publishes a fully initialized service; two active instances are a composition error.</summary>
		internal static void Register(T service) {
			ArgumentNullException.ThrowIfNull(service);
			if (Interlocked.CompareExchange(ref instance, service, null) != null) {
				throw new SEBugException($"Service {typeof(T).FullName} already has an initialized instance.");
			}
		}

		/// <summary>Removes only the supplied owner, leaving another service's registration untouched.</summary>
		internal static void Unregister(T service) {
			ArgumentNullException.ThrowIfNull(service);
			Interlocked.CompareExchange(ref instance, null, service);
		}
	}
}
