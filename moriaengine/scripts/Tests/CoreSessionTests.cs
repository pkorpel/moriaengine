using System;
using System.Linq;

namespace SteamEngine.CompiledScripts {
	/// <summary>Read-only session probes and owned-account cleanup for shared Core protocol tests.</summary>
	public static class CoreSessionTests {
		/// <summary>Reports ordinary-player authority and attachment without changing it.</summary>
		[SteamFunction]
		public static void TestSessionIdentity(Character self) {
			Console.WriteLine("SESSION_IDENTITY: uid=" + self.Uid + " max=" + self.Account.MaxPLevel +
				" gm=" + self.IsGM + " linked=" + (self.GameState?.Character == self));
		}

		/// <summary>Provides a private-message fence after preceding session actions.</summary>
		[SteamFunction]
		public static void TestSessionFence(Character self) {
			self.SysMessage("SESSION_FENCE");
		}

		/// <summary>Reports whether a named account remains in the world.</summary>
		[SteamFunction]
		public static void TestSessionAccountExists(Character self, ScriptArgs args) {
			string name = string.Concat(args.Argv[0]);
			Console.WriteLine("SESSION_ACCOUNT_EXISTS: " + name + " exists=" + (AbstractAccount.GetByName(name) != null));
		}

		/// <summary>Deletes only a disposable, disconnected account and verifies deletion of its characters.</summary>
		[SteamFunction]
		public static void TestSessionCleanupAccount(Character self, ScriptArgs args) {
			string name = string.Concat(args.Argv[0]);
			if (!name.StartsWith("coretest", StringComparison.Ordinal)) {
				throw new InvalidOperationException("Only a disposable Core-test account may be cleaned.");
			}
			AbstractAccount account = AbstractAccount.GetByName(name);
			if (account != null) {
				// Socket detachment must precede cleanup; do not make a broken disconnect look successful.
				if (account.IsOnline || account.Characters.Any(character => character?.GameState != null)) {
					throw new InvalidOperationException("Disconnect the owned account before cleanup.");
				}
				var characters = account.Characters.Where(character => character != null).ToArray();
				account.Delete();
				if (!IsCleaned(account) || characters.Any(character => !IsCleaned(character))) {
					throw new InvalidOperationException("Owned account cleanup left characters, plugins, trigger groups or timers.");
				}
			}
			Console.WriteLine("SESSION_ACCOUNT_CLEANED: " + name + " removed=" + (AbstractAccount.GetByName(name) == null));
		}

		/// <summary>Checks deletion and removal of the holder's instance plugins, trigger groups and timers.</summary>
		private static bool IsCleaned(PluginHolder holder) =>
			holder.IsDeleted && !holder.GetAllPlugins().Any() && !holder.GetAllTriggerGroups().Any() && !holder.GetAllTimers().Any();
	}
}
