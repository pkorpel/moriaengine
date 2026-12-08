using System;
using SteamEngine.Common;

namespace SteamEngine.Orchestration {
	internal static class LoggerBootstrap {
		/// <summary>
		/// Loads and validates logger settings before starting the logger. If settings are unusable or the log file
		/// cannot be opened, the static logger remains available for console diagnostics.
		/// Returns the load, validation, or initialization failure after logging it, or null when the logger is configured.
		/// <paramref name="existingConfiguration"/> reports whether the store found an existing configuration.
		/// </summary>
		internal static StartupError Initialize(IConfigStore store, LoggerService loggerService, out bool existingConfiguration) {
			ILogger logger = loggerService;
			existingConfiguration = false;
			Exception configurationError = null;
			string source = nameof(LoggerConfiguration);
			// Capture configuration failures until LoggerService can report them through its ILogger interface.
			try {
				existingConfiguration = store.Load();
				// Missing keys are staged with their defaults; the store is saved after all settings validate.
				var configuration = store.Read<LoggerConfiguration>();
				configuration.Validate();
				loggerService.Configure(configuration);
			} catch (Exception ex) {
				configurationError = StartupException.Unwrap(ex);
			}

			// Initialize the service for console diagnostics even when no file settings could be loaded.
			try {
				loggerService.Init();
			} catch (Exception ex) {
				configurationError = ex;
				source = $"{nameof(LoggerService)}.{nameof(LoggerService.Init)}";
			}
			// The static logger can report startup failures without a log file.
			if (configurationError == null) {
				logger.WriteDebug("LoggerService phase-zero init completed");
				return null;
			}
			logger.WriteWarning("Continuing startup diagnostics on the console without file logging.");
			logger.WriteError(configurationError);
			return new StartupError(source, configurationError);
		}
	}
}
