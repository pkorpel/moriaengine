using System;

namespace SteamEngine.Orchestration {
	// A process-lifetime service. Its constructor takes its settings and dependencies and does no I/O;
	// Init does the real work. The host disposes it only if it also implements IDisposable.
	internal interface ICoreService {
		void Init();
	}

	/// <summary>A service of one script generation, disposed when that generation is unloaded.
	/// It may depend on running core services, loaded core settings, and services of the same generation.
	/// Lifecycle methods may run under the game lock and must not wait on work that needs it.</summary>
	public interface IScriptService : IDisposable {
		void Init();
	}

	// A service's typed settings: a public parameterless constructor and defaults on their properties.
	// Validate checks the values alone, without any service.
	public interface ICoreSettings {
		void Validate();
	}

	// Where settings are read from and saved to.
	internal interface IConfigStore {
		// Returns false when there is no configuration yet; reads then return defaults.
		bool Load();

		// Stage missing keys, retaining existing values. The type needs a public parameterless constructor.
		// Invalid input throws.
		object Read(Type type);

		T Read<T>() where T : class, new() => (T) Read(typeof(T));

		// Writes the staged configuration.
		void Save();
	}
}
