using System;
using System.Collections.Generic;
using System.Linq;
using SteamEngine.CompiledScripts;
using SteamEngine.LScript;
using SteamEngine.Networking;
using SteamEngine.Persistence;
using SteamEngine.Regions;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// Routes the section types that still load into the static script registries: trigger groups, constants,
	/// localisation, dialogs, and every type registered with <c>ScriptLoader.RegisterScriptType</c> (defs and the
	/// rest). It records what each file loaded, so a resync can unload it, and runs the static registries' start
	/// and finish steps for each loading route.
	/// </summary>
	internal sealed class LegacyScriptSectionHandler(ScriptFilesLoadContext context, ScriptLoadingConfiguration settings) :
			IScriptService, IScriptSectionHandler {
		private static readonly IReadOnlyDictionary<string, bool> builtInTypes = CreateBuiltInTypes();
		private readonly IReadOnlyDictionary<string, LegacyScriptBinding> registrations = context.LegacyBindings;
		private readonly Dictionary<string, List<IUnloadable>> unloadablesByFile = new(StringComparer.Ordinal);

		public IReadOnlyCollection<string> SectionTypes { get; } =
			builtInTypes.Keys.Concat(context.LegacyBindings.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

		/// <summary>Whether a section's body is parsed as code: the built-in table first, then the registration's own flag.</summary>
		public bool StartsAsScript(string sectionType) {
			if (builtInTypes.TryGetValue(sectionType, out bool startsAsScript)) return startsAsScript;
			return this.registrations.TryGetValue(sectionType, out var registration) && registration.StartsAsScript;
		}

		public void Init() { }

		/// <summary>Loads a section and records it as owned by <paramref name="file"/>, so a resync of the file unloads it.</summary>
		public void Load(string file, PropsSection section) => this.LoadSection(file, section, trackOwnership: true);

		/// <summary>Loads a section for region recovery; it isn't recorded against its file.</summary>
		public void LoadForRecovery(string file, PropsSection section) =>
			this.LoadSection(file, section, trackOwnership: false);

		/// <summary>
		/// Loads one section into its static registry by its header type, and records what it made against
		/// <paramref name="file"/> when <paramref name="trackOwnership"/> is set. A type with no route is ignored here;
		/// the section loader only sends types this handler declared.
		/// </summary>
		private void LoadSection(string file, PropsSection section, bool trackOwnership) {
			string type = section.HeaderType;
			// Trigger groups and typedefs.
			if (type.Equals("typedef", StringComparison.OrdinalIgnoreCase)
					|| type.Equals("triggergroup", StringComparison.OrdinalIgnoreCase)
					|| type.Equals("events", StringComparison.OrdinalIgnoreCase)
					|| type.Equals("event", StringComparison.OrdinalIgnoreCase)) {
				this.Add(file, ScriptedTriggerGroup.Load(section), trackOwnership);
				return;
			}
			// Constants: one section holds many, each owned by the file.
			if (type.Equals("defname", StringComparison.OrdinalIgnoreCase)
					|| type.Equals("defnames", StringComparison.OrdinalIgnoreCase)
					|| type.Equals("constants", StringComparison.OrdinalIgnoreCase)
					|| type.Equals("constant", StringComparison.OrdinalIgnoreCase)) {
				foreach (Constant constant in Constant.Load(section)) this.Add(file, constant, trackOwnership);
				return;
			}
			// Scripted localisation collections.
			if (IsLocalizationType(type)) {
				this.Add(file, ScriptedLocStringCollection.Load(section), trackOwnership);
				return;
			}
			// Dialogs; a dialog's TEXT or BUTTON subsection returns null and is merged into its dialog.
			if (type.Equals("dialog", StringComparison.OrdinalIgnoreCase)
					|| type.Equals("gump", StringComparison.OrdinalIgnoreCase)) {
				this.Add(file, ScriptedGumpDef.Load(section), trackOwnership);
				return;
			}
			// Everything registered through ScriptLoader.RegisterScriptType (defs, regions, and the rest).
			if (this.registrations.TryGetValue(type, out var registration)) {
				this.Add(file, registration.Loader(section), trackOwnership);
			}
		}

		/// <summary>Unloads everything recorded against <paramref name="file"/> and forgets the record.</summary>
		public void Unload(string file) {
			if (!this.unloadablesByFile.Remove(file, out var unloadables)) return;
			foreach (var unloadable in unloadables) unloadable.Unload();
		}

		/// <summary>
		/// Prepares the static registries for a route: a full load resets the def, trigger group, constant, map and
		/// skill registries; a resync starts the object loader's delayed-resolution phase.
		/// </summary>
		public void LoadingStarted(ScriptLoadingRoute route) {
			switch (route) {
				case ScriptLoadingRoute.FullLoad:
					ThingDef.StartingLoading();
					ScriptedTriggerGroup.StartingLoading();
					Constant.StartingLoading();
					Map.StartingLoading();
					AbstractSkillDef.StartingLoading();
					break;
				case ScriptLoadingRoute.Resync:
					ObjectSaver.StartingLoading();
					break;
			}
		}

		/// <summary>
		/// Finishes a route in the static registries. A full load finishes every registry it reset; a resync resolves
		/// the object loader's delayed references; both resolve everything when <c>resolveEverythingAtStart</c> is set.
		/// Both relink def trigger groups and finish the scripted dialogs.
		/// </summary>
		public void LoadingFinished(ScriptLoadingRoute route) {
			switch (route) {
				case ScriptLoadingRoute.FullLoad:
					Constant.LoadingFinished();
					ThingDef.LoadingFinished();
					ScriptedTriggerGroup.LoadingFinished();
					Map.LoadingFinished();
					AbstractSkillDef.LoadingFinished();
					AbstractDef.LoadingFinished();
					AbstractDefTriggerGroupHolder.LoadingFinished();
					ScriptedGumpDef.LoadingFinished();
					if (settings.resolveEverythingAtStart) {
						Constant.ResolveAll();
						AbstractDef.ResolveAll();
					}
					break;
				case ScriptLoadingRoute.Resync:
					if (settings.resolveEverythingAtStart) {
						Constant.ResolveAll();
						AbstractDef.ResolveAll();
					}
					ObjectSaver.LoadingFinished();
					AbstractDef.LoadingFinished();
					AbstractDefTriggerGroupHolder.LoadingFinished();
					ScriptedGumpDef.LoadingFinished();
					break;
			}
		}

		/// <summary>Unloads everything this handler loaded, file by file.</summary>
		public void Dispose() {
			foreach (string file in this.unloadablesByFile.Keys.ToArray()) this.Unload(file);
		}

		/// <summary>Records <paramref name="unloadable"/> as loaded from <paramref name="file"/>, unless ownership isn't tracked or nothing was made.</summary>
		private void Add(string file, IUnloadable unloadable, bool trackOwnership) {
			if (!trackOwnership || unloadable == null) return;
			if (!this.unloadablesByFile.TryGetValue(file, out var unloadables)) {
				unloadables = [];
				this.unloadablesByFile.Add(file, unloadables);
			}
			unloadables.Add(unloadable);
		}

		/// <summary>Whether <paramref name="type"/> is one of the header names of a scripted localisation collection.</summary>
		private static bool IsLocalizationType(string type) =>
			type.Equals("loc", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("localisation", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("language", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("languages", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("servloc", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("scriptloc", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("scriptedloc", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("scriptedloccollection", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("scriptedlocstringcollection", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("locstringcollection", StringComparison.OrdinalIgnoreCase)
			|| type.Equals("locstrings", StringComparison.OrdinalIgnoreCase);

		/// <summary>
		/// The built-in section types and whether each one's body is code. <c>constant</c> (singular) is read as
		/// <c>key=value</c> lines while <c>constants</c> is code; existing scripts depend on that.
		/// </summary>
		private static IReadOnlyDictionary<string, bool> CreateBuiltInTypes() {
			var types = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase) {
				["typedef"] = false,
				["triggergroup"] = false,
				["events"] = false,
				["event"] = false,
				["defname"] = true,
				["defnames"] = true,
				["constants"] = true,
				["constant"] = false,
				["loc"] = false,
				["localisation"] = false,
				["language"] = false,
				["languages"] = false,
				["servloc"] = false,
				["scriptloc"] = false,
				["scriptedloc"] = false,
				["scriptedloccollection"] = false,
				["scriptedlocstringcollection"] = false,
				["locstringcollection"] = false,
				["locstrings"] = false,
				["dialog"] = true,
				["gump"] = true
			};
			return types;
		}
	}
}
