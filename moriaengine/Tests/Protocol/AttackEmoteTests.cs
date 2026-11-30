using System;
using System.IO;
using System.Threading;
using Xunit;

namespace SteamEngine.Tests.Protocol {
	/// <summary>#1604 - Sphere's fight-start emote seen by real clients: an onlooker (a GM) and the target (a plain player)
	/// stand side by side while the server starts fights. Server side: scripts/Tests/AttackEmoteTests.cs. The test client
	/// is 7.0.15.1: how the lines look on 3.0.6m isn't tested here.</summary>
	[Collection(AttackEmoteCollection.Name)]
	public class AttackEmoteTests {
		private const string AccountOnlooker = "attackemotea", AccountTarget = "attackemoteb";
		private const string TargetName = "Emote Cil";
		private const byte Emote = 2, Label = 6;
		private const ushort Red = 0x22;
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
		private static readonly TimeSpan NotSeen = TimeSpan.FromMilliseconds(1500);

		private readonly GameServerPairFixture fixture;

		public AttackEmoteTests(GameServerPairFixture servers) {
			this.fixture = servers;
		}

		[Fact]
		public void AFightStartShowsAsSphereShowedIt() {
			using var onlooker = this.Connect("Emote Divak", AccountOnlooker);
			this.Ask(onlooker, ".TestEnableAutoAccountCreation", "AUTO_ACCOUNT_TEST: ENABLED");
			using var target = this.Connect(TargetName, AccountTarget);
			string uid = Between(this.Ask(target, ".TestAttackEmoteTarget", "ATTACKEMOTE_TARGET:"), "uid=", " ");
			try {
				Assert.Contains("default=7 ", this.Ask(onlooker, ".TestAttackEmoteSetup \"" + uid + "\"", "ATTACKEMOTE_SETUP:")); //Sphere's literal 7

				//an NPC attacks the target: the onlooker sees the emote, the target its own label, both red over the attacker
				string npc = Between(this.Step(onlooker, "npc"), "attacker=", " end");
				var seen = Find(onlooker, "*You see " + npc + " attacking " + TargetName + "*", Wait);
				Assert.True(seen.HasValue, "The onlooker didn't see the attack emote.");
				Assert.Equal((Emote, Red), (seen.Value.Type, seen.Value.Color));
				var told = Find(target, "*" + npc + " is attacking you*", Wait);
				Assert.True(told.HasValue, "The target wasn't told.");
				Assert.Equal((Label, Red), (told.Value.Type, told.Value.Color));
				Assert.Equal(seen.Value.Uid, told.Value.Uid); //both over the attacker
				Assert.False(Find(target, "*You see " + npc, NotSeen).HasValue, "The target saw the onlookers' emote too.");

				//the same fight once more: once per engagement, not per swing
				this.Step(onlooker, "again");
				Assert.False(Find(onlooker, "*You see " + npc, NotSeen).HasValue, "The emote came again for the same fight.");
				Assert.False(Find(target, "is attacking you*", NotSeen).HasValue, "The target was told again for the same fight.");

				//a player attacks: the onlooker sees it, the attacker sees nothing about itself
				this.Step(onlooker, "player");
				Assert.True(Find(onlooker, "*You see " + TargetName + " attacking Emote Terc*", Wait).HasValue, "No emote for a player's attack.");
				Assert.False(Find(target, "*You see " + TargetName, NotSeen).HasValue, "The attacker saw its own emote.");

				//as many characters in the block as the limit: no onlookers' emote, but the target is still told
				string crowd = this.Step(onlooker, "crowd");
				Assert.Contains("attacker=Emote Davovy", crowd);
				Assert.Equal(Between(crowd, "crowd=", " "), Between(crowd, "limit=", " "));
				Assert.True(Find(target, "*Emote Davovy is attacking you*", Wait).HasValue, "The target wasn't told in a crowd.");
				Assert.False(Find(onlooker, "*You see Emote Davovy", NotSeen).HasValue, "The onlookers' emote showed in a crowd.");

				//a berserk brain says nothing to anyone
				Assert.Contains("berserk=True", this.Step(onlooker, "berserk"));
				Assert.False(Find(onlooker, "Emote Duch", NotSeen).HasValue, "A blade spirit's attack showed to the onlooker.");
				Assert.False(Find(target, "Emote Duch", NotSeen).HasValue, "A blade spirit's attack showed to the target.");
			} finally {
				this.Ask(onlooker, ".TestAttackEmoteCleanup", "ATTACKEMOTE_CLEANUP:");
			}
		}

		private string Step(TestGameClient client, string step) {
			return this.Ask(client, ".TestAttackEmoteStep \"" + step + "\"", "ATTACKEMOTE_STEP: " + step);
		}

		/// <summary>The first speech packet containing `text` within the time, or null; anything else read on the way is dropped.</summary>
		private static (uint Uid, byte Type, ushort Color, string Text)? Find(TestGameClient client, string text, TimeSpan timeout) {
			DateTime deadline = DateTime.UtcNow + timeout;
			while (true) {
				TimeSpan remaining = deadline - DateTime.UtcNow;
				if (remaining <= TimeSpan.Zero) {
					return null;
				}
				try {
					var speech = client.ReadSpeech(remaining);
					if (speech.Text.Contains(text, StringComparison.Ordinal)) {
						return speech;
					}
				} catch (TimeoutException) {
					return null;
				}
			}
		}

		private static string Between(string line, string start, string end) {
			int from = line.IndexOf(start, StringComparison.Ordinal) + start.Length;
			int to = line.IndexOf(end, from, StringComparison.Ordinal);
			return line.Substring(from, ((to < 0) ? line.Length : to) - from);
		}

		private string Ask(TestGameClient client, string command, string marker) {
			int mark = this.fixture.GameOutputSnapshot().Length;
			client.SendSpeech(command);
			Assert.True(this.fixture.WaitForGameOutputSince(marker, mark, Wait), "No " + marker + " after " + command + ":\n" + this.fixture.GameOutputSnapshot());
			string output = this.fixture.GameOutputSnapshot();
			int index = output.LastIndexOf(marker, StringComparison.Ordinal);
			int end = output.IndexOf('\n', index);
			return (end < 0) ? output.Substring(index) : output.Substring(index, end - index);
		}

		private TestGameClient Connect(string charName, string account) {
			int redirectPort = TownTestsLogin.RedirectPort(AccountOnlooker);
			Exception lastFailure = null;
			for (int attempt = 0; attempt < 40; attempt++) {
				TestGameClient game = new TestGameClient("127.0.0.1", redirectPort);
				try {
					game.SendLogin(account, account);
					game.ReadCharacterList();
					game.SendCreateCharacter(charName);
					Thread.Sleep(500);
					return game;
				} catch (Exception e) when ((e is InvalidOperationException) || (e is IOException)) {
					game.Dispose();
					lastFailure = lastFailure ?? e;
					Thread.Sleep(300);
				}
			}
			throw new TimeoutException("Could not log in as '" + charName + "' after retrying.", lastFailure);
		}
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public class AttackEmoteCollection : ICollectionFixture<GameServerPairFixture> {
		public const string Name = "AttackEmote";
	}
}
