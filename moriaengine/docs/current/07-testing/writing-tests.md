# Writing tests

How tests in this repository should be written, and the infrastructure they run on. The short
[current state of tests](current-state.md) says which existing tests don't follow this page yet.
To run and debug full-boot tests, use the `protocol-tests` skill.

## The tiers

- **Fast tier** (`scripts/test-fast.sh`): xUnit tests that run in the test process, with no server
  and no loaded game content. They are the generator tests, `AuxiliaryServer.Tests`, and everything
  in `Tests/` outside `SteamEngine.Tests.Protocol` and `SteamEngine.Tests.Perf`. Engine tests that
  touch relative paths use `EngineTestFixture`, which runs them in an isolated temporary folder.
  The tier takes seconds; the pre-push hook and CI run it.
- **Protocol tier** (`scripts/test-full.sh`): `Tests/Protocol/`. Each fixture boots a real
  AuxiliaryServer and GameCore ("server pair") as child processes on fixed ports, which compile
  the scripts and load the world, and the test talks to them through real wire-protocol clients.
  A boot takes 90-130 s under load, the whole tier about 3 hours, and only one run can go at a time.
  CI doesn't run it: run the affected classes yourself. Most protocol tests should run on **the
  shared server pair**: one pair per run, used by every class in `GameServerPairCollection`.
- **Perf harness** (`scripts/test-perf.sh <Class>`): `Tests/Perf/`, `[PerfFact]` scenarios that
  boot a pair, populate a world and measure it. They skip themselves unless `PERF_RUN=1`, which the
  script sets, so neither tier runs them.

Which tier a test belongs to is the first decision: see the principles below and
[where a test lives](#2-where-a-test-lives).

## 1. Principles

- **Use the cheapest tier that proves the invariant.**
  - Pure logic, and anything that can run in-process, belongs in the fast tier.
  - Live world, wire-protocol and process behaviour belong in a full-boot protocol test.
  - Move a check to the fast tier only when the new test exercises the same behaviour and keeps
    the regression.
- **One representative happy path per component, plus a few focused refusals or boundaries.**
  - Never write a feature × failure cross-product.
  - Never bundle unrelated regressions into one test because a server happens to be running.
  - Keep existing regression protection when you restructure.
- **Test what the code does, not what it might do wrong.** Never write a test for a bad scenario
  that no code handles. If the scenario is likely, the runtime should handle it (a check, a
  guard, an error), and the test covers that handling.
- **Drive the real path.** The action under test must happen the way it does in the game (a client
  packet, a command, a trigger, a process transition) or as close to it as possible, especially
  in protocol tests. 
  Server-side helpers should typically only set up and report state.
- **Assert the exact observable outcome.**
  - A marker proves only that a branch ran; a success-shaped message or the absence of a crash
    proves nothing.
  - Assert the invariant itself (`damage >= 0`), not a relative comparison.
  - Never turn a functional assertion into a speed target.
- **Pair every negative test with a positive one.** A check that something doesn't happen (a
  refusal, an absence, no change) can pass for the wrong reason: the action never ran, or failed
  for another reason. Start from a positive case that succeeds, and make the negative case differ
  from it only in the condition under test, so that condition is the only possible reason for the
  failure.
- **No vacuous passes.** An enumeration should assert that it found something before asserting
  that nothing in it is wrong.
- **Never trust what you are testing.** The expected values must come from somewhere the code under
  test can't affect. `SpatialQueryTests` checks every range query against a brute-force walk of the
  whole map, not against another query. A persistence test carries the values it compares between
  its phases in test code, not in tags or state the persistence under test would save.
- **Pin tunables and dates in the test.** Statistical checks need enough samples
  and loose ratios.

## 2. Where a test lives

| Kind | Where | Fixture | Runs with |
|---|---|---|---|
| Pure logic, in-process engine | `Tests/<System>/`, namespace `SteamEngine.Tests.<System>` | none, or `EngineTestFixture` | `scripts/test-fast.sh` (pre-push, CI) |
| AuxiliaryServer only | `AuxiliaryServer.Tests/` | none | `scripts/test-fast.sh` |
| Generators | `Tools/SteamEngine.Generators.Tests/` | none | `scripts/test-fast.sh` |
| Protocol, shareable world | `Tests/Protocol/` and its area folders | the shared server pair (`ProtocolTest`) | `scripts/test-full.sh` |
| Protocol, own processes (boot, reload, restart, shutdown) | a `Lifecycle/` folder in its area (`Tests/Protocol/Core/Lifecycle/`) | a pair per test, owned by the test | `scripts/test-full.sh` |
| Older protocol tests | `Tests/Protocol/` and its area folders | varies; see [current state](current-state.md) | `scripts/test-full.sh` |
| Perf harness scenarios | `Tests/Perf/`, `[PerfFact]` | own pair | `scripts/test-perf.sh <Class>` only |

- The folder is organisational; the namespace decides the tier and the runner grouping. The fast
  tier is everything outside `SteamEngine.Tests.Protocol` and `SteamEngine.Tests.Perf`.
- Every protocol test must pass when run together with the others, in one process, whatever its
  namespace. A new protocol test uses the shared collection (`[Collection(GameServerPairCollection.Name)]`)
  and derives from `ProtocolTest`; a dedicated pair
  (`IClassFixture<GameServerPairWithAdminFixture>`) is the exception below.
- Use a dedicated pair only for a test whose failure would damage the shared world. For example,
  `CommandSetupPermissionTests` sends shutdown and world-setup commands that only authorization
  stops.
- A server-side helper (`moriaengine/scripts/Tests/`) must mirror its test's folder and be named
  after its test class, one helper class per test class. Only genuinely shared helpers should get
  generic names (`TestSessions`, `ThingProbeScope`, `PerfProbe`).
- Never nest a protocol test class: the runner selects protocol classes by name and can't select a
  nested one, so it would never run.
- Fast-tier tests have no loaded game content. Extract pure logic into directly testable
  functions where you can.

## 3. Shape of a shared-pair test

```csharp
[Collection(GameServerPairCollection.Name)]
public class CommandTests : ProtocolTest {
	public CommandTests(GameServerPairWithAdminFixture fixture) : base(fixture) {
	}

	[Fact]
	public void CommandAuthorityFollowsMaximumPlevel() {
		// A disposable account and character for the player under test, never the fixture admin.
		string account = this.Scope.NewAccount();
		var player = this.Scope.CreateCharacter(account, "Permission Player");
		// Cleanup is registered before the change it undoes, and checks that it worked.
		this.Scope.RegisterCleanup(() =>
			Assert.Contains("True", this.Scope.Ask(this.Scope.Admin, ".TestPermissionCleanup", "PERMISSION_CLEANED:")));
		Assert.Contains("True", this.Scope.Ask(this.Scope.Admin, ".TestPermissionBegin " + this.Scope.Uid(player), "PERMISSION_BEGIN:"));
		// ... real speech from the player, assertions on the exact outcome ...
	}
}
```

- xUnit creates a test-class instance per test. `ProtocolTest`'s constructor creates that test's
  `GameTestScope` (`this.Scope`) and exposes the collection's pair as `this.Servers`. xUnit
  disposes the scope after the test body, on failure too. The test never disposes the pair.
- Shared tests must pass in any order, with or without a fresh boot. Never add a fixture or a
  collection just for one class.

## 4. Ownership and cleanup

`GameTestScope` owns what a test creates on the shared pair:

- `NewAccount()` registers a unique `disposable…` account before login.
  - `CreateCharacter(account, name)` waits for world entry.
  - `Connect(account)` returns the character slots without entering the world.
  - `OpenClient` and `OpenRawClient` track sockets from before game authentication, failed
    logins included.
- `Admin` is the fixture's permanent administrator (`testadmin`, "Test Admin"), reconnected for
  the scope. It should be used only for setup, observation, and actions the scenario needs an
  admin for.
- `RegisterCleanup(action)` callbacks run in reverse registration order. They run after the owned
  sockets detach and before account deletion, while the admin is still connected. A failing
  callback doesn't skip the others.
- On dispose, the scope runs these steps:
  1. Close every owned client and observe its exact server-side detach.
  2. Run the registered cleanup callbacks.
  3. Delete each owned account, with its characters and their plugins, trigger groups and
     timers.
  4. Restore the logout-delay override.
  5. Disconnect the admin.
- Any cleanup error marks the fixture unusable (`MarkUnusable`) and fails the test. Every later
  `CreateScope`, `ConnectAdmin` or `Servers` access then fails with that original error, rather
  than continuing on a world nobody verified. An ordinary assertion failure with successful
  cleanup leaves the fixture usable.
- xUnit never disposes a test whose constructor threw. Setup done in a constructor must release
  what it has created so far itself.

Conventions:

- **Register cleanup before the setup that needs it can fail,** and record each resource as soon
  as it exists. Clean up after partial setup and failed assertions, not only after success.
- **Restore what you change, then verify it.** For shared process state (settings, counters,
  schedules), read the prior value first, register a restore, and make the restore check its
  result. For example, `PerfCommandTests` reads `.perf`'s on/off state, registers cleanup that
  switches the counters back, then asserts `.perf` reports the prior state again:

  ```csharp
  bool wasOn = this.Report().StartsWith("PERF: perfCounters on", StringComparison.Ordinal);
  this.Scope.RegisterCleanup(() => {
  	// ... .perfon, or .perfoff + .perfreset ...
  	Assert.StartsWith(wasOn ? "PERF: perfCounters on" : "PERF: perfCounters off", this.Report());
  });
  ```
- **Delete only what the test owns.** Never demote or delete the admin account, and restore the
  admin's position if the test moves it. Disconnect clients before deleting their accounts.
- **Restore the running server, not just the files.** Cleanup that is safe after process exit
  may not be enough on a live shared pair. Drain pending work before deleting its output.
- Server-side scenario state should live in locals, parameters, or tags on its owner, never in
  mutable static fields or global dictionaries.
  - A `[SteamFunction]` stores the tag on `self`, and every command that reads it must run on
    the same character. Admin-run cleanup reaches an actor's tag through the actor's UID.
  - Static readonly `TagKey`s should have a purpose comment.
  - Coordinator tags on the admin must be removed by registered cleanup.
  - Save and reload scenes must keep only saveable values in tags.
  - Releasing a tag doesn't delete the Things it pointed to. Cleanup must still delete and
    verify owned ground probes before account deletion.
- A synchronous server probe that creates Things should use `ThingProbeScope`. It records each
  factory result before further setup, tries every deletion, and prints its "cleaned" marker
  only after the scene's own verification passes.
- **A shared-pair test that saves** must register removal of the snapshots it creates for after the
  pair stops: `Servers.RegisterAfterShutdownCleanup(SaveSnapshots.Record(Servers).RemoveCreated)`, as
  `WorldSaveTests` does. Deleting them while the pair runs would leave stale entries in the running
  `BackupsManager`. Such a test may save through the admin; a test that saves and reloads a
  character needs a Lifecycle pair and its own account.
- **Lifecycle tests** must own every pair they boot, never a collection fixture.
  - `SaveSnapshots.Record` notes the existing snapshots while the first pair runs.
    `RemoveCreated` deletes only the test's own after its last pair stops.
    `SaveSnapshots.AcrossRestart(before, after)` wraps that for a single restart.
  - Other files a test writes (a resync script, a failure marker, a blocked save root) are
    deleted in `finally`.
  - `GameServerPairFixture.AssertCleanBoot` fails on any ERROR, WARNING, CRITICAL or FATAL line
    before `Init done.`.
  - `BootPreservingSaves()` boots on the world the previous pair saved. Its save is made while
    the system timers are still scheduled, so their own saving is part of what the test covers.

## 5. Observing the server

- **Fence every command:** take a log position before sending and match only output after it.
  - `TestCommands.Ask(servers, client, command, marker)` and `GameTestScope.Ask` do this, and
    return the line holding the new marker.
  - `GameServerPairFixture.WaitForGameOutputSince(marker, since, timeout)` is the general
    form.
  - A marker searched in the whole log can match an earlier test's line instantly. That bites
    the first time a test reuses a marker, so fence from the first use.
- **Never sleep to let the server settle.** Wait for a packet, a marker, observed state or
  process exit, with a bound.
  - `TestGameClient.ExpectPackets` consumes the required events in any order under one deadline.
  - `UntilSpeech` checks every packet up to a positive response.
  - `MoveAndExpectAcknowledgement` verifies a step's sequence.
  - `SendTargetUid`, `SendTargetGround` and `SendTargetStatic` first wait for the server's open
    target cursor (0x6c), because the server drops a target sent before its cursor. Send the
    target straight after the action that opens the cursor.
- **Packets on one connection are handled in order,** inside the global lock. A command sent after
  an action sees the action's effects, so it is a valid fence. Movement is the exception: a step may be
  queued and applied later by the movement worker, so wait for its acknowledgement
  (`MoveAndExpectAcknowledgement`) before fencing.
- **Prove an absence only after an ordered positive fence on the same connection.**
  - `GameTestScope.AssertNoMessageBeforeFence(client, forbidden)` sends `.TestSessionFence` and
    reads every system message up to its reply.
  - `TestGameClient.FenceWorldTraffic` drains pending world updates through a private reply,
    optionally rejecting traffic about one character.

  For example, `LogoutTests` checks that a message meant for a logged-out character never
  reaches the new session:

  ```csharp
  this.Scope.WaitForLingerState(firstUid, "isLingering=False flagDisconnected=False");
  this.Scope.AssertNoMessageBeforeFence(second, "Zprava pro odesleho");
  ```
- **Read output by line.** The captured output has the platform's line endings. Use
  `GameServerPairFixture.LineAt` (the rest of the line from an index) and `Lines`, and never cut
  at `'\n'`.
- **Write failure messages that show what was found.** `Assert.Contains` and `Assert.Equal` cut
  the collections they print short, so list the offending items yourself in the message.
  `LocalizationEntryTests`, for example, lists every missing `owner:language:key`.

## 6. Validating a test

- **Red-check every new or strengthened assertion.** Revert only the fix, or perturb only the line
  under test, and watch the test fail with the reported symptom. Then restore it before the green
  run.
- **Before calling a failure pre-existing,** A/B it against unchanged code with the same filter, in
  isolation.
- Run the changed protocol classes through `scripts/test-full.sh '<filter>'`, together with related
  classes, to check shared-state isolation.
  - Use a class-name substring. The runner fails if no tests match; still check that the expected
    tests ran and that the shared pair really was shared.
  - A filter doesn't fix the execution order.
- Where a change affects ownership, verify cleanup on the failure path: fail temporarily after the
  change and see the state restored.
- Run `scripts/test-fast.sh` (the pre-push hook runs it too), and record the exact commands and
  results in the PR.

## 7. The runner

- `scripts/test-fast.sh [filter]` builds, then runs the generator tests and the fast tier.
- `scripts/test-full.sh '<filter>'` runs one `dotnet test` with that filter. Classes in one
  collection share its fixture inside that run.
- `scripts/test-full.sh` (no filter) runs the fast tiers, then the whole protocol tier in one
  `dotnet test`. Each collection boots its own pair, one after another. A test must therefore
  pass whatever ran before it, on any platform. The summary names every failed test. Nothing is
  retried: a failure, a stuck test and a crashed or hung test host (`ABORT`) are reported as they
  happened. A stuck test or an aborted host ends the whole tier, so the tests after it don't run.
- **Live progress:**
  - each result as it arrives;
  - a `still running (Ns)` line from xUnit's long-running heartbeat (`Tests/xunit.runner.json`:
    `longRunningTestSeconds: 15`);
  - the pair's `srv BOOT/READY/UNRESPONSIVE/STOPPED` events;
  - a heartbeat at least every `HEARTBEAT_SECONDS` (20).
- **Stuck tests:** a test running past `STUCK_SECONDS` (120) is killed with its process group and
  reported as `STUCK`. A two-boot restart test needs `STUCK_SECONDS=300`. The full log of
  anything that didn't pass is kept in `$TMPDIR/moria-test-full/`.
- **A dead server fails fast:** `ServerHealth` declares the pair dead once GameCore has exited,
  or once logins have failed for 30 s. Every later client then throws
  `ServerUnresponsiveException`. GameCore's stderr is captured into the game output.
- **One run at a time.**
  - The pair uses fixed ports 2593/2595.
  - The runner holds `/tmp/moria-fullboot.lock`, and the fixture holds a machine-wide lock for
    its whole life. A second concurrent run fails within 15 s.
  - Collections never run in parallel (`DisableTestParallelization`).
  - The servers exit when the test process dies (`ParentProcessWatchdog`).
  - `scripts/test-full.sh --kill-stale` removes leftovers.
- **Don't edit `moriaengine/scripts/` during a run.** Every boot reads `scripts/` and rebuilds it when
  it changed, so a half-edited file gets compiled into the next boot.
- `Tests/xunit.runner.json` must be copied to the output folder (`CopyToOutputDirectory`): xUnit
  reads it next to the test assembly.

## 8. Fixtures and clients

- **`GameServerPairFixture`** starts `AuxiliaryServer.dll` and `GameCore.dll` as child processes,
  from the binaries `build.ps1` builds, waits for `Init done.`, and captures the game output
  (`GameOutputSnapshot()`).
- **`GameServerPairWithAdminFixture`** owns a pair, creates the first account as the administrator,
  and enables automatic account creation. `GameServerPairCollection` shares one per run.
- **`EngineTestFixture`** runs the engine in-process for the fast tier, in an isolated temporary
  folder, and restores the working directory afterwards.
- **`TestLoginClient`/`TestGameClient`** are real wire-protocol clients, not mocks.
  - Add a missing packet shape to them, never hand-roll bytes in a test.
  - `SendEncryptedLogin` and `ReadOneCompressedFrame` cover the encrypted login.
  - `Fixtures/WorldPackets` holds stateless payload readers and matchers.
- **`TestCommands`** holds the shared connect, command-fence and observed-disconnect helpers.
  Reuse it, never copy login or retry loops into a test, and never use reflection where an API
  exists.
- **Trigger and timer coverage that needs no world is fast tier:**
  - `Tests/Scripting/PluginHolderDispatchTests` covers dispatch over a bare `PluginHolder`.
  - `Tests/Timers/TimerSchedulerTests` covers the real scheduler worker.

### Why the fixtures are built this way

- **Every boot deletes the `saves/` snapshots except the tracked `saves/2000-01-01/00_00_00`
  skeleton.** GameCore loads the newest snapshot, and the first account to log in to an empty
  world becomes the administrator. A snapshot left by a killed run brings its own accounts, so
  that elevation never happens and every login fails with `NoAccount`. The skeleton stays because
  `WorldSaver.Load()` fails with nothing to load.
- **A failed start kills both children before rethrowing.** xUnit can't dispose a fixture whose
  constructor threw, so the started servers would keep the fixed ports and the CPU, and every
  later class's boot would time out behind them.
- **Each child gets its own stdin pipe for the fixture's life.** A server shuts down when
  `Console.ReadLine()` returns, so an inherited stdin could stop it or feed it input.
- **A dead pair fails fast** ([the runner](#7-the-runner)). The login retry loops don't catch
  `ServerUnresponsiveException`, so a crashed server costs one test, not minutes of retries per
  test.
- **Every client socket has a 15 s `ReadTimeout`**, because a read without one waits forever. A timeout
  becomes `InvalidOperationException` only in the login retry loops, never in the shared frame
  reader, because `ReadPacketPayload` turns it into the `TimeoutException` that tests assert on.
- **One run at a time** ([the runner](#7-the-runner)), because every pair uses the same fixed
  ports and the same `saves/` tree: two overlapping pairs would boot on each other's world.

## 9. Accounts and characters

- **The first account ever created against a world is permanently elevated.**
  `AbstractAccount.HandleLoginAttempt` gives it full GM authority, account-wide, and only once.
  - A fixture's admin is that account. Older tests often log in first as `protocoltest` and
    silently run with GM authority.
  - Player behaviour must be tested from an ordinary account (`Scope.NewAccount()`).
- A server-side helper that needs a plevel above the player's calls
  `TestAccounts.SetPLevel(account, plevel)`, never `account.PLevel = n`. The setter clamps to
  `MaxPLevel`, so the assignment gives GM authority only when the account happened to be created
  first, which depends on test order. `SetPLevel` raises `MaxPLevel` too, and commands are
  authorized against `MaxPLevel`, so lowering `PLevel` afterwards doesn't take command authority
  away. `TestAccounts.SetMaxPLevel` sets both exactly. `TestSetGmOn` and `TestPromoteToGM` use
  `SetPLevel`.
- An account has 5 character slots (`AbstractAccount.maxCharactersPerGameAccount`), and accepts
  one connection at a time. Two simultaneous characters need two accounts. Older classes reuse
  one fixed account per class and never delete it, which is one reason a test must never be
  added to an older class before the class is converted.
- **Character names can contain only letters and spaces,** so never use an underscore
  (`"AttrMove" + mode`, not `"AttrMove_" + mode`).
- **When two tests in one fixture interact deterministically,** and neither test's own logic explains
  it, suspect a shared account or fixture first.

## 10. Gotchas

### Command arguments

- A `[SteamFunction]`'s `ScriptArgs` arrives in different shapes depending on the parser, which is
  chosen by `commandSrc.MaxPlevel >= Globals.PlevelForLscriptCommands` (default 2):
  - below that plevel, `SimpleCommandParser` delivers one unsplit string in `Argv[0]`, with its
    quotes kept;
  - at or above it, the full LScript parser splits the tokens;
  - a single numeric token arrives as a boxed number, not a string.

  A test command taking two or more arguments must accept both the split and the unsplit form,
  and one taking a number must check `Argv[0] is string`.
- On the elevated parser, a bare word matching any registered defname resolves to that object's
  string. `.TestGrantItem i_sword_viking_copper` arrives as the sword's description. Quote such
  arguments for elevated callers, and never for `SimpleCommandParser` callers.
- On the elevated parser a backslash escapes the next character, so a quoted Windows path loses
  its backslashes (`"C:\Temp\x"` arrives as `C:Tempx`). Pass paths with `/`.
- On the elevated parser a literal negative number (`.Cmd -1`) is a parse error. Pass a word
  instead (`"M"` rather than `-1`).
- A command string that matches a property or method name on its target type resolves as a
  member read and silently does nothing. Rename the command string
  (`[SteamFunction("Race")]` vs `Player.Race`).
- A lazy `.def` expression evaluated synchronously inside a command's call stack is
  authorization-checked as if it were a command, and denied. For example, a `DeathSound`
  evaluated when `CauseDeath` is called from a `[SteamFunction]`. Defer the triggering call to a
  near-immediate `BoundTimer`, which is also how the real asynchronous trigger fires.

### World and objects

- Test characters start at 4763,1363, on a floor at z 10 above land at z 0. The spot is boxed
  in, with a sight-blocking static to the east.
  - Ground-targeted spells, item placement and multi-tile walks need open ground first:
    `MovementSpeedTests.TestTeleportToOpenGround(self)`.
  - That ground is about 7-9 tiles clear, so keep distances around 6 tiles and check line of
    sight.
- The server lets a client reach only what it can see. A drag or uid target inside an unopened
  pack, chest or corpse does nothing. Open it first, or use `Thing.Trigger_DClick(clicker, true)`
  server-side, which skips only the reach test.
- `P(...)` and `Go(...)` set the position directly: no `@step` on the character and no
  `Flag_Moving`.
  - Items under the new spot still get `@step` with `MovementType.Teleporting`, which telepads
    ignore.
  - To test walking, take real steps. A step in a new direction only turns the character.
- `Character.CauseDeath` does nothing on a character that is already dead. An NPC is deleted
  when it dies, so read its position and name first.
- The gump response handler accepts any button id, drawn or not. Assert that the layout draws
  the button before responding: `Assert.Matches(@"<up>\s+<down>\s+1\s+0\s+<id>\b", dialog.LayoutText)`.
  A wait for "the next gump titled X" needs a title unique to the expected page.
