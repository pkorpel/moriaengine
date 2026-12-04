using System;
using System.Collections.Generic;
using System.IO;
using SteamEngine.Persistence;

namespace SteamEngine.Orchestration {
	/// <summary>
	/// What a script generation's file services get from <c>Main</c>: the scripts directory, and the section types
	/// registered while classes initialized, frozen for this generation.
	/// </summary>
	internal sealed class ScriptFilesLoadContext {
		internal ScriptFilesLoadContext(string scriptsDirectory, IReadOnlyDictionary<string, LegacyScriptBinding> legacyBindings) {
			this.ScriptsDirectory = Path.GetFullPath(scriptsDirectory);
			this.LegacyBindings = legacyBindings ?? throw new ArgumentNullException(nameof(legacyBindings));
		}

		internal string ScriptsDirectory { get; }
		internal IReadOnlyDictionary<string, LegacyScriptBinding> LegacyBindings { get; }
	}

	/// <summary>A registered section loader, and whether its sections' bodies are parsed as code.</summary>
	internal sealed record LegacyScriptBinding(LoadSection Loader, bool StartsAsScript);
}
