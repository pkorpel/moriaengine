using System.ComponentModel;
using SteamEngine.Orchestration;

namespace SteamEngine.LScript {
	[IniSection("scripts")]
	internal sealed record LScriptConfiguration : ICoreSettings {
		[Description("If this is off, dividing/comparing 2 numbers in Lscript is treated as if they were 2 integers (rounds before the computing if needed), effectively making the scripting engine it backward compatible to old spheres. Otherwise, the precision of the .NET Double type is used in scripts.")]
		public bool scriptFloats { get; init; } = true;

		public void Validate() { }
	}
}
