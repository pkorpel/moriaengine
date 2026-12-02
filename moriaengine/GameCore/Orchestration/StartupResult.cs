using System;
using System.Collections.Generic;

namespace SteamEngine.Orchestration {
	/// <summary>One startup failure: where it happened and the unwrapped exception. It has also been logged.</summary>
	internal sealed record StartupError(string Source, Exception Exception);

	/// <summary>The outcome of starting a root's service closure.</summary>
	internal abstract record StartupResult<TRoot> {
		private StartupResult() { }

		/// <summary>Every service in the closure is initialized and the root is constructed.</summary>
		internal sealed record Running(TRoot Root) : StartupResult<TRoot>;

		/// <summary>The configuration did not exist; its defaults were written for review and nothing was started.</summary>
		internal sealed record DefaultsWritten : StartupResult<TRoot>;

		/// <summary>Startup stopped; everything started so far has been disposed.</summary>
		internal sealed record Failed(IReadOnlyList<StartupError> Errors) : StartupResult<TRoot>;
	}

	/// <summary>The outcome of loading scripts on top of running core services.</summary>
	internal abstract record ScriptLoadResult<TRoot> {
		private ScriptLoadResult() { }

		/// <summary>Every script service is initialized and the root is constructed.</summary>
		internal sealed record Loaded(TRoot Root) : ScriptLoadResult<TRoot>;

		/// <summary>The load stopped; its script services have been disposed and core keeps running.</summary>
		internal sealed record Failed(IReadOnlyList<StartupError> Errors) : ScriptLoadResult<TRoot>;
	}
}
