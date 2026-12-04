using System;
using System.Reflection;
using System.Threading;

namespace SteamEngine.Orchestration {
	/// <summary>Transitional access to an initialized service for callers not using constructor injection.</summary>
	public static class Service<T> where T : class {
		private static readonly bool isInterface = typeof(T).IsInterface;
		private static T instance;

		/// <summary>Returns the active service for interface <typeparamref name="T"/>, or throws if none is published.</summary>
		public static T Instance => !isInterface
			? throw new SEBugException($"Service {typeof(T).FullName} must be an interface.")
			: Volatile.Read(ref instance)
				?? throw new SEBugException($"Service {typeof(T).FullName} has not been initialized.");

		public static T I => Instance;

		/// <summary>Publishes a fully initialized service; two active instances are a composition error.</summary>
		internal static void Register(object value) {
			var service = (T) value;
			ArgumentNullException.ThrowIfNull(service);
			if (Interlocked.CompareExchange(ref instance, service, null) != null) {
				throw new SEBugException($"Service {typeof(T).FullName} already has an initialized instance.");
			}
		}

		/// <summary>Removes only the supplied owner, leaving another service's registration untouched.</summary>
		internal static void Unregister(object value) {
			var service = (T) value;
			ArgumentNullException.ThrowIfNull(service);
			Interlocked.CompareExchange(ref instance, null, service);
		}
	}

	// Binds runtime interface types to their typed slots without caching script-generation types.
	internal static class ServiceRegistration {
		/// <summary>Publishes the initialized service in the slot for the supplied interface.</summary>
		internal static void Register(Type contract, object service) =>
			Bind(contract, nameof(Service<IDisposable>.Register))(service);

		/// <summary>Withdraws the service from the interface's slot only if it owns that slot.</summary>
		internal static void Unregister(Type contract, object service) =>
			Bind(contract, nameof(Service<IDisposable>.Unregister))(service);

		/// <summary>Returns the named operation on the <c>Service&lt;T&gt;</c> slot closed over the supplied interface.</summary>
		private static Action<object> Bind(Type contract, string method) => typeof(Service<>).MakeGenericType(contract)
			.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic).CreateDelegate<Action<object>>();
	}
}
