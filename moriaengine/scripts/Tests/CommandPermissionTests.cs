using System;

namespace SteamEngine.CompiledScripts {

	/// <summary>#951 - server-side helpers for Tests/Protocol/Core/WIP/CommandPermissionTests.cs.</summary>
	public static class CommandPermissionTests {
		private static Player tested;

		/// <summary>The caller, an admin account, sets another account's highest plevel.</summary>
		[SteamFunction]
		public static void TestPermissionPlevel(Character self, ScriptArgs sa) {
			tested.Account.Promote(Convert.ToInt32(sa.Argv[0]));
			Console.WriteLine("PERMISSION_PLEVEL: " + tested.Account.MaxPLevel);
		}

		[SteamFunction]
		public static void TestPermissionMe(Character self) {
			tested = (Player) self;
			Console.WriteLine("PERMISSION_ME: " + self.Account.MaxPLevel);
		}

		[SteamFunction]
		public static void TestPermissionReport(Character self) {
			Console.WriteLine("PERMISSION_REPORT: level=" + tested.Level + " rank=" + tested.SkillRank + " name=" + tested.Name
				+ " plevel=" + tested.Account.MaxPLevel + " exp=" + tested.Experience);
		}

		[SteamFunction]
		public static void TestPermissionCloseTestCommands(Character self) {
			E_CommandsAuthorization_Global.testCommandsOpen = false;
			Console.WriteLine("PERMISSION_CLOSED:");
		}

		/// <summary>Anything a player could do with this writes this line.</summary>
		[SteamFunction]
		public static void TestPermissionProbe(Character self) {
			Console.WriteLine("PERMISSION_PROBE: " + self.Name);
		}
	}
}
