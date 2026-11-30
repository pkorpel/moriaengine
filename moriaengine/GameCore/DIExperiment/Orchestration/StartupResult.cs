using System;
using System.Collections.Generic;

namespace SteamEngine.DIExperiment {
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
}
