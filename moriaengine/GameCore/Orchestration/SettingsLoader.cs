using System;
using System.Collections.Generic;
using SteamEngine.Common;

namespace SteamEngine.Orchestration {
	internal static class SettingsLoader {
		/// <summary>
		/// Reads and validates service settings, then saves any staged defaults once.
		/// Returns every error (also logged); nothing is saved unless the list is empty.
		/// </summary>
		internal static IReadOnlyList<StartupError> Load(IConfigStore store, IEnumerable<Type> types,
			IDictionary<Type, object> settings, ILogger logger) {
			var errors = new List<StartupError>();
			// Continue after an error so every invalid setting is reported in one pass.
			foreach (var type in types) {
				try {
					var value = (ICoreSettings) store.Read(type);
					value.Validate();
					settings[type] = value;
				} catch (Exception ex) when (StartupException.Unwrap(ex) is SEException see) {
					// Preserve any file and line information already attached to the SEException.
					logger.WriteError(see);
					errors.Add(new StartupError(type.Name, see));
				} catch (Exception ex) {
					string source = $"{type.Name}.{nameof(ICoreSettings.Validate)}";
					ex = StartupException.Unwrap(ex);
					logger.WriteError(source, ex);
					errors.Add(new StartupError(source, ex));
				}
			}
			if (errors.Count > 0) return errors;

			// Nothing is written unless every setting is valid.
			try {
				store.Save();
			} catch (Exception ex) {
				ex = StartupException.Unwrap(ex);
				logger.WriteError(ex);
				errors.Add(new StartupError($"{nameof(IConfigStore)}.{nameof(IConfigStore.Save)}", ex));
			}
			return errors;
		}
	}
}
