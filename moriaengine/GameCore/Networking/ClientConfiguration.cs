using System.ComponentModel;
using System;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.Networking {
	[IniSection("setup")]
	internal sealed record ClientEncryptionConfiguration : ICoreSettings {
		[Description("Retained for compatibility. This setting does not affect whether clients can connect without encryption.")]
		public bool allowUnencryptedClients { get; init; } = true;

		public void Validate() { }
	}

	[IniSection("ports")]
	internal sealed record GameListenerConfiguration : ICoreSettings {
		[Description("The port to listen on for client connections")]
		public ushort game { get; init; } = 2595;

		[Description("Per-client outgoing queue memory budget in bytes; a client exceeding it is disconnected.")]
		public int maxPendingBytes { get; init; } = 16 * 1024 * 1024;

		public void Validate() => ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPendingBytes);
	}

	[IniSection("login")]
	internal sealed record GameLoginConfiguration : ICoreSettings {
		[Description("The cap on # of connections. Affects the percentage-full number sent to UO client.")]
		public int maxConnections { get; init; } = 100;

		// The Globals compatibility setter changes the active process value without writing the INI.
		[Description("Automatically create accounts when someone attempts to log in")]
		public bool autoAccountCreation { get; set; }

		[Description("Block the OSI 3D client from connecting. Said client is not supported, since it tends to do things in a stupid manner.")]
		public bool blockOSI3DClient { get; init; } = true;

		public void Validate() { }
	}

	[IniSection("text")]
	internal sealed record ClientTextConfiguration : ICoreSettings {
		[Description("The default language for a connection, used until (and unless) the client sends its own language choice. Valid values: English, Czech.")]
		public Language defaultLanguage { get; init; } = Language.English;

		[Description("The color to use for server messages (Welcome to **, pause for worldsave, etc). Can be in hex, but it doesn't have to be.")]
		public ushort serverMessageColor { get; init; } = 0x0000;

		[Description("The color to use for unicode messages with no specified color (or a specified color of 0, which is not really valid for unicode messages).")]
		public ushort defaultUnicodeMessageColor { get; init; } = 0x0394;

		public void Validate() { }
	}

	[IniSection("features")]
	internal sealed record ClientFeaturesConfiguration : ICoreSettings {
		[Description("If this is on, AOS tooltips (onmouseover little windows instead of onclick texts) are enabled. Applies for clients > 3.0.8o")]
		public bool useAosToolTips { get; init; } = true;

		// LBR is always enabled; tooltips also enable the AOS flags (0x8000 enables 0x04-0x20).
		internal int LoginFlags => useAosToolTips ? 0x20 : 0;
		internal int FeaturesFlags => useAosToolTips ? 0x2 | 0x0008 | 0x8000 : 0x2;

		public void Validate() { }
	}
}
