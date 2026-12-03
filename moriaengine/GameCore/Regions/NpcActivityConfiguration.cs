using System.ComponentModel;
using SteamEngine.Orchestration;

namespace SteamEngine.Regions {
	[IniSection("features")]
	internal sealed record NpcActivityConfiguration : ICoreSettings {
		[Description("NPCs sleep where no player is near: the world is cut into areas of 64x64 tiles, and an area is awake while a player is in it or in a neighbouring one, and for this many seconds after the last of them left. A sleeping NPC doesn't think at all until its area wakes. 0 turns sleeping off.")]
		public double npcAreaAwakeSeconds { get; init; } = 300.0;

		public void Validate() { }
	}
}
