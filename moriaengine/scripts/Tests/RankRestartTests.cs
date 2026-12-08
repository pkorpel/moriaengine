using System;

namespace SteamEngine.CompiledScripts {
	/// <summary>Server-side helpers for Tests/Protocol/RankRestartTests.cs.</summary>
	public static class RankRestartTests {
		/// <summary>Reads a saved skill-rank tag through a character's profession plugin.</summary>
		[SteamFunction]
		public static void TestRankOldSave(Character self) {
			Player player = (Player) self;
			player.Profession = (ProfessionDef) ProfessionDef.GetByDefname("profession_warrior");
			player.SetTag(TagKey.Acquire("_skillRank_"), SkillRank.Master);
			Console.WriteLine("RANK_OLD: read=" + player.SkillRank + " plugin=" + player.ProfessionPlugin.SkillRank
				+ " tagLeft=" + (player.GetTag(TagKey.Acquire("_skillRank_")) != null));
		}

		/// <summary>Reports the rank through profession changes and removal.</summary>
		[SteamFunction]
		public static void TestRankChangeProfession(Character self) {
			Player player = (Player) self;
			player.Profession = (ProfessionDef) ProfessionDef.GetByDefname("profession_mage");
			string changed = player.SkillRank + "/" + player.ProfessionName;
			player.Profession = null;
			string none = player.SkillRank.ToString();
			player.Profession = (ProfessionDef) ProfessionDef.GetByDefname("profession_warrior");
			Console.WriteLine("RANK_CHANGED: changed=" + changed + " none=" + none + " back=" + player.SkillRank + " title=" + player.Title);
		}

		[SteamFunction]
		public static void TestRankSave(Character self) {
			((Player) self).SkillRank = SkillRank.Grandmaster;
			Console.WriteLine("RANK_SAVE: " + ((Player) self).ProfessionPlugin.SkillRank);
		}

		/// <summary>Reports persisted ranks for the caller's characters.</summary>
		[SteamFunction]
		public static void TestRankLoaded(Character self) {
			// Inspect every character, including the one from the preceding boot.
			foreach (AbstractCharacter ch in self.Account.Characters) {
				Player player = ch as Player;
				if ((player != null) && (player.ProfessionPlugin != null)) {
					Console.WriteLine("RANK_LOADED: " + player.Name + " " + player.ProfessionPlugin.SkillRank);
				}
			}
		}
	}
}
