using System.ComponentModel;
using SteamEngine.Orchestration;

namespace SteamEngine {
	[IniSection("setup")]
	internal sealed record AccountPasswordConfiguration : ICoreSettings {
		[Description("This hashes passwords (for accounts) using SHA512, which isn't reversable. Instead of writing passwords to the save files, the hash is written. If you disable this, then passwords will be recorded instead of the hashes, and will be stored instead of the hashes, which means that if someone obtains access to your accounts file, they will be able to read the passwords. It's recommended to leave this on. Note: If you switch this off after it's been on, passwords that are hashed will stay hashed, because hashing is one-way, until that account logs in, at which point the password (if it matches) will be recorded again in place of the hash. If you use text saves, you should be able to write password=whatever in the account save, and the password will be changed to that when that save is loaded, even if you're using hashed passwords.")]
		public bool hashPasswords { get; init; }

		public void Validate() { }
	}

	[IniSection("plevels")]
	internal sealed record PrivilegeConfiguration : ICoreSettings {
		[Description("Maximal plevel - the highest possible plevel (the owner's plevel)")]
		public byte maximalPlevel { get; init; } = 7;

		[Description("Plevel needed to do all the cool stuff GM do. See invis, walk thru walls, ignore line of sight, own all animals, etc.")]
		public int plevelOfGM { get; init; } = 4;

		[Description("With this (or higher) plevel, the player's commands are parsed and executed as LScript statements. Otherwise, much simpler parser is used (for speed and security).")]
		public int plevelForLscriptCommands { get; init; } = 2;

		public void Validate() { }
	}
}
