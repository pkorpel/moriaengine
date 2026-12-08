using System;

namespace SteamEngine.CompiledScripts {

	/// <summary>Server-side helpers for Core command authority tests.</summary>
	public static class CommandPermissionTests {
		private static Player tested;
		private static bool previousTestCommandsOpen;

		/// <summary>Records the harness gate before the permission test changes it.</summary>
		[SteamFunction]
		public static void TestPermissionBegin(Character self) {
			previousTestCommandsOpen = E_CommandsAuthorization_Global.testCommandsOpen;
			Console.WriteLine("PERMISSION_BEGIN: " + previousTestCommandsOpen);
		}

		/// <summary>Restores the harness gate and releases the disposable character reference.</summary>
		[SteamFunction]
		public static void TestPermissionCleanup(Character self) {
			E_CommandsAuthorization_Global.testCommandsOpen = previousTestCommandsOpen;
			tested = null;
			Console.WriteLine("PERMISSION_CLEANED: " + E_CommandsAuthorization_Global.testCommandsOpen);
		}

		/// <summary>The caller, an admin account, sets another account's highest plevel.</summary>
		[SteamFunction]
		public static void TestPermissionPlevel(Character self, ScriptArgs sa) {
			tested.Account.Promote(Convert.ToInt32(sa.Argv[0]));
			Console.WriteLine("PERMISSION_PLEVEL: " + tested.Account.MaxPLevel);
		}

		/// <summary>Changes the disposable subject's current plevel without changing maximum authority.</summary>
		[SteamFunction]
		public static void TestPermissionCurrentPlevel(Character self, ScriptArgs sa) {
			tested.Account.PLevel = Convert.ToByte(sa.Argv[0]);
			Console.WriteLine("PERMISSION_CURRENT: " + tested.Account.PLevel);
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
