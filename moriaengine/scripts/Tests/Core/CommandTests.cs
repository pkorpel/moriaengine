using System;
using System.Globalization;

namespace SteamEngine.CompiledScripts {
	/// <summary>Reports and restores the administrator's position around the real .go command test.</summary>
	public static class CommandTests {
		[SteamFunction]
		public static void TestCommandPosition(Character self) {
			Console.WriteLine("COMMAND_POSITION: x=" + self.X + " y=" + self.Y + " z=" + self.Z + " m=" + self.M);
		}

		/// <summary>Restores an exact saved position from the test's "x y z m" coordinates and reports it.</summary>
		[SteamFunction]
		public static void TestRestoreCommandPosition(Character self, ScriptArgs args) {
			// Restore directly: this cleanup does not depend on the command parser it tests.
			string[] a = args.Args.Trim().Trim('"').Split(' ');
			self.P(int.Parse(a[0], CultureInfo.InvariantCulture), int.Parse(a[1], CultureInfo.InvariantCulture),
				int.Parse(a[2], CultureInfo.InvariantCulture), byte.Parse(a[3], CultureInfo.InvariantCulture));
			TestCommandPosition(self);
		}
	}
}
