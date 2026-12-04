/*
	This program is free software; you can redistribute it and/or modify
	it under the terms of the GNU General Public License as published by
	the Free Software Foundation; either version 2 of the License, or
	(at your option) any later version.

	This program is distributed in the hope that it will be useful,
	but WITHOUT ANY WARRANTY; without even the implied warranty of
	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
	GNU General Public License for more details.

	You should have received a copy of the GNU General Public License
	along with this program; if not, write to the Free Software
	Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA  02111-1307  USA
	Or visit http://www.gnu.org/copyleft/gpl.html
*/

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Reflection;
using SteamEngine.Common;
using SteamEngine.CompiledScripts;
using SteamEngine.Orchestration;
using SteamEngine.Persistence;
using SteamEngine.Regions;

namespace SteamEngine {
	/// <summary>
	/// Collects the section types registered with <see cref="RegisterScriptType(string, LoadSection, bool)"/> while
	/// classes initialize, and hands a frozen copy to each script generation. While a generation is loaded no more
	/// types can be registered; unloading the scripts forgets the types registered by the scripts assembly.
	/// </summary>
	public static class ScriptLoader {
		private static readonly object registrationsLock = new();
		private static Dictionary<string, LegacyScriptBinding> scriptTypesByName = new(StringComparer.OrdinalIgnoreCase);
		private static bool registrationsFrozen;

		/// <summary>
		/// Registers a legacy script-section loader and its parser mode. Registering the same method again for a name
		/// is allowed and keeps the name as code if either registration asks for it; a different method for a taken
		/// name throws.
		/// </summary>
		public static void RegisterScriptType(string name, LoadSection deleg, bool startAsScript) {
			ArgumentNullException.ThrowIfNull(name);
			ArgumentNullException.ThrowIfNull(deleg);
			lock (registrationsLock) {
				if (registrationsFrozen) {
					throw new SEException("Script section registrations are frozen for the active generation.");
				}
				// A new name.
				if (!scriptTypesByName.TryGetValue(name, out var existing)) {
					scriptTypesByName.Add(name, new LegacyScriptBinding(deleg, startAsScript));
					return;
				}
				// A taken name: only the same loader may register it again (AbstractDef and TemplateDef both do).
				if (existing.Loader.Method != deleg.Method) {
					throw new OverrideNotAllowedException("There is already a script section loader ("
						+ LogStr.Ident(existing) + ") registered for handling the section name " + LogStr.Ident(name));
				}
				scriptTypesByName[name] = existing with { StartsAsScript = existing.StartsAsScript || startAsScript };
			}
		}

		/// <summary>Registers one legacy script-section loader for each supplied alias.</summary>
		public static void RegisterScriptType(string[] names, LoadSection deleg, bool startAsScript) {
			ArgumentNullException.ThrowIfNull(names);
			foreach (string name in names) RegisterScriptType(name, deleg, startAsScript);
		}

		/// <summary>
		/// Freezes the registrations collected during class initialization and returns a read-only copy of them, with
		/// the scripts directory, for the generation about to load. Throws if they are already frozen.
		/// </summary>
		internal static ScriptFilesLoadContext FreezeRegistrations(string scriptsDirectory) {
			lock (registrationsLock) {
				if (registrationsFrozen) throw new SEBugException("Script section registrations are already frozen.");
				registrationsFrozen = true;
				var bindings = new ReadOnlyDictionary<string, LegacyScriptBinding>(
					new Dictionary<string, LegacyScriptBinding>(scriptTypesByName, StringComparer.OrdinalIgnoreCase));
				return new ScriptFilesLoadContext(scriptsDirectory, bindings);
			}
		}

		/// <summary>
		/// Begins a class-initialization attempt: the registrations as they are now are kept, and put back when the
		/// attempt is disposed without <see cref="RegistrationAttempt.Commit"/>, so a failed compile leaves no types behind.
		/// </summary>
		internal static RegistrationAttempt BeginRegistrationAttempt() {
			lock (registrationsLock) {
				if (registrationsFrozen) throw new SEBugException("Script section registrations are frozen for the active generation.");
				return new RegistrationAttempt(new Dictionary<string, LegacyScriptBinding>(scriptTypesByName, StringComparer.OrdinalIgnoreCase));
			}
		}

		/// <summary>
		/// Forgets the types the scripts assembly registered and the static regions' recorded source files, keeps the
		/// types GameCore registered, and allows registering again for the next generation.
		/// </summary>
		internal static void ForgetScripts() {
			StaticRegion.ForgetScriptSources();
			lock (registrationsLock) {
				// Keep only the registrations whose loader method is declared in GameCore.
				var coreAssembly = ClassManager.CoreAssembly;
				var coreRegistrations = new List<KeyValuePair<string, LegacyScriptBinding>>();
				foreach (var pair in scriptTypesByName) {
					if (pair.Value.Loader.Method.DeclaringType?.Assembly == coreAssembly) coreRegistrations.Add(pair);
				}
				scriptTypesByName = new Dictionary<string, LegacyScriptBinding>(StringComparer.OrdinalIgnoreCase);
				foreach (var pair in coreRegistrations) {
					scriptTypesByName.Add(pair.Key, pair.Value);
				}
				registrationsFrozen = false;
			}
		}

		/// <summary>Puts back the registrations it was created with when disposed, unless it was committed.</summary>
		internal sealed class RegistrationAttempt : IDisposable {
			private readonly Dictionary<string, LegacyScriptBinding> original;
			private bool committed;

			internal RegistrationAttempt(Dictionary<string, LegacyScriptBinding> original) {
				this.original = original;
			}

			/// <summary>Keeps the registrations made during the attempt.</summary>
			internal void Commit() => this.committed = true;

			/// <summary>Restores the earlier registrations, unless the attempt was committed.</summary>
			public void Dispose() {
				if (this.committed) return;
				lock (registrationsLock) {
					scriptTypesByName = this.original;
				}
			}
		}
	}
}
