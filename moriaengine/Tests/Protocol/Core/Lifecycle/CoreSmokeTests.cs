using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using SteamEngine.CompiledScripts;
using Xunit;
using static SteamEngine.Tests.Fixtures.WorldPackets;

namespace SteamEngine.Tests.Protocol.Core.Lifecycle {
	/// <summary>
	/// One ordinary player's public actions reach an admin observer before and after the world is saved and reloaded,
	/// once by a live recompile and once by a full restart of both servers.
	/// </summary>
	/// <remarks>
	/// <list type="bullet">
	/// <item><description>Clean boots: no ERROR or WARNING before "Init done.", on a new world and on a saved one.</description></item>
	/// <item><description>Persistence roundtrip (accounts, characters/items, tags, timers, plugins whose defs are made in code, GM region edits).</description></item>
	/// <item><description>Live recompile (script assembly replacement, connected-session relinking).</description></item>
	/// <item><description>Restart (compiled scripts reused, GameCore before AuxiliaryServer, AuxiliaryServer restarted, relog, save buffers reserved).</description></item>
	/// <item><description>Observer visibility (appearance, speech, turning/walking, equipment updates).</description></item>
	/// <item><description>Item handling (pickup/drop, backpack transfer, equipping/unequipping, a dupe keeping plugin order).</description></item>
	/// <item><description>Command and skill dispatch (.UseHand, Tracking dialog and cancellation).</description></item>
	/// <item><description>Potion use (strength change, sound, visual effect, item deletion).</description></item>
	/// <item><description>Saved timer expiration, effects giving their stats back, and stale-Globals timer removal.</description></item>
	/// </list>
	/// </remarks>
	[Collection(CoreSmokeCollection.Name)]
	public sealed class CoreSmokeTests {
		private const string StateMarker = "CORE_SMOKE_STATE: ";
		private const string ActorAccount = "coresmokeactor";
		private const string ActorName = "Smoke Actor";
		private static readonly TimeSpan Wait = TimeSpan.FromSeconds(15);

		/// <summary>Runs the scene across a live recompile, with the same connections on both sides.</summary>
		[Fact]
		public void AnObserverSeesThePlayerActBeforeAndAfterRecompile() => RunScene(Recompile);

		/// <summary>Runs the scene across a full restart from the saved world, relogging both characters.</summary>
		[Fact]
		public void AnObserverSeesThePlayerActBeforeAndAfterRestart() => RunScene(Restart);

		/// <summary>
		/// Builds and exercises the scene, reloads the world with <paramref name="reload"/>, checks that the saved scene came back
		/// unchanged and works the same. This lifecycle test owns its servers: the reload replaces the world under every client.
		/// </summary>
		private static void RunScene(Func<Session, Scene> reload) {
			var session = new Session { Fixture = new GameServerPairWithAdminFixture() };
			SaveSnapshots saves = null;
			TestCleanup.Run(() => {
				saves = SaveSnapshots.Record(session.Servers);
				session.Servers.AssertCleanBoot();
				// The first account is the permanent admin and only observes/configures the scene.
				// A separate auto-created account keeps the actor on ordinary-player permission and movement paths.
				session.Observer = session.Fixture.ConnectAdmin();
				var (actor, characters) = TestGameClient.Connect(ActorAccount, ActorAccount);
				session.Actor = actor;
				TestCleanup.Run(() => {
					Scene initial = CreateActorAndScene(session, characters);
					Scene saved = ExerciseBeforeReload(session, initial);
					Scene loaded = VerifyPersistence(session, saved, reload(session));
					loaded = VerifySavedEffectsEnd(session, initial, loaded);
					Assert.DoesNotContain("CORE_SMOKE_STALE_TIMER: old Globals callback",
						session.Servers.GameOutputSnapshot().Substring(session.TimerMark));
					ExerciseAfterReload(session, initial, loaded);
				}, () => DisconnectAndDeleteActor(session));
			}, () => {
				// Stop the processes before removing the snapshots they wrote.
				session.Observer?.Dispose();
				session.Fixture.Dispose();
				saves?.RemoveCreated();
			});
		}

		/// <summary>Creates the ordinary character and scene, and verifies that the observer receives their initial appearance.</summary>
		private static Scene CreateActorAndScene(Session session, string[] characters) {
			TestGameClient actor = session.Actor;
			TestGameClient observer = session.Observer;
			Assert.All(characters, character => Assert.Null(character));
			actor.SendCreateCharacter(ActorName);
			actor.ReadPacketPayload(0x55, Wait);

			// Setup reports serials and geometry, but every interaction in the exercise phases comes from client packets.
			Scene initial = State(session, ".TestCoreSmokeSetup");
			Assert.Equal(1, initial.PLevel);
			observer.ExpectPackets(
				(0x78, "actor entering view", p => Uid(p, 2) == initial.Actor),
				(0x1A, "ground torch", p => GroundItem(p, initial.Torch, initial.TorchModel, initial.X, initial.Y, initial.Z)),
				(0x1A, "ground marker", p => Uid(p, 2) == initial.Ground),
				(0x1A, "first potion", p => Uid(p, 2) == initial.BeforePotion),
				(0x1A, "saved second potion", p => Uid(p, 2) == initial.AfterPotion));

			// Every plugin made in code is in place, and the effects took their stats.
			Assert.Equal("queue,tracker,paralyze,discord,warcry,charge,ignition,poison,crafting,snoop", initial.Plugins);
			Assert.Equal(6, initial.PluginOrder.Split(',').Length);
			Assert.NotEqual(initial.SheepBefore, initial.SheepStats);
			Assert.NotEqual(initial.RegenBefore, initial.Regen);

			// One archive region deleted and one created by a GM: the count stays, one fewer comes from the archive,
			// and only the edited one is an archive region marked as GM-edited.
			Assert.Equal("all=769 fromScripts=768 gmEdited=1 edited=0x88c0 editedGm=True editedFromScripts=True " +
				"events=r_doly_nohorse resources=r_doly deleted=True created=Test GM Region " +
				"at100=a_test_gm_region at4740=a_Ereborsky_dul", initial.Regions);

			// A dupe's plugins hear its triggers in the original's order, the newest first.
			string dupe = Fixtures.TestCommands.Ask(session.Servers, observer, ".TestCoreSmokeDupe", "CORE_SMOKE_DUPE:");
			Assert.EndsWith("original=p_hunger,p_hidden,p_craftingProcess,p_convict copy=p_hunger,p_hidden,p_craftingProcess,p_convict", dupe);
			return initial;
		}

		/// <summary>Exercises the fresh scene and returns the resulting item, character and plugin state to save.</summary>
		private static Scene ExerciseBeforeReload(Session session, Scene initial) {
			ExercisePlayer(session.Actor, session.Observer, initial, beforeReload: true, sequence: 0);
			session.Sequence = 2;

			// Capture the changed world, not just setup: lit equipped torch, consumed first potion,
			// untouched ground marker/second potion, and an active strength-effect plugin.
			// Bound the existing potion timer so expiration is exercised without waiting its full gameplay duration.
			Scene saved = State(session, ".TestCoreSmokePrepareSave");
			Assert.True(saved.Equipped && saved.GroundPresent && saved.Effect && saved.Linked);
			Assert.True(saved.EffectSecondsLeft > 0, "The potion effect must have an armed timer before saving.");
			Assert.False(saved.BeforeExists);
			Assert.True(saved.AfterExists);
			Assert.True(saved.Strength > initial.Strength);
			Assert.Equal(0xA12, saved.TorchModel);

			// A timer attached to Globals survives only if the reload saves and loads the current world's timers.
			Fixtures.TestCommands.Ask(session.Servers, session.Observer, ".TestCoreSmokeArmTimerProbes", "CORE_SMOKE_TIMERS_ARMED: count=500");
			return saved;
		}

		/// <summary>Recompiles on the live connections and returns the reloaded scene.</summary>
		private static Scene Recompile(Session session) {
			GameServerPairFixture servers = session.Servers;
			TestGameClient observer = session.Observer;

			// The production command saves, replaces the scripts/world and relinks these same connections.
			// A callback from the replaced world can only come after this point.
			int mark = servers.GameOutputSnapshot().Length;
			session.TimerMark = mark;
			observer.SendSpeech(".serv.recompile");
			Assert.True(servers.WaitForGameOutputSince("Script recompiling finished.", mark, TimeSpan.FromSeconds(240)),
				"Recompile did not finish:\n" + servers.GameOutputSnapshot().Substring(mark));

			// Broadcasts use ASCII speech (43-byte payload header, then text and one terminating NUL),
			// unlike the player's Unicode speech. Require delivery to the observer as well as a log line.
			observer.ExpectPackets((0x1C, "recompile completion", p => Broadcast(p) == "Script recompiling finished."));
			return State(session);
		}

		/// <summary>
		/// Saves with a GM's .save, stops both servers, boots the saved world with GameCore first, restarts AuxiliaryServer
		/// while GameCore stays up, relogs both characters and returns the reloaded scene.
		/// </summary>
		private static Scene Restart(Session session) {
			// Save through the GM command; stopping the processes afterwards saves nothing more.
			session.Observer.SendSpeech(".save");
			session.Observer.ExpectPackets((0x1C, "save completion", p => Broadcast(p) == "Saving finished."));
			session.Actor.Dispose();
			session.Actor = null;
			session.Observer.Dispose();
			session.Observer = null;
			session.Fixture.Dispose();

			// The boot reuses the scripts the first one compiled: no source changed in between.
			session.Fixture = GameServerPairWithAdminFixture.BootSavedWorldWithoutAuxiliary();
			GameServerPairFixture servers = session.Servers;
			session.TimerMark = 0;
			servers.AssertCleanBoot();
			string boot = servers.GameOutputSnapshot();
			Assert.Contains("Reused compiled C# scripts, no source changed.", boot);
			Assert.DoesNotContain("Done compiling", boot);

			// GameCore keeps its world and its clients while AuxiliaryServer restarts, and lists itself again.
			servers.StartAuxiliary();
			session.Observer = session.Fixture.ConnectAdmin();
			servers.StopAuxiliary();
			Assert.False(servers.GameProcessHasExited);
			servers.StartAuxiliary();
			var (actor, characters) = TestGameClient.Connect(ActorAccount, ActorAccount);
			session.Actor = actor;
			Fixtures.TestCommands.Select(actor, characters, ActorName);
			actor.ReadPacketPayload(0x55, Wait);
			session.Sequence = 0;

			// #1360 - before this boot's first save, loading the world reserved the buffers that save needs.
			Assert.Contains("loaded=True reserved=True",
				Fixtures.TestCommands.Ask(servers, session.Observer, ".TestCoreSmokeSavePool", "CORE_SMOKE_SAVE_POOL:"));

			// The reused scripts save the world too.
			session.Observer.SendSpeech(".save");
			session.Observer.ExpectPackets((0x1C, "save with the reused scripts", p => Broadcast(p) == "Saving finished."));
			return State(session);
		}

		/// <summary>Checks the reloaded scene against the saved one and waits for the loaded timers to run.</summary>
		private static Scene VerifyPersistence(Session session, Scene saved, Scene loaded) {
			GameServerPairFixture servers = session.Servers;
			TestGameClient observer = session.Observer;

			// A fresh assembly must report a new generation, while every saved scene field stays equal.
			// Compare the decreasing timer separately; it must still be armed, not paused/missing or reset longer.
			// Timer remainder and cooldown readiness are excluded from the exact equality of other saved state.
			Assert.NotEqual(saved.Generation, loaded.Generation);
			Assert.InRange(loaded.EffectSecondsLeft, double.Epsilon, saved.EffectSecondsLeft);
			Assert.Equal(saved with {
				Generation = loaded.Generation, CanDrink = loaded.CanDrink, EffectSecondsLeft = loaded.EffectSecondsLeft
			}, loaded);

			// Wait for loaded dispatch without deleting the probes or assuming the worker has already run.
			DateTime timerDeadline = DateTime.UtcNow + Wait;
			string timerReport;
			do {
				timerReport = Fixtures.TestCommands.Ask(servers, observer,
					".TestCoreSmokeCheckTimerProbes", "CORE_SMOKE_TIMERS: ");
				Assert.Equal(500, ParseInt(timerReport, "found"));
				if (ParseInt(timerReport, "fired") > 0) {
					break;
				}
				Thread.Sleep(100);
			} while (DateTime.UtcNow < timerDeadline);
			Assert.True(ParseInt(timerReport, "fired") > 0, timerReport);

			// Respect the saved potion cooldown even when the reload is faster than that cooldown.
			DateTime deadline = DateTime.UtcNow + Wait;
			while (!loaded.CanDrink && DateTime.UtcNow < deadline) {
				Thread.Sleep(100);
				loaded = State(session);
			}
			Assert.True(loaded.CanDrink, "The saved potion cooldown did not expire.");
			return loaded;
		}

		/// <summary>Reads a named integer field: report "CORE_SMOKE_TIMERS: found=500 fired=4" and name "fired" yield 4.</summary>
		private static int ParseInt(string report, string name) {
			var match = Regex.Match(report, @"\b" + name + @"=(\d+)");
			Assert.True(match.Success, "No " + name + " in: " + report);
			return int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
		}

		/// <summary>
		/// Ends discordance and ignition, which must give back the stats they took, and waits for the saved potion effect's own
		/// timer to remove its plugin and restore the original strength.
		/// </summary>
		private static Scene VerifySavedEffectsEnd(Session session, Scene initial, Scene loaded) {
			Assert.Contains("sheepRestored=True regenRestored=True", Fixtures.TestCommands.Ask(session.Servers, session.Observer,
				".TestCoreSmokeEndEffects", "CORE_SMOKE_EFFECTS_ENDED:"));

			// Observe only: do not rearm the loaded timer, delete its plugin or restore the actor's stat in a helper.
			// This must finish before the second potion can replace the effect and hide a broken expiration.
			DateTime deadline = DateTime.UtcNow + Wait;
			while (loaded.Effect && DateTime.UtcNow < deadline) {
				Thread.Sleep(100);
				loaded = State(session);
			}
			Assert.False(loaded.Effect, "The saved potion effect's timer did not expire after reload.");
			Assert.Equal(-1, loaded.EffectSecondsLeft);
			Assert.Equal(initial.Strength, loaded.Strength);
			return loaded;
		}

		/// <summary>Repeats the client interactions after reload and verifies that both potions are gone and the actor is back.</summary>
		private static void ExerciseAfterReload(Session session, Scene initial, Scene loaded) {
			// Repeat on loaded objects; old packets are fenced out by this phase's unique speech.
			ExercisePlayer(session.Actor, session.Observer, loaded, beforeReload: false, sequence: session.Sequence);
			Scene finished = State(session);

			// Both potions are gone and the same actor has walked back to the original tile.
			Assert.True(finished.Equipped && finished.GroundPresent && finished.Effect && finished.Linked);
			Assert.False(finished.BeforeExists || finished.AfterExists);
			Assert.Equal(initial.X, finished.X);
			Assert.Equal(initial.Y, finished.Y);
			Assert.Equal(initial.Z, finished.Z);
		}

		/// <summary>Disconnects and deletes the actor, reporting both failures if the scenario and cleanup fail.</summary>
		private static void DisconnectAndDeleteActor(Session session) {
			// A restart that failed before both clients reconnected left nothing in a world anyone saves.
			if ((session.Actor == null) || (session.Observer == null)) {
				return;
			}

			// Deletion follows observed socket detachment, even if an assertion or setup failed.
			GameServerPairFixture servers = session.Servers;
			int mark = servers.GameOutputSnapshot().Length;
			int port = session.Actor.LocalPort;
			session.Actor.Dispose();
			Assert.True(servers.WaitForGameOutputSince("IP=127.0.0.1:" + port + ") closed:", mark, Wait),
				"The smoke actor did not disconnect.");
			Assert.Contains("True", Fixtures.TestCommands.Ask(servers, session.Observer,
				".TestCoreSmokeCleanup", "CORE_SMOKE_CLEANED:"));
		}

		/// <summary>Drives one happy-path interaction per area, checking public packets on the observer.</summary>
		private static void ExercisePlayer(TestGameClient actor, TestGameClient observer, Scene scene, bool beforeReload, byte sequence) {
			// Phase name plus the persisted token distinguishes this speech from all earlier traffic.
			// Reading through it on the observer drains older packets before any action assertion below.
			string speech = "core smoke " + (beforeReload ? "before " : "after ") + scene.Token;
			actor.SendSpeech(speech);
			observer.ExpectPackets((0xAE, "player speech", p => Speech(p, speech, scene.Actor)));

			// The torch starts on the ground in the first phase and equipped in the second.
			// Both paths begin with dragging it, then dropping it at the actor's current world coordinates.
			actor.SendPickUpItem((uint) scene.Torch, 1);
			observer.ExpectPackets((0x1D, "picked-up torch removed", p => Uid(p, 0) == scene.Torch));
			actor.SendDropItem((uint) scene.Torch, (ushort) scene.X, (ushort) scene.Y, (sbyte) scene.Z, -1);
			observer.ExpectPackets((0x1A, "dropped torch", p => GroundItem(p, scene.Torch, scene.TorchModel, scene.X, scene.Y, scene.Z)));

			// Open the backpack through the client before using it. Its contents update is private to the actor;
			// the observer only sees the torch disappear from the ground, not where inside the pack it lands.
			actor.SendDoubleClick((uint) scene.Pack);
			actor.ReadPacketPayload(0x24, Wait);
			actor.SendPickUpItem((uint) scene.Torch, 1);
			observer.ExpectPackets((0x1D, "torch leaving ground", p => Uid(p, 0) == scene.Torch));
			actor.SendDropItem((uint) scene.Torch, 30, 30, 0, scene.Pack);
			actor.ReadContainerItem((uid, _, container) => (uid & 0x3FFFFFFF) == scene.Torch &&
				(container & 0x3FFFFFFF) == scene.Pack, Wait);

			// Equipping is public again: verify the same item, appearance, layer and wearer on the other client.
			actor.SendPickUpItem((uint) scene.Torch, 1);
			actor.SendDropToWearItem((uint) scene.Torch, (uint) scene.Actor);
			observer.ExpectPackets((0x2E, "equipped torch", p => Uid(p, 0) == scene.Torch &&
				U16(p, 4) == scene.TorchModel && p[7] == scene.TorchLayer &&
				Uid(p, 8) == scene.Actor && U16(p, 12) == scene.TorchColor));

			// .UseHand dispatches to the equipped torch, whose double-click sets model 0xA12 (lit).
			// After reload it is already lit; the command still sends the equipment update to the observer.
			actor.SendSpeech(".UseHand");
			observer.ExpectPackets((0x2E, "UseHand reached the torch", p => Uid(p, 0) == scene.Torch &&
				U16(p, 4) == 0xA12 && p[7] == scene.TorchLayer && Uid(p, 8) == scene.Actor));

			// Setup faces the actor away from the outward route. After reload it faces outward, so reversing
			// also needs a turn. The caller passes the connection's next movement sequence number.
			// Verify both local acknowledgements and public facing/position updates, not a server-side teleport.
			int direction = beforeReload ? scene.Direction : (scene.Direction + 4) % 8;
			actor.SendMoveRequest(direction, false, sequence);
			actor.ExpectPackets((0x22, "turn acknowledged", p => p[0] == sequence));
			observer.ExpectPackets((0x77, "turn broadcast", p => MobileAt(p, scene.Actor, scene.X, scene.Y, scene.Z, direction)));
			actor.SendMoveRequest(direction, false, ++sequence);
			actor.ExpectPackets((0x22, "step acknowledged", p => p[0] == sequence));
			int x = beforeReload ? scene.StepX : scene.OriginX;
			int y = beforeReload ? scene.StepY : scene.OriginY;
			int z = beforeReload ? scene.StepZ : scene.OriginZ;
			observer.ExpectPackets((0x77, "step broadcast", p => MobileAt(p, scene.Actor, x, y, z, direction)));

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
			observer.ExpectPackets(
				(0x54, "drinking sound", p => U16(p, 1) == 0x31 && U16(p, 5) == x && U16(p, 7) == y),
				(0xC0, "potion sparkle", p => Uid(p, 1) == scene.Actor && U16(p, 9) == 0x373A),
				(0x1D, "consumed potion deleted", p => Uid(p, 0) == potion));
		}

		/// <summary>The text of an ASCII broadcast: a 43-byte payload header, then the text and one terminating NUL.</summary>
		private static string Broadcast(byte[] payload) => Encoding.ASCII.GetString(payload, 43, payload.Length - 44);

		/// <summary>Reads scene JSON from setup/preparation or the read-only state command used for reload comparisons.</summary>
		private static Scene State(Session session, string command = ".TestCoreSmokeState") {
			string line = Fixtures.TestCommands.Ask(session.Servers, session.Observer, command, StateMarker);
			return JsonSerializer.Deserialize<Scene>(line.Substring(StateMarker.Length));
		}

		/// <summary>The servers and clients a scene runs on. A restart replaces all three.</summary>
		private sealed class Session {
			internal GameServerPairWithAdminFixture Fixture;
			internal TestGameClient Observer;
			internal TestGameClient Actor;
			// The actor connection's next movement sequence number.
			internal byte Sequence;
			// Where the current servers' output starts that a callback from a replaced world could appear in.
			internal int TimerMark;

			internal GameServerPairFixture Servers => this.Fixture.Servers;
		}

		/// <summary>
		/// Immutable report from the server helper: assembly/scene identity, object serials, current/saved route,
		/// item state, potion effect/cooldown, session linkage, the plugins made in code with their order and the stats their
		/// effects took, and the edited regions. Record equality compares saved state after the caller normalizes the
		/// intentionally changing generation, timer remainder and cooldown readiness.
		/// </summary>
		private sealed record Scene(string Generation, string Token, int Actor, int Torch, int Pack, int Ground,
			int BeforePotion, int AfterPotion, int X, int Y, int Z, int M,
			int OriginX, int OriginY, int OriginZ, int StepX, int StepY, int StepZ, int Direction,
			int TorchModel, int TorchColor, int TorchLayer, bool Equipped, bool GroundPresent,
			bool BeforeExists, bool AfterExists, int Strength, bool Effect, double EffectSecondsLeft,
			bool CanDrink, int PLevel, bool Linked,
			string Plugins, string PluginOrder, string SheepStats, string SheepBefore, double Regen, double RegenBefore,
			string Regions);
	}

	[CollectionDefinition(Name, DisableParallelization = true)]
	public sealed class CoreSmokeCollection {
		public const string Name = "CoreSmoke";
	}
}
