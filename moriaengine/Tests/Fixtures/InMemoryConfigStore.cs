using System;
using System.Collections.Generic;
using SteamEngine.Orchestration;

namespace SteamEngine.Tests.Fixtures {
	internal sealed class InMemoryConfigStore : IConfigStore {
		private readonly Dictionary<Type, object> values = new();

		internal bool Exists { get; set; } = true;
		internal Exception SaveFailure { get; init; }

		public bool Load() => Exists;

		/// <summary>Simulates a persisted configuration or a failed write without file I/O.</summary>
		public void Save() {
			if (SaveFailure != null) throw SaveFailure;
			Exists = true;
		}

		/// <summary>Supplies one shared settings instance, using its defaults unless the test supplied values.</summary>
		public object Read(Type type) {
			if (!values.TryGetValue(type, out var value)) {
				value = Activator.CreateInstance(type);
				values.Add(type, value);
			}
			return value;
		}

		internal void WriteDefaults<T>(T defaults) where T : class => values.Add(typeof(T), defaults);
	}
}
