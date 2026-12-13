# Test infrastructure

The xUnit suite (`Tests/`) is split into two tiers with very different cost and
isolation characteristics - picking the wrong one for a new test is the most common
mistake to avoid.

## Two tiers

**Fast/unit tier** - plain xUnit tests with no real server process involved. Pure logic
(`ConvertToolsTests.cs`), or an in-process `EngineTestFixture` using an isolated temp directory.
Group tests into folders by the system they exercise (`Gameplay/`, `World/`, `Networking/`, `Timers/`),
with namespaces under `SteamEngine.Tests`. The folder is organizational; the namespace determines
the tier. The fixture restores the previous process working directory before removing its temp
directory. `Networking/HuffmanDecompressorTests` tests compression without booting servers.
`UoData/MapDataCatalogTests` compares the map APIs' land IDs, heights and ordered statics from
sampled sectors on facets 0 and 2 against independent reads of the checked-in MUL files. A
synthetic out-of-bounds statics block verifies that a bad sector leaves its neighbour readable.
`AuxiliaryServer.Tests/` contains AuxiliaryServer-only tests and references AuxiliaryServer
without GameCore or game scripts.

**Full-boot tier** (`Tests/Protocol/`, namespace `SteamEngine.Tests.Protocol`) - real end-to-end tests that spawn actual
`AuxiliaryServer.dll`/`GameCore.dll` child processes (the same binaries `build.ps1`
produces) and drive them with a real wire-protocol client, exercising the complete
two-hop login flow described in
[Architecture overview](../01-overview/architecture-overview.md). This is where almost
all gameplay-system verification in this codebase lives - a protocol test is the
standard of proof for "this actually works," not just a passing unit test against
isolated logic.

Infrastructure-focused protocol tests live in `Tests/Protocol/Core/`, in the
`SteamEngine.Tests.Protocol.Core` namespace. Run the group with
`scripts/test-full.sh 'FullyQualifiedName~SteamEngine.Tests.Protocol.Core.'`. A filtered run
uses one test invocation; it does not merge fixtures or eliminate their server boots.

`Core/WIP/` holds tests awaiting the coverage and fixture-ownership overhaul tracked in
[#1719](https://github.com/pkorpel/moriaengine/issues/1719). They retain their namespaces
and remain compiled and runnable; the folder marks conversion status, not disabled tests.

`Core/Lifecycle/` holds the tests that start, stop, restart or recompile their own servers, in the
`SteamEngine.Tests.Protocol.Core.Lifecycle` namespace. Each test that boots a pair owns it, never a collection fixture,
records the save snapshots with `SaveSnapshots.Record` while its first pair runs, and calls
`RemoveCreated` after its last pair has stopped, so only the snapshots it made go. A test that writes
other files (a resync script, a failure marker, a blocked save root) deletes them in `finally`.
`GameServerPairFixture.AssertCleanBoot` fails on any ERROR, WARNING, CRITICAL or FATAL line before
"Init done.".

`CoreSmokeTests` is the big positive scenario, run twice: once across `.serv.recompile` and once across a
full restart. It owns an admin-enabled pair. An ordinary player acts while the fixture's administrator
observes public speech, movement, item pickup/drop/equipment and potion sound/effect/deletion packets.
The actor's private tracking dialog is checked on its own connection. The scene also holds three
plugins whose defs are made in code (ignition, crafting and snooping on the observing administrator, whose order must
survive the reload), a dupe that keeps plugin order, and GM region edits: an archive region edited, one deleted and one created.
Both boots must be clean. The recompile fact keeps both sessions connected; the restart fact saves with
`.save`, boots the saved world GameCore first, reuses the compiled scripts, starts and restarts the
auxiliary server, relogs both characters, then saves with the reused scripts. Both compare the saved
scene state, end ignition to see the regeneration it took come back, and repeat the
interactions on the loaded world. Before the second potion, they verify that the
saved effect's timer remains armed and expires, removing the plugin and restoring baseline strength.
They verify that all 500 probe timers reload on `Globals` and at least one fires; across a recompile no
probe may log an old-owner callback between arming the probes and the saved potion effect expiring.
Each probe counts its own callbacks without saving the count, so only callbacks on the
reloaded probes satisfy the post-reload check.
Setup and cleanup use server-side commands, not substitutes for the interactions under test.
Cleanup removes the disposable account, owned scene things and plugins, and restores the observer's
position.

`PersistenceRoundTripTests` saves an untouched baseline and then round-trips representative state
through one restart: generated corpse fields, packed GM flags, tags, things and repeated object
references, code-made plugin defs, a GM-edited def field and a def tag, static member data, timers,
serializer-backed framework types and collections. It checks the baseline `//Defs` section is empty
and verifies the loaded values, types and reference identity. `ShutdownSaveTests` groups shutdown
coverage into three lifecycles: the `.exit` save reloads and a console line writes a complete things
file, `.exitnosave` leaves the last valid save loadable without creating a new snapshot, and a failed
`.exit` save still shuts down while preserving the last good world. `CommandSetupPermissionTests` checks that a plain
GM can't run any of the shutdown commands. `ScriptGenerationTests` drives script generations
through the live server: resync, recompile, a failed generation paused until a console `retry`, and
unloading on shutdown.

The persistence and shutdown tests retain their snapshots through the restart and remove them after
the final pair stops. `scripts/test-full.sh` holds its run lock across both boots.

`WorldSaveTests` is a shared-pair Core test and does not restart the world. It checks normal and
background save timing and file integrity, consecutive background writes, failed-write handling
and recovery, `.nextsave`, autosave completion/re-arming and a save whose folder cannot be created.
It restores the autosave schedule and write-failure injection after its run. The test
records the save root's baseline and registers snapshot cleanup for after both processes stop and
before releasing the port lock; deleting them while `BackupsManager` is running would leave stale
in-memory backup entries.

`FirstBootTests` boots no pair, only a GameCore in an empty temporary folder: it writes a default `steamengine.ini` and exits
before compiling scripts. `Core/WIP/DefsAndDupesTests` keeps the #937 defs and constants check, plus the
dupe checks that [#1744](https://github.com/pkorpel/moriaengine/issues/1744) replaces.

## Telling "slow" from "stuck": `xunit.runner.json`'s long-running-test heartbeat

A full-boot `dotnet test` run can go several minutes between visible console lines even
when perfectly healthy - a single AI-combat test can legitimately take 40-60+ seconds. With
no intermediate output, a long silent stretch is genuinely ambiguous: slow, or actually
hung (same fixed-port concurrent-invocation hang class covered in
[Known gotchas](known-gotchas.md#never-run-two-full-boot-test-invocations-concurrently))?
`Tests/xunit.runner.json` (`diagnosticMessages: true`, `longRunningTestSeconds: 15` - was 30
before #785) fixes this with xUnit's own built-in feature - any test still running past 15 seconds gets a
periodic `[Long Running Test] '<full test name>', Elapsed: <time>` line printed to the
normal console output, repeated while it keeps running. Confirmed: a real 40-second test
printed exactly one clean heartbeat line, no other noise added. The file must stay at
`Tests/xunit.runner.json` and ship with `CopyToOutputDirectory` in the `.csproj` - xUnit
reads it from next to the compiled test assembly at runtime, not from the source tree.

## Knowing right away when a run is stuck (#785)

The user's requirement: never wait on a test run without knowing what it's doing. Five pieces:

1. **Live progress** - `scripts/test-full.sh` streams every test result the moment it's in
   (`pass`/`FAIL` lines), a `still running (Ns)` line from the long-running heartbeat above, the
   server pair's own events (`srv BOOT`/`READY`/`UNRESPONSIVE`/`STOPPED` - written by the fixture to
   the file in `STEAMENGINE_TEST_PROGRESS_FILE`), and a heartbeat at least every
   `HEARTBEAT_SECONDS` (20).
2. **Stuck = killed and named** - a test running longer than `STUCK_SECONDS` (120) makes the
   script kill the run's whole process group and report `STUCK <test>`; the class is not retried.
   The full log of anything that didn't pass stays in `$TMPDIR/moria-test-full/<class>.log`.
3. **Dead server = fail fast** - `ServerHealth` (Tests/Protocol/ServerHealth.cs): every
   `TestLoginClient`/`TestGameClient` checks in before connecting and a completed login reports
   back. Once GameCore has exited, or logins have failed for 30 s across more than 3 attempts, the
   pair is declared dead for the rest of the fixture: every later client throws
   `ServerUnresponsiveException`, which (unlike the `InvalidOperationException`s the per-test
   retry loops catch) ends the test at once. Before, each test of a broken class retried 40 times
   with 15 s read timeouts - ~2m15s per test, 20+ minutes per class, all silent. GameCore's
   **stderr is captured** into the game output too, so a crash shows its real cause (that's how
   #786, a stack overflow behind the old "CombatDepthTests flake", was found).
4. **No collisions** - `xunit.runner.json` has `parallelizeTestCollections: false` (xUnit used to
   boot several collections' server pairs at once on the same ports and `saves/` - a run raced
   against itself), and the fixture holds a machine-wide lock
   (`$TMPDIR/moria-protocol-servers.lock`, released by the OS if the process dies) for its whole
   life: a second concurrent run fails within 15 s with "Another protocol test run is using the
   server ports" instead of tangling with the first.
5. **No orphans** - the fixture passes its PID in `STEAMENGINE_PARENT_PID`;
   `ParentProcessWatchdog` (Common) in both GameCore and AuxiliaryServer kills the server within
   ~2 s once that process is gone. The fixture's own teardown kills each server's whole process
   tree (`Kill(true)`, catching nested script-compile builds). `test-full.sh` runs each
   `dotnet test` in its own process group (`set -m`), kills it on Ctrl+C/kill, and also when its
   own parent disappears (e.g. a background-task wrapper shell was killed - the case that left a
   full run alive and colliding with the next one). `scripts/test-full.sh --kill-stale` cleans up
   anything left anyway, and every run refuses to start while leftovers exist.

Checking for leftovers: `kill -0` is not enough in this sandbox - dead processes stay as unreaped
zombies (state `Z` in `/proc/<pid>/stat`), which `kill -0` still reports as alive.

## `GameServerPairFixture`

`Tests/Fixtures/GameServerPairFixture.cs` is the fixture full-boot tests
use. Its constructor:

1. Resolves the real repo root from `AppContext.BaseDirectory` (not the fast tier's
   isolated temp dir - these are separate OS processes with their own independent static
   state, there's no isolation to inherit).
2. **Deletes every `saves/` snapshot except the git-tracked `saves/2000-01-01/00_00_00`
   bootstrap skeleton**, before starting either child process. A process killed mid-run
   (a hung/duplicate `dotnet test` invocation, or an earlier collection's own fixture
   being torn down mid-save) can leave behind a snapshot whose only account isn't
   `"protocoltest"` - GameCore auto-loads the most recent snapshot on boot, and since the
   first-account auto-creation check above only fires when `accounts.Count == 0`, a stale
   leftover account silently breaks every `"protocoltest"`-dependent test in the run with
   `LoginDeniedReason=0` (NoAccount) cascades that have nothing to do with whatever's
   actually being tested. Wiping *only* the non-bootstrap snapshots (never the whole
   `saves/` tree - `WorldSaver.Load()` fails outright with nothing to load at all
   otherwise) guarantees every fixture boot starts from that known-clean world.
3. Starts `AuxiliaryServer.dll`, then `GameCore.dll` without a fixed startup pause.
   GameCore's auxiliary link connects asynchronously and retries while its peer is unavailable.
4. Both child processes get a dedicated stdin pipe held open for the fixture's whole
   lifetime - each one's `Main()` blocks on `Console.ReadLine()` in a background thread
   and shuts down the instant that returns, so an un-redirected stdin would make the
   child inherit whatever the *test process's* own stdin happens to be.
5. Blocks until `GameCore`'s stdout contains the literal marker `"Init done."` (60s
   timeout) before returning - a test that starts running before this returns would be
   racing the server's own boot sequence.

Steps 3-5 are wrapped in a `try`/`catch` that kills both child processes before
rethrowing on ANY failure (most commonly the step-5 boot timeout, when GameCore's own
nested script-compile step stalls under sandbox CPU contention). This isn't cosmetic -
without it, a failed constructor returns no object for xUnit to `Dispose()`, so the
already-spawned processes were silently abandoned, still running, still holding the
fixed ports. A real run was observed leaking 9 separate orphaned pairs this way over its
lifetime - each failed collection left its own pair behind while `dotnet test` moved on
to the next collection, whose own compile step then had to compete with an ever-growing
pile of already-stuck prior attempts for the same limited CPU, turning one transient
hiccup into a self-reinforcing whole-run cascade instead of an isolated failure.

**Fixed ports** (`LoginPort = 2593`, `GamePort = 2595`) - this is the single most
important constraint to know about this fixture. See
[Known gotchas](known-gotchas.md#never-run-two-full-boot-test-invocations-concurrently)
for what happens when two full-boot runs overlap.

`GameOutputSnapshot()`/`WaitForGameOutput(marker, timeout)` let a test poll for a
specific log line the server-side diagnostic code printed - the standard way a protocol
test proves server-side state changed, when the wire protocol itself doesn't expose it
directly. `WaitForGameOutput` has a since-position overload for markers more than one
test method might print (see
[Known gotchas](known-gotchas.md#assertseen-vs-assertseensince)).
The captured output has this machine's line endings (`Environment.NewLine`). Read lines with
`GameServerPairFixture.LineAt` (the rest of the line from an index) and `Lines` (every line);
never cut at `'\n'`.

`GameServerPairWithAdminFixture` owns a `GameServerPairFixture`, creates the first
administrator account and character, and enables automatic account creation. It
disconnects its setup client before returning and disposes the pair when finished.
Tests may use its `Servers` property and `AdminAccount` and `AdminCharacter` constants.
`GameServerPairCollection` uses this admin-enabled fixture for `LoginHandshakeTests`,
`LogoutTests`, `CharacterMovementTests`, `WorldVisibilityTests`, `ItemTransferTests`,
`ItemStackingTests`, `CommandTests`, `MenuStyleTests`, `InfoDialogTests`,
`Skills.MenuGameplayTests`, `TriggerDispatchTests`, `WorldSaveTests`, `SpatialQueryTests`,
`ThingsArrayTests`, `MultiMapTests`, `RegionTests` and `PerfCommandTests`.
xUnit owns the pair, so these classes
share one boot in a mixed filtered run and never dispose it themselves. Other collections
and independently owned lifecycle tests keep their own fixtures.

### Owned shared sessions

Tests using per-test session ownership inherit `ProtocolTest` and receive the shared
`GameServerPairWithAdminFixture` through constructor injection. xUnit creates a fresh
test-class instance for each test. The base constructor calls `CreateScope` and exposes
that test's `Scope` and the shared `Servers`; xUnit calls its `IDisposable.Dispose`
after the test body, including a failed assertion. The base disposes only its scope,
not the collection's server pair.

The scope reconnects the permanent administrator and registers unique disposable
`coretest`-prefixed accounts before login. It tracks ordinary and raw encrypted sockets before
game authentication, including failed login attempts. `CreateCharacter` waits for world
entry (`0x55`); `Connect` returns the character slots without entering the world.
`TestCommands` holds the common connect, command-output fence and observed-disconnect
helpers; fixtures do not depend on a protocol test class.

Scope disposal closes every owned client and observes its exact server-side socket-close
marker before account deletion. Account cleanup refuses attached clients and verifies
that deletion removes the account and its characters. Deleting these owned characters
also clears their plugins, trigger groups and timers, including logout lingering timers.
The scope restores the logout-delay override and disconnects its administrator last.
The permanent administrator is never registered for account deletion.
`RegisterCleanup` runs owned-resource restoration callbacks in reverse registration
order after sockets detach and before account deletion, while the administrator remains
available. A failed callback does not skip independent callbacks or the account cleanup.

Independent cleanup steps continue after an error, and cleanup errors propagate to
xUnit. A constructor that throws cannot rely on xUnit disposing an incomplete instance;
context setup must release partially created resources itself. Failed cleanup or
administrator setup marks the fixture unusable.
Subsequent `CreateScope`, `ConnectAdmin` and `Servers` access then fails with the original
isolation failure rather than restarting or continuing on an unverified world.
An ordinary test failure with successful cleanup leaves the fixture usable.

Shared tests must register resources as soon as they appear, restore any pre-existing
state they change, and delete only their own content. The session scope owns accounts,
connections and the logout-delay override; tests that alter other shared state must
provide their own verified restoration. Synchronous script probes that create Things
should use `ThingProbeScope` to record each factory result before further setup, attempt
every deletion, and emit a true cleanup marker only after their scene-specific verification
passes. They must never demote or delete the permanent administrator and must restore its
position if they move it. Commands must capture a log position before sending and match
only new output. Negative message assertions should use a positive ordered fence on the
same connection rather than an arbitrary sleep.

Server-side helpers must keep temporary values local and cross-command scene state in tags,
not mutable static fields or global ownership dictionaries. A `[SteamFunction]` stores the tag
on `self`, the character the command runs on, and every command that reads it must run on that
same character; administrator-run cleanup reaches an actor's tag through the actor's UID.
Static readonly tag keys should explain the purpose of their values. Actor-owned tags disappear
with the disposable account; coordinator tags on the permanent administrator must be removed
by registered cleanup. Releasing a tag does not delete ground probes: cleanup must still
delete and verify the owned Things before account deletion. Non-saving scenes may retain a
`ThingProbeScope` or a scene object in a tag, but save/reload scenes must use saveable values.

## Trigger and timer probes

Generic dispatch over a holder's trigger groups and plugins is fast-tier coverage:
`Tests/Scripting/PluginHolderDispatchTests` runs `Trigger`, `TryTrigger`,
`CancellableTrigger` and `TryCancellableTrigger` on a bare `PluginHolder`. It covers
removal of groups and plugins during dispatch, deletion of the holder, cancellation,
exception swallowing, bulk plugin deletion and copied group membership. Neither class
targets a particular `Trigger_*` method.

The protocol `TriggerDispatchTests` keeps only what needs real things: a scripted
`.scp` group cancelling an item's and an NPC's cancellable dispatch, and exceptions
through item and account dispatch, which only the Try variants swallow. These cases
should move to the fast tier once tests can create things there.

`Tests/Timers/TimerSchedulerTests` exercises the real scheduler worker using a standalone
`TagHolder`, without booting the world: it checks bound-timer dispatch after change bursts
and periodic callback progress under overload, alongside scheduler startup, clearing and
shutdown. `CoreSmokeTests` covers timers attached to saved world objects and the old
`Globals` across a real recompile.

## `TestGameClient`/`TestLoginClient`

`Tests/Fixtures/TestLoginClient.cs` drives the AuxiliaryServer login handshake;
`Tests/Fixtures/TestGameClient.cs` drives
the GameCore side (character list, enter world, and then whatever packets a specific
test needs - movement, target-cursor, gump responses, speech, etc). Both are real wire-
protocol clients, not mocks - they encode/decode the actual packet formats described in
[Networking & the protocol layer](../02-engine-core/networking-protocol.md).

New packet types get added to these classes incrementally, as tests need them - several
pages under [Gameplay systems](../README.md#4-gameplay-systems) mention a specific new packet
registration (`SendGumpResponse`'s switches-aware overload, `ReadSystemMessage`,
`ReadCharacterList`'s denial-reason decoding) added specifically to support one feature's
test. If a new test needs to decode or send a packet shape that doesn't exist yet, add
it here rather than hand-rolling bytes inline in the test itself.

`TestGameClient.SendEncryptedLogin` writes the seed and Twofish-encrypted login on a
caller-owned stream, reusing the client's fixed-width ASCII encoding. Its returned cipher
can be passed to `ReadOneCompressedFrame`, which shares Huffman framing between plaintext
and encrypted responses.

`Fixtures/WorldPackets` contains stateless payload readers and matchers for the reload smoke
and movement/visibility tests; it does not read connections or perform assertions.
`TestGameClient.ExpectPackets` consumes required events in any arrival order under one bounded
deadline, using the supplied payload predicates.
`TestGameClient.UntilSpeech` checks every packet through a positive ordered response fence.
`TestGameClient.MoveAndExpectAcknowledgement` sends movement and verifies its sequence;
`FenceWorldTraffic` drains pending updates through a unique private reply, optionally
rejecting mobile/speech traffic for an explicitly supplied character UID. Its server command,
`TestWorldFence`, is part of the shared session/world test support. Scene arrangement,
geometry and route-based assertions stay in `Protocol/Core/MovementScene`, beside the
movement and visibility tests.

`CharacterMovementTests` covers ordinary-client turn/walk/run acknowledgements and observer
updates, owned-horse mount/dismount through double-clicks and blocked-step rejection/recovery.
`WorldVisibilityTests` walks across the observer's actual view boundary and checks appearance,
movement, speech, removal and re-entry, plus exclusion on another plane. Direct `Flag_Insubst`
coverage compares an actor's plevel with a staff observer's: lower-ranked actors appear
faded, while equal-or-higher actors are excluded. An ordinary observer sees none of them
while the flag is set, including real turning/walking updates. Clearing the flag restores
ordinary appearance at the walked-to position. Skills, spells and `.invis` are not invoked.
Scene setup probes terrain without walking
the route; cleanup deletes only owned objects, clears scene references and restores the
administrator's position. Negative assertions follow confirmed actor activity and a private
observer fence that drains pending synchronization before replying. No fixed sleeps are
used to establish absence.

`ItemTransferTests` uses an ordinary actor to move one item through an opened pack and
nested bag back to the ground, and to wear and unequip it. It checks observer packets,
private container updates and item containment. It also checks unreachable pickup, drop
and wear without holding, the non-wearable item's fallback to the pack, and deletion
packets for an open container and a separately deleted child. Owned objects are cleaned
after partial setup or failure.
`ItemStackingTests` uses an ordinary client's pile-on-pile drop to verify that the source
is deleted and the target amount increases.

`SpatialQueryTests` follows owned objects across sectors, disconnect/reconnect, containment
and deletion, checking the raw sector lists as well as range results. It checks character
and wall collision, compares live queries
against independent world and sector walks, checks LScript enumeration and allocation after
warm-up, and deletes only owned NPCs during enumeration. A house across a sector edge supplies
live components for the membership, order and allocation checks. Each probe verifies its cleanup
before the shared fixture can be reused.
`ThingsArrayTests` fills the live UID registry to its current capacity, then checks lookup and
enumeration after the next allocation grows it. `MultiMapTests` checks real facet packets on
travel and relog and sends the same walk from the same coordinates on both facets. Facet 2
acknowledges the step; facet 0 rejects it without moving the character.

`CommandTests` uses disposable accounts for privilege checks and restores the administrator's
position after `.go` parsing checks. `MenuStyleTests` sends real replies to deterministic
gump and picture menus, including stale replies and both-mode first-answer behavior.
`InfoDialogTests` targets owned characters and a corpse with `.x info`, then navigates the
rendered data views.
`CommandSetupPermissionTests` uses a separate pair so an authorization regression cannot start
world setup in the shared fixture. `MenuGameplayTests` checks real Tracking, Summon and
Polymorph choices separately from the generic adapter tests.

**Both clients' sockets have a 15-second default `ReadTimeout`**, set once in each
constructor. Real bug found and fixed here: this was missing entirely until it was - every
read in `TestGameClient.ReadPacketPayload` computes its own per-call deadline and sets
`ReadTimeout` accordingly, but the *earlier* login/character-list phase
(`TestGameClient.ReadOneCompressedFrame`/`ReadCharacterList`, and every read helper in
`TestLoginClient`) called `stream.Read()`/`ReadByte()` directly with no timeout at all,
relying on `NetworkStream`'s own default of `Timeout.Infinite`. Since
`ConnectLoginAndCreateCharacter`'s retry loop creates a fresh client (and so a fresh
stream) on every attempt, this unbounded wait was re-armed on every single retry too - if
the server was ever slow/unresponsive during exactly that window, the read blocked
forever, not just a long time. This caused two separate multi-minute test "hangs" in one
session that had no explanation anywhere else, since every *other* wait in the suite was
already correctly bounded. The resulting `IOException` on timeout is converted to
`InvalidOperationException` at the call sites the existing `ConnectLoginAndCreateCharacter`/
`WaitForServerListingAndGetRedirectPort` retry loops already catch - deliberately **not**
inside the shared `ReadOneCompressedFrame`/`FillQueueFromOneFrame` primitive itself, since
that's also used by `ReadPacketPayload` deep inside real test assertions, which already has
its own `IOException` -> `TimeoutException` conversion that some tests explicitly
`Assert.Throws` against (converting inside the shared primitive shadowed that and broke
those assertions - a real regression caught by a full-suite run before this shipped).

## Account and character conventions

- `"protocoltest"` is the conventional account name most full-boot tests log in as -
  critically, it relies on being the server's **literal first-ever account**
  (`AbstractAccount.HandleLoginAttempt`'s `accounts.Count == 0` auto-create-and-elevate
  check fires once, ever, at the very first login any process-level `saves/` state has
  ever seen). See [Known gotchas](known-gotchas.md#the-first-account-is-permanently-gm-elevated)
  for the consequences of this and how fragile it is.
- Shared-pair save checks can use the fixture's admin when they manage their snapshots.
  Use a dedicated account for a lifecycle that saves and reloads a character, or when
  the test needs guaranteed non-GM authority or isolation from `"protocoltest"`. See
  [Known gotchas](known-gotchas.md#give-a-test-that-needs-real-isolation-its-own-account)
  for why "just reuse protocoltest" causes real, hard-to-diagnose cross-Fact failures.
- `AbstractAccount.maxCharactersPerGameAccount` caps every account at **5** character
  slots. A test file that accumulates more than 5 character creations under one shared
  account name will intermittently fail depending on xUnit's own execution order - give
  a later Fact in a crowded file its own dedicated account once this is a risk.
- Two **simultaneous** connections in one Fact (e.g. testing a denial between two
  live-connected characters at once) need two *different* accounts - a UO account only
  supports one active connection at a time, reusing one for both produces a login denial
  on the second connection attempt. This is a different constraint from the 5-character
  cap above (concurrent connections vs. cumulative character creation).

## See also

[Known gotchas](known-gotchas.md) for the accumulated list of sharp edges found while
building tests against this engine - read that page before writing a new protocol test
in an unfamiliar area, several of its entries have cost real debugging time more than
once.
