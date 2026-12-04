using System.ComponentModel;
using SteamEngine.Orchestration;

namespace SteamEngine.CompiledScripts {
	[IniSection("scripts")]
	internal sealed record ScriptLoadingConfiguration : ICoreSettings {
		[Description("If this is false, Constants and fields of scripted defs (ThingDef,Skilldef, etc.) will be resolved from the text on demand (and probably at the first save). Otherwise, everything is resolved on the start. Leave this to false on your development server, but set it to true for a live shard, because it's more secure.")]
		public bool resolveEverythingAtStart { get; init; }

		[Description("The item model # to use when an itemdef has no model specified.")]
		public ushort defaultItemModel { get; init; } = 0xeed;

		[Description("The character body/model # to use when a chardef has no model specified.")]
		public ushort defaultCharModel { get; init; } = 0x0190;

		public void Validate() { }
	}
}
