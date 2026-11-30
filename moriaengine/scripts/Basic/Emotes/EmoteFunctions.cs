using System.Globalization;
using SteamEngine.Common;

namespace SteamEngine.CompiledScripts {

	/// <summary>#1608 - emotes that LScript calls: LScript has no string formatting to put the names into a sentence.</summary>
	public static class EmoteFunctions {
		/// <summary>p_kick's emote (kick.scp): "{0} kicks {1}" from loc_kick.</summary>
		[SteamFunction]
		public static void KickEmote(Character self, Character defender) {
			self.Emote(string.Format(CultureInfo.InvariantCulture, LocManager.GetEntry("loc_kick", "Kicks", Language.Default), self.Name, defender.Name));
		}
	}
}
