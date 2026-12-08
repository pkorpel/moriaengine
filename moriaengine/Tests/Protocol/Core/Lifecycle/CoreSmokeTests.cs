using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using SteamEngine.CompiledScripts;
using Xunit;

namespace SteamEngine.Tests.Protocol.Core.Lifecycle {
	/// <summary>One ordinary player's public actions reach an admin observer before and after a saved-world recompile.</summary>
	/// <remarks>
	/// <list type="bullet">
	/// <item><description>Persistence roundtrip (accounts, characters/items, tags, timers, plugins).</description></item>
	/// <item><description>Live recompile (script assembly replacement, connected-session relinking).</description></item>
	/// <item><description>Observer visibility (appearance, speech, turning/walking, equipment updates).</description></item>
	/// <item><description>Item handling (pickup/drop, backpack transfer, equipping/unequipping).</description></item>
	/// <item><description>Command and skill dispatch (.UseHand, Tracking dialog and cancellation).</description></item>
	/// <item><description>Potion use (strength change, sound, visual effect, item deletion).</description></item>
	/// <item><description>Saved timer expiration (plugin removal, strength restoration).</description></item>
	/// </list>
	/// </remarks>
	[Collection(CoreSmokeCollection.Name)]
	public sealed class CoreSmokeTests {
		private const string StateMarker = "CORE_SMOKE_STATE: ";
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

		/// <summary>Exercises the same live sessions, objects and gameplay paths on both sides of a script/world reload.</summary>
		[Fact]
		public void AnObserverSeesThePlayerActBeforeAndAfterRecompile() {
			// This lifecycle test owns its pair: recompile replaces the world underneath every live connection.
			var fixture = new GameServerPairWithAdminFixture();
			GameServerPairFixture servers = fixture.Servers;
			var (originalSnapshots, originalDates) = CaptureExistingSaves(fixture);
			try {
				// The first account is the permanent admin and only observes/configures the scene.
				// A separate auto-created account keeps the actor on ordinary-player permission and movement paths.
				using var observer = fixture.ConnectAdmin();
				var (actor, characters) = TestGameClient.Connect("coresmokeactor", "coresmokeactor");
				Exception scenarioFailure = null;
				try {
					Scene initial = CreateActorAndScene(servers, actor, observer, characters);
					Scene saved = ExerciseBeforeRecompile(servers, actor, observer, initial);
					Scene loaded = RecompileAndVerifyPersistence(servers, observer, saved);
					loaded = VerifySavedEffectExpires(servers, observer, initial, loaded);
					ExerciseAfterRecompile(servers, actor, observer, initial, loaded);
				} catch (Exception error) {
					// Retain the scenario error so a second failure during cleanup cannot hide it.
					scenarioFailure = error;
					throw;
				} finally {
					DisconnectAndDeleteActor(servers, actor, observer, scenarioFailure);
				}
			} finally {
				StopServersAndRemoveCreatedSaves(fixture, originalSnapshots, originalDates);
			}
		}

		/// <summary>Records the saves to preserve during teardown; stops the pair if the baseline cannot be read.</summary>
		private static (HashSet<string> Snapshots, HashSet<string> Dates) CaptureExistingSaves(GameServerPairWithAdminFixture fixture) {
			string saves = Path.Combine(fixture.Servers.RepoRoot, "saves");
			try {
				// Record existing snapshots so teardown removes only saves produced while this pair owns the ports.
				return (SnapshotDirectories(saves).ToHashSet(StringComparer.Ordinal),
					Directory.GetDirectories(saves).ToHashSet(StringComparer.Ordinal));
			} catch {
				fixture.Dispose();
				throw;
			}
		}

		/// <summary>Creates the ordinary character and scene, and verifies that the observer receives their initial appearance.</summary>
		private static Scene CreateActorAndScene(GameServerPairFixture servers, TestGameClient actor,
				TestGameClient observer, string[] characters) {
			Assert.All(characters, character => Assert.Null(character));
			actor.SendCreateCharacter("Smoke Actor");
			actor.ReadPacketPayload(0x55, Wait);

			// Setup reports serials and geometry, but every interaction in the exercise phases comes from client packets.
			Scene initial = State(servers, observer, ".TestCoreSmokeSetup");
			Assert.Equal(1, initial.PLevel);
			ExpectPackets(observer,
				(0x78, "actor entering view", p => Uid(p, 2) == initial.Actor),
				(0x1A, "ground torch", p => GroundItem(p, initial.Torch, initial.TorchModel, initial.X, initial.Y, initial.Z)),
				(0x1A, "ground marker", p => Uid(p, 2) == initial.Ground),
				(0x1A, "first potion", p => Uid(p, 2) == initial.BeforePotion),
				(0x1A, "saved second potion", p => Uid(p, 2) == initial.AfterPotion));
			return initial;
		}

		/// <summary>Exercises the fresh scene and returns the resulting item, character and plugin state to save.</summary>
		private static Scene ExerciseBeforeRecompile(GameServerPairFixture servers, TestGameClient actor,
				TestGameClient observer, Scene initial) {
			ExercisePlayer(actor, observer, initial, beforeReload: true);

			// Capture the changed world, not just setup: lit equipped torch, consumed first potion,
			// untouched ground marker/second potion, and an active strength-effect plugin.
			// Bound the existing potion timer so expiration is exercised without waiting its full gameplay duration.
			Scene saved = State(servers, observer, ".TestCoreSmokePrepareSave");
			Assert.True(saved.Equipped && saved.GroundPresent && saved.Effect && saved.Linked);
			Assert.True(saved.EffectSecondsLeft > 0, "The potion effect must have an armed timer before saving.");
			Assert.False(saved.BeforeExists);
			Assert.True(saved.AfterExists);
			Assert.True(saved.Strength > initial.Strength);
			Assert.Equal(0xA12, saved.TorchModel);
			return saved;
		}

		/// <summary>Recompiles on the live connections, verifies saved state and returns the loaded scene ready to drink again.</summary>
		private static Scene RecompileAndVerifyPersistence(GameServerPairFixture servers, TestGameClient observer, Scene saved) {
			// The production command saves, replaces the scripts/world and relinks these same connections.
			int mark = servers.GameOutputSnapshot().Length;
			observer.SendSpeech(".serv.recompile");
			Assert.True(servers.WaitForGameOutputSince("Script recompiling finished.", mark, TimeSpan.FromSeconds(240)),
				"Recompile did not finish:\n" + servers.GameOutputSnapshot().Substring(mark));

			// Broadcasts use ASCII speech (43-byte payload header, then text and one terminating NUL),
			// unlike the player's Unicode speech. Require delivery to the observer as well as a log line.
			ExpectPackets(observer, (0x1C, "recompile completion",
				p => Encoding.ASCII.GetString(p, 43, p.Length - 44) == "Script recompiling finished."));
			Scene loaded = State(servers, observer);

			// A fresh assembly must report a new generation, while every saved scene field stays equal.
			// Compare the decreasing timer separately; it must still be armed, not paused/missing or reset longer.
			// Timer remainder and cooldown readiness are excluded from the exact equality of other saved state.
			Assert.NotEqual(saved.Generation, loaded.Generation);
			Assert.InRange(loaded.EffectSecondsLeft, double.Epsilon, saved.EffectSecondsLeft);
			Assert.Equal(saved with {
				Generation = loaded.Generation, CanDrink = loaded.CanDrink, EffectSecondsLeft = loaded.EffectSecondsLeft
			}, loaded);

			// Respect the saved potion cooldown even when compilation is faster than that cooldown.
			DateTime deadline = DateTime.UtcNow + Wait;
			while (!loaded.CanDrink && DateTime.UtcNow < deadline) {
				Thread.Sleep(100);
				loaded = State(servers, observer);
			}
			Assert.True(loaded.CanDrink, "The saved potion cooldown did not expire.");
			return loaded;
		}

		/// <summary>Waits for the saved effect's own timer to remove its plugin and restore the original strength.</summary>
		private static Scene VerifySavedEffectExpires(GameServerPairFixture servers, TestGameClient observer,
				Scene initial, Scene loaded) {
			// Observe only: do not rearm the loaded timer, delete its plugin or restore the actor's stat in a helper.
			// This must finish before the second potion can replace the effect and hide a broken expiration.
			DateTime deadline = DateTime.UtcNow + Wait;
			while (loaded.Effect && DateTime.UtcNow < deadline) {
				Thread.Sleep(100);
				loaded = State(servers, observer);
			}
			Assert.False(loaded.Effect, "The saved potion effect's timer did not expire after reload.");
			Assert.Equal(-1, loaded.EffectSecondsLeft);
			Assert.Equal(initial.Strength, loaded.Strength);
			return loaded;
		}

		/// <summary>Repeats the client interactions after reload and verifies that both potions are gone and the actor is back.</summary>
		private static void ExerciseAfterRecompile(GameServerPairFixture servers, TestGameClient actor,
				TestGameClient observer, Scene initial, Scene loaded) {
			// Repeat on loaded objects; old packets are fenced out by this phase's unique speech.
			ExercisePlayer(actor, observer, loaded, beforeReload: false);
			Scene finished = State(servers, observer);

			// Both potions are gone and the same actor has walked back to the original tile.
			Assert.True(finished.Equipped && finished.GroundPresent && finished.Effect && finished.Linked);
			Assert.False(finished.BeforeExists || finished.AfterExists);
			Assert.Equal(initial.X, finished.X);
			Assert.Equal(initial.Y, finished.Y);
			Assert.Equal(initial.Z, finished.Z);
		}

		/// <summary>Disconnects and deletes the actor, reporting both failures if the scenario and cleanup fail.</summary>
		private static void DisconnectAndDeleteActor(GameServerPairFixture servers, TestGameClient actor,
				TestGameClient observer, Exception scenarioFailure) {
			try {
				// Deletion follows observed socket detachment, even if an assertion or setup failed.
				int mark = servers.GameOutputSnapshot().Length;
				int port = actor.LocalPort;
				actor.Dispose();
				Assert.True(servers.WaitForGameOutputSince("IP=127.0.0.1:" + port + ") closed:", mark, Wait),
					"The smoke actor did not disconnect.");
				Assert.Contains("True", CommandPermissionTests.Ask(servers, observer,
					".TestCoreSmokeCleanup", "CORE_SMOKE_CLEANED:"));
			} catch (Exception cleanupFailure) when (scenarioFailure != null) {
				throw new AggregateException("The smoke scenario and its cleanup both failed.", scenarioFailure, cleanupFailure);
			}
		}

		/// <summary>Stops the pair and removes only snapshots and empty date folders absent from the original baseline.</summary>
		private static void StopServersAndRemoveCreatedSaves(GameServerPairWithAdminFixture fixture,
				HashSet<string> originalSnapshots, HashSet<string> originalDates) {
			string saves = Path.Combine(fixture.Servers.RepoRoot, "saves");

			// Capture ownership while holding the fixture's port lock; stop processes before removing their snapshots.
			string[] createdSnapshots;
			string[] createdDates;
			try {
				createdSnapshots = SnapshotDirectories(saves).Except(originalSnapshots).ToArray();
				createdDates = Directory.GetDirectories(saves).Except(originalDates).ToArray();
			} finally {
				fixture.Dispose();
			}
			foreach (string snapshot in createdSnapshots) {
				Directory.Delete(snapshot, recursive: true);
			}
			foreach (string date in createdDates) {
				if (!Directory.EnumerateFileSystemEntries(date).Any()) {
					Directory.Delete(date);
				}
			}
		}

		/// <summary>Drives one happy-path interaction per area, checking public packets on the observer.</summary>
		private static void ExercisePlayer(TestGameClient actor, TestGameClient observer, Scene scene, bool beforeReload) {
			// Phase name plus the persisted token distinguishes this speech from all earlier traffic.
			// Reading through it on the observer drains older packets before any action assertion below.
			string speech = "core smoke " + (beforeReload ? "before " : "after ") + scene.Token;
			actor.SendSpeech(speech);
			ExpectPackets(observer, (0xAE, "player speech", p => Speech(p, speech, scene.Actor)));

			// The torch starts on the ground in the first phase and equipped in the second.
			// Both paths begin with dragging it, then dropping it at the actor's current world coordinates.
			actor.SendPickUpItem((uint) scene.Torch, 1);
			ExpectPackets(observer, (0x1D, "picked-up torch removed", p => Uid(p, 0) == scene.Torch));
			actor.SendDropItem((uint) scene.Torch, (ushort) scene.X, (ushort) scene.Y, (sbyte) scene.Z, -1);
			ExpectPackets(observer, (0x1A, "dropped torch", p => GroundItem(p, scene.Torch, scene.TorchModel, scene.X, scene.Y, scene.Z)));

			// Open the backpack through the client before using it. Its contents update is private to the actor;
			// the observer only sees the torch disappear from the ground, not where inside the pack it lands.
			actor.SendDoubleClick((uint) scene.Pack);
			actor.ReadPacketPayload(0x24, Wait);
			actor.SendPickUpItem((uint) scene.Torch, 1);
			ExpectPackets(observer, (0x1D, "torch leaving ground", p => Uid(p, 0) == scene.Torch));
			actor.SendDropItem((uint) scene.Torch, 30, 30, 0, scene.Pack);
			actor.ReadContainerItem((uid, _, container) => (uid & 0x3FFFFFFF) == scene.Torch &&
				(container & 0x3FFFFFFF) == scene.Pack, Wait);

			// Equipping is public again: verify the same item, appearance, layer and wearer on the other client.
			actor.SendPickUpItem((uint) scene.Torch, 1);
			actor.SendDropToWearItem((uint) scene.Torch, (uint) scene.Actor);
			ExpectPackets(observer, (0x2E, "equipped torch", p => Uid(p, 0) == scene.Torch &&
				U16(p, 4) == scene.TorchModel && p[7] == scene.TorchLayer &&
				Uid(p, 8) == scene.Actor && U16(p, 12) == scene.TorchColor));

			// .UseHand dispatches to the equipped torch, whose double-click sets model 0xA12 (lit).
			// After reload it is already lit; the command still sends the equipment update to the observer.
			actor.SendSpeech(".UseHand");
			ExpectPackets(observer, (0x2E, "UseHand reached the torch", p => Uid(p, 0) == scene.Torch &&
				U16(p, 4) == 0xA12 && p[7] == scene.TorchLayer && Uid(p, 8) == scene.Actor));

			// Setup faces the actor away from the outward route. After reload it faces outward, so reversing
			// also needs a turn. Sequence numbers continue on the same connection: 0/1 outward, 2/3 back.
			// Verify both local acknowledgements and public facing/position updates, not a server-side teleport.
			int direction = beforeReload ? scene.Direction : (scene.Direction + 4) % 8;
			byte sequence = beforeReload ? (byte) 0 : (byte) 2;
			actor.SendMoveRequest(direction, false, sequence);
			ExpectPackets(actor, (0x22, "turn acknowledged", p => p[0] == sequence));
			ExpectPackets(observer, (0x77, "turn broadcast", p => MobileAt(p, scene.Actor, scene.X, scene.Y, scene.Z, direction)));
			actor.SendMoveRequest(direction, false, ++sequence);
			ExpectPackets(actor, (0x22, "step acknowledged", p => p[0] == sequence));
			int x = beforeReload ? scene.StepX : scene.OriginX;
			int y = beforeReload ? scene.StepY : scene.OriginY;
			int z = beforeReload ? scene.StepZ : scene.OriginZ;
			ExpectPackets(observer, (0x77, "step broadcast", p => MobileAt(p, scene.Actor, x, y, z, direction)));

			// Selecting Tracking opens its deterministic category dialog; this does not assert a random skill roll.
			// The dialog is private to the actor and is cancelled through a real client response.
			actor.SendSkillUse((int) SkillName.Tracking);
			var dialog = actor.ReadGumpDialogWithStrings(Wait);
			Assert.Contains("What do you wish to track?", dialog.Strings);
			Assert.Contains("Animals", dialog.Strings);
			actor.SendGumpResponse(dialog.GumpUid, 0);

			// Each phase consumes its own ground potion. Sound, sparkle and deletion can arrive in any order;
			// require all three on the observer. The caller separately checks the actor's strength/plugin state.
			int potion = beforeReload ? scene.BeforePotion : scene.AfterPotion;
			actor.SendDoubleClick((uint) potion);
			ExpectPackets(observer,
				(0x54, "drinking sound", p => U16(p, 1) == 0x31 && U16(p, 5) == x && U16(p, 7) == y),
				(0xC0, "potion sparkle", p => Uid(p, 1) == scene.Actor && U16(p, 9) == 0x373A),
				(0x1D, "consumed potion deleted", p => Uid(p, 0) == potion));
		}

		/// <summary>Consumes each required event once, in any arrival order, with a single bounded deadline.</summary>
		private static void ExpectPackets(TestGameClient client,
				params (byte Id, string Name, Func<byte[], bool> Matches)[] expected) {
			var pending = expected.ToList();
			var seen = new List<string>();
			DateTime deadline = DateTime.UtcNow + Wait;
			while (pending.Count != 0) {
				// Consume every packet once so expecting one event cannot discard another event from the same action.
				TimeSpan remaining = deadline - DateTime.UtcNow;
				if (remaining <= TimeSpan.Zero) {
					Assert.Fail("Missing: " + string.Join(", ", pending.Select(p => p.Name)) + "; seen: " + string.Join(", ", seen));
				}
				(byte id, byte[] payload) packet;
				try {
					packet = client.ReadPacket(remaining);
				} catch (TimeoutException e) {
					throw new Xunit.Sdk.XunitException("Missing: " + string.Join(", ", pending.Select(p => p.Name)) + "; " + e.Message);
				}
				seen.Add("0x" + packet.id.ToString("X2"));
				int index = pending.FindIndex(p => p.Id == packet.id && p.Matches(packet.payload));
				if (index >= 0) {
					pending.RemoveAt(index);
				}
			}
		}

		/// <summary>Reads scene JSON from setup/preparation or the read-only state command used for reload comparisons.</summary>
		private static Scene State(GameServerPairFixture servers, TestGameClient observer, string command = ".TestCoreSmokeState") {
			string line = CommandPermissionTests.Ask(servers, observer, command, StateMarker);
			return JsonSerializer.Deserialize<Scene>(line.Substring(StateMarker.Length));
		}

		/// <summary>Matches a ground-item packet, accounting for optional stack amount and direction fields.</summary>
		private static bool GroundItem(byte[] p, int uid, int model, int x, int y, int z) {
			// Payloads omit the opcode but retain the dynamic packet's two-byte length.
			// The serial's high bit inserts an amount after the model; X's high bit inserts a direction before Z.
			int offset = (BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(2)) & 0x80000000) != 0 ? 10 : 8;
			int rawX = U16(p, offset);
			int rawY = U16(p, offset + 2);
			int zOffset = offset + 4 + ((rawX & 0x8000) != 0 ? 1 : 0);
			return Uid(p, 2) == uid && U16(p, 6) == model &&
				(rawX & 0x7FFF) == x && (rawY & 0x3FFF) == y && (sbyte) p[zOffset] == z;
		}

		/// <summary>Matches a mobile-update packet's serial, position and facing, ignoring movement flags.</summary>
		private static bool MobileAt(byte[] p, int uid, int x, int y, int z, int direction) =>
			Uid(p, 0) == uid && U16(p, 6) == x && U16(p, 8) == y && (sbyte) p[10] == z && (p[11] & 7) == direction;

		/// <summary>Matches Unicode speech text and, when supplied, the speaker's serial.</summary>
		private static bool Speech(byte[] p, string text, int? uid = null) =>
			(!uid.HasValue || Uid(p, 2) == uid.Value) && Encoding.BigEndianUnicode.GetString(p, 47, p.Length - 49) == text;

		/// <summary>Decodes a flagged big-endian serial: bytes 40 00 00 09 at offset zero yield 9.</summary>
		private static int Uid(byte[] p, int offset) => (int) (BinaryPrimitives.ReadUInt32BigEndian(p.AsSpan(offset)) & 0x3FFFFFFF);
		/// <summary>Decodes a big-endian unsigned word: bytes 0A 12 at offset zero yield 2578.</summary>
		private static int U16(byte[] p, int offset) => BinaryPrimitives.ReadUInt16BigEndian(p.AsSpan(offset));

		/// <summary>Enumerates timestamped snapshots inside the save root's date folders, not the date folders themselves.</summary>
		private static IEnumerable<string> SnapshotDirectories(string saves) =>
			Directory.GetDirectories(saves).SelectMany(Directory.GetDirectories);

		/// <summary>
		/// Immutable report from the server helper: assembly/scene identity, object serials, current/saved route,
		/// item state, potion effect/cooldown and session linkage. Record equality compares saved state after
		/// the caller normalizes the intentionally changing generation, timer remainder and cooldown readiness.
		/// </summary>
		private sealed record Scene(string Generation, string Token, int Actor, int Torch, int Pack, int Ground,
			int BeforePotion, int AfterPotion, int X, int Y, int Z, int M,
			int OriginX, int OriginY, int OriginZ, int StepX, int StepY, int StepZ, int Direction,
			int TorchModel, int TorchColor, int TorchLayer, bool Equipped, bool GroundPresent,
			bool BeforeExists, bool AfterExists, int Strength, bool Effect, double EffectSecondsLeft,
			bool CanDrink, int PLevel, bool Linked);
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public sealed class CoreSmokeCollection {
		public const string Name = "CoreSmoke";
	}
}
