using System;

namespace SteamEngine.CompiledScripts {

	/// <summary>Server-side helpers for Core command authority tests.</summary>
	public static class CommandPermissionTests {
		// Associates the administrator's commands with its disposable permission-test subject.
		private static readonly TagKey testedTK = TagKey.Acquire("_permissionTestSubject_");
		// Backs up the harness gate on the administrator until registered cleanup restores it.
		private static readonly TagKey previousTestCommandsOpenTK = TagKey.Acquire("_permissionTestCommandsOpen_");

		/// <summary>Records the harness gate before the permission test changes it.</summary>
		[SteamFunction]
		public static void TestPermissionBegin(Character self, ScriptArgs args) {
			bool previousTestCommandsOpen = E_CommandsAuthorization_Global.testCommandsOpen;
			self.SetTag(previousTestCommandsOpenTK, previousTestCommandsOpen);
			self.SetTag(testedTK, Thing.UidGetCharacter(Convert.ToUInt32(args.Argv[0])));
			Console.WriteLine("PERMISSION_BEGIN: " + previousTestCommandsOpen);
		}

		/// <summary>Restores the harness gate and releases the disposable character reference.</summary>
		[SteamFunction]
		public static void TestPermissionCleanup(Character self) {
			// Cleanup is registered before setup, so a failed command may leave no backup.
			if (self.GetTag(previousTestCommandsOpenTK) is bool previous) {
				E_CommandsAuthorization_Global.testCommandsOpen = previous;
			}
			self.RemoveTag(previousTestCommandsOpenTK);
			self.RemoveTag(testedTK);
			Console.WriteLine("PERMISSION_CLEANED: " + E_CommandsAuthorization_Global.testCommandsOpen);
		}

		/// <summary>The caller, an admin account, sets another account's highest plevel.</summary>
		[SteamFunction]
		public static void TestPermissionPlevel(Character self, ScriptArgs sa) {
			var tested = (Player) self.GetTag(testedTK);
			tested.Account.Promote(Convert.ToInt32(sa.Argv[0]));
			Console.WriteLine("PERMISSION_PLEVEL: " + tested.Account.MaxPLevel);
		}

		/// <summary>Changes the disposable subject's current plevel without changing maximum authority.</summary>
		[SteamFunction]
		public static void TestPermissionCurrentPlevel(Character self, ScriptArgs sa) {
			var tested = (Player) self.GetTag(testedTK);
			tested.Account.PLevel = Convert.ToByte(sa.Argv[0]);
			Console.WriteLine("PERMISSION_CURRENT: " + tested.Account.PLevel);
		}

		[SteamFunction]
		public static void TestPermissionMe(Character self) {
			Console.WriteLine("PERMISSION_ME: " + self.Account.MaxPLevel);
		}

		[SteamFunction]
		public static void TestPermissionReport(Character self) {
			var tested = (Player) self.GetTag(testedTK);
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
