using System;
using SteamEngine.Common;

namespace SteamEngine.Orchestration {
	/// <summary>The host's lifecycle phases, in the order a start, a script load and a shutdown run them.</summary>
	internal enum OrchestrationPhase {
		/// <summary>Deciding which services start and where each constructor argument comes from.</summary>
		Planning,
		/// <summary>Reading, validating, saving and publishing settings.</summary>
		Settings,
		/// <summary>Constructing and initializing the core services.</summary>
		Services,
		/// <summary>Planning, constructing and initializing a set of script services.</summary>
		ScriptLoad,
		/// <summary>Disposing the loaded script services.</summary>
		ScriptUnload,
		/// <summary>Disposing the core services and withdrawing their settings.</summary>
		Shutdown,
	}

	/// <summary>What the host does to one service.</summary>
	internal enum ServiceStep { Construct, Init, Dispose }

	/// <summary>
	/// Optional observer of a <see cref="ServiceOrchestrator"/>, supplied as one of its externals. The host reports what it
	/// does; the observer decides how to present it (progress lines, indentation, timings) or what to record. Every
	/// <c>Starting</c> call is followed by its <c>Finished</c> call, with the elapsed time the host measured and whether the
	/// phase or step succeeded. Calls come from the host's thread, synchronously. An exception thrown by the observer is
	/// logged and doesn't change what the host does.
	/// </summary>
	internal interface IOrchestrationObserver {
		/// <summary>
		/// The logger has started, before planning, any other settings or any service. Called once per start, also when the
		/// logger's settings were unusable and it writes to the console only.
		/// </summary>
		void LoggerReady(ILogger logger) { }

		void PhaseStarting(OrchestrationPhase phase) { }

		void PhaseFinished(OrchestrationPhase phase, TimeSpan elapsed, bool succeeded) { }

		/// <summary>A step on one service. Dispose is reported only for services that implement <see cref="IDisposable"/>.</summary>
		void StepStarting(Type service, ServiceStep step) { }

		void StepFinished(Type service, ServiceStep step, TimeSpan elapsed, bool succeeded) { }
	}
}
