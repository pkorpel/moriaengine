namespace SteamEngine.Tests.Protocol.Core {
	/// <summary>Compatibility helpers for gameplay tests that own their server pairs.</summary>
	public static class CommandPermissionTests {
		internal static TestGameClient Connect(string account, string charName) =>
			TestCommands.Connect(account, charName);

		internal static string Ask(GameServerPairFixture fixture, TestGameClient client, string speech, string marker) =>
			TestCommands.Ask(fixture, client, speech, marker);
	}
}
