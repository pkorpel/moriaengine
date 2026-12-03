using System.ComponentModel;
using SteamEngine.Orchestration;

namespace SteamEngine {
	[IniSection("ranges")]
	internal sealed record ReachConfiguration : ICoreSettings {
		[Description("The distance (in spaces) a character can reach.")]
		public ushort reachRange { get; init; } = 5;

		internal int SquaredReachRange => reachRange * reachRange;

		public void Validate() { }
	}

	[IniSection("ranges")]
	internal sealed record SpeechRangeConfiguration : ICoreSettings {
		[Description("The maximum distance from which normal speech can be heard.")]
		public int speechDistance { get; init; } = 10;

		[Description("The maximum distance from which an emote can be heard/seen.")]
		public int emoteDistance { get; init; } = 10;

		[Description("The maximum distance from which a whisper can be heard.")]
		public int whisperDistance { get; init; } = 2;

		[Description("The maximum distance from which a yell can be heard.")]
		public int yellDistance { get; init; } = 20;

		public void Validate() { }
	}

	[IniSection("files")]
	internal sealed record ItemDropConfiguration : ICoreSettings {
		[Description("Whether an item dropped on the ground turns to the next model of its flip group, as Sphere's FlipDroppedItems. Off, only items with FLIP=1 do.")]
		public bool flipDroppedItems { get; init; } = true;

		public void Validate() { }
	}
}
