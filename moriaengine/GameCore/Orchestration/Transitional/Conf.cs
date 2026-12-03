using System;
using System.Collections.Generic;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// Transitional access to validated settings for callers that don't take them through a constructor. The
	/// orchestrator publishes the settings it loaded before it constructs any service and removes them after its
	/// services are disposed.
	/// </summary>
	public static class Conf<T> where T : class {
		public static T Instance => (T) ConfigurationRegistry.Get(typeof(T));

		public static T I => Instance;
	}

	internal static class ConfigurationRegistry {
		private static readonly object gate = new();
		private static readonly Dictionary<Type, object> settings = new();

		internal static object Get(Type type) {
			lock (gate) {
				if (settings.TryGetValue(type, out var value)) return value;
			}
			throw new SEBugException($"Settings {type.FullName} have not been loaded.");
		}

		internal static void Register(Type type, object value) {
			ArgumentNullException.ThrowIfNull(type);
			ArgumentNullException.ThrowIfNull(value);
			if (!type.IsInstanceOfType(value)) {
				throw new ArgumentException($"Settings value is not an instance of {type.FullName}.", nameof(value));
			}
			lock (gate) {
				if (settings.ContainsKey(type)) {
					throw new SEBugException($"Settings {type.FullName} are already loaded.");
				}
				settings.Add(type, value);
			}
		}

		internal static void Unregister(Type type, object value) {
			ArgumentNullException.ThrowIfNull(type);
			ArgumentNullException.ThrowIfNull(value);
			lock (gate) {
				if (settings.TryGetValue(type, out var registered) && ReferenceEquals(registered, value)) {
					settings.Remove(type);
				}
			}
		}
	}
}
