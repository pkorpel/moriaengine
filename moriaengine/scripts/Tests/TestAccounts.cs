using System.Reflection;

namespace SteamEngine.CompiledScripts {
	/// <summary>Account authority for test helpers, independent of which account the server created first.</summary>
	public static class TestAccounts {
		private static readonly FieldInfo maxPlevelField = typeof(AbstractAccount).GetField("maxPlevel", BindingFlags.NonPublic | BindingFlags.Instance);

		/// <summary>Sets the account's current plevel, first raising its maximum when that is lower. The PLevel setter
		/// clamps to the maximum, which only the server's first account has at full, so a plain assignment gives GM
		/// authority only by account creation order. The engine raises the maximum only through Account.Promote, which
		/// needs an admin as Globals.Src, and a Test command runs as the player itself.
		/// Commands are authorized against the maximum, so it stays raised after the caller lowers the plevel again.</summary>
		public static void SetPLevel(AbstractAccount account, int plevel) {
			// Raise the cap first because the PLevel setter clamps the requested value to it.
			if (account.MaxPLevel < plevel) {
				maxPlevelField.SetValue(account, (byte) plevel);
			}
			account.PLevel = (byte) plevel;
		}

		/// <summary>Sets both the account's maximum and current plevel, lowering them too, so a typed command is authorized
		/// exactly as for an account of that plevel.</summary>
		public static void SetMaxPLevel(AbstractAccount account, int plevel) {
			maxPlevelField.SetValue(account, (byte) plevel);
			account.PLevel = (byte) plevel;
		}
	}
}
