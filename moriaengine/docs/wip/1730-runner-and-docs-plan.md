# #1730 plan: batch shared Core tests, write the testing guide, finish #1719

Parent: #1719. Principles: [`1719-test-overhaul.md`](1719-test-overhaul.md). Every slice before this one
is closed. #1729's PR #1755 is open with CI green, and merging it closes #1729.

## Where things stand

- **Shared Core classes** (`[Collection(GameServerPairCollection.Name)]`, `ProtocolTest`, namespace
  `SteamEngine.Tests.Protocol.Core`) share one admin pair *within* one `dotnet test` invocation.
  - A filtered run (`scripts/test-full.sh 'A|B'`) already gets one boot.
  - The unfiltered run still loops over every class (`scripts/test-full.sh`, the `for c in $classes`
    loop), so each shared class boots its own pair.
- **`Core/Lifecycle/`** (`SteamEngine.Tests.Protocol.Core.Lifecycle`) owns its processes. It must
  stay out of any shared batch.
- **`Core/WIP/`** holds only `DefsAndDupesTests` and the README. It owns a pair, its namespace is
  `SteamEngine.Tests.Protocol.Core` (a namespace selection would pull it into the batch), and no
  slice converted it. #1744 replaces its dupe part.
- **Known open items to record on #1719, not fix here:**
  - #1641: localization lifecycle and resx checks, from the #1729 findings.
  - #1753: a `TimerKey` saved as a value reloads with the wrong name.
  - #1574: `AttrFlagTests.InvisItemHiddenUnlessExplicitlyRevealed` fails on main.
  - #1744: the dupe semantics.
- **Testing docs today:**
  - `docs/current/07-testing/test-infrastructure.md` (417 lines) is a reference for the tiers, the
    runner, the fixtures, the probes, the clients and the account conventions.
  - `known-gotchas.md` (271 lines) covers individual pitfalls.
  - `docs/wip/1719-test-overhaul.md` holds the principles and the lessons from the overhaul.
  - Nothing tells a contributor *how to write* a test.
  - `docs/wiki/Process/Dev-Process.md` describes the runner's per-class loop.

## Maintainer decisions (2026-12-12)

1. Move `DefsAndDupesTests` out of Core, among the other unconverted protocol tests: path
   `Tests/Protocol/DefsAndDupesTests.cs`, namespace `SteamEngine.Tests.Protocol`. It is not
   converted now and needn't run with the proper Core tests. This removes `Core/WIP/` with its README.
2. Write two documents from `07-testing/` and `1719-test-overhaul.md`:
   - **How tests should be written**: principles, the #1719 lessons, the important gotchas, the
     design choices with their reasons, the existing fixtures, and examples of good practice.
   - **Current state of tests**: short. It says that many tests are somewhat chaotic and don't
     follow the guide, and where known, what is planned to fix that.
3. The maintainer runs the full suite himself. This slice doesn't run the ~3 h suite. It proves the
   runner with targeted runs, and the full-suite result gets posted on #1719 when he has it.

## Work

### 1. Move `DefsAndDupesTests`

- `git mv Tests/Protocol/Core/WIP/DefsAndDupesTests.cs Tests/Protocol/DefsAndDupesTests.cs`, and
  change the namespace to `SteamEngine.Tests.Protocol`. Its server helper
  `scripts/Tests/DefsAndDupesTests.cs` already sits at the matching unconverted location.
- Delete `Tests/Protocol/Core/WIP/README.md` and the `Core/WIP` paragraphs in
  `test-infrastructure.md` (lines 35-37 and 91-92).

### 2. Runner: one process for the shared Core batch

- **Selection by namespace:** the batch is exactly the classes whose full name is
  `SteamEngine.Tests.Protocol.Core.<Class>`, with no deeper namespace. After step 1 that is every
  shared class, and `Core.Lifecycle.*` is excluded by construction.
- **Batch filter:** `FullyQualifiedName~SteamEngine.Tests.Protocol.Core.&FullyQualifiedName!~SteamEngine.Tests.Protocol.Core.Lifecycle.`
  The loop skips the classes the batch covers; Lifecycle and non-Core classes keep their per-class runs.
- **Discovery checks, before running:**
  - Compute the batch's class list from `--list-tests`. Fail when it is empty.
  - Fail when a class appears in both the batch and the loop.
  - Fail when a listed protocol class ends up in neither.
- **Result checks, after running:** the batch's result counts (passed + failed + skipped) must
  equal the number of tests listed for its classes, so a silently omitted class fails the run.
- **Kept behaviour:**
  - Live per-test output (the batch prints test names with the class, as today).
  - The summary still names the failing class.
  - `STUCK_SECONDS` and the crash retry apply to the batch as one unit: a crash retries the whole
    batch once.
  - The exit status is nonzero on failure, hang or stuck.
  - Filtered mode is unchanged.
- **Ownership guard in the fast tier:** a reflection test over the test assembly.
  - Every class in namespace `SteamEngine.Tests.Protocol.Core` (exact) carries
    `[Collection(GameServerPairCollection.Name)]` and derives from `ProtocolTest`.
  - Every class in that collection lives in that namespace.
  - No `Core.Lifecycle` class uses the collection.

  This keeps the runner's namespace selection and the fixture's ownership from drifting apart.
  Red-check it by moving the attribute temporarily.

### 3. The two testing documents (`docs/current/07-testing/`)

**`writing-tests.md`: how tests should be written.** Sources: `1719-test-overhaul.md`,
`test-infrastructure.md`, `known-gotchas.md`, `.claude/rules/testing.md`. Outline:

1. **Pick the tier.** Use the cheapest tier that proves the invariant, with examples:
   - `LocalizationEntryTests` moved to the fast tier;
   - `PerfCountersTests` (fast) next to `PerfCommandTests` (protocol), with no overlap;
   - perf-harness scenarios are opt-in.
2. **Where a protocol test lives:**
   - shared Core (`ProtocolTest`, the admin pair);
   - `Core/Lifecycle` (owns its processes: boot, reload, shutdown, restart);
   - gameplay collections;
   - the unconverted root.

   Server helpers mirror the test path, one helper class per test class, named after it.
3. **Shape of a test:**
   - one happy path plus a few focused refusals or boundaries per component;
   - test a refusal next to an allowed case;
   - no feature × failure cross-product;
   - preserve existing regressions.
4. **Drive the real path.**
   - The client action under test comes from a real request.
   - Server helpers only arrange setup and report state.
   - The admin only where the scenario needs it; disposable accounts for player behaviour.
5. **Ownership and cleanup.** `GameTestScope`:
   - `NewAccount`, `CreateCharacter`, `RegisterCleanup` (registered *before* the change, run LIFO
     after the socket detaches);
   - observed disconnect before account deletion;
   - fail-closed `MarkUnusable`.

   Process-global state (settings, perf counters, logout delay) is read first, restored, then
   verified. Example: `PerfCommandTests.OwnPerfCounters`.
6. **Observation.**
   - Fence logs before each command (`TestCommands.Ask`, log marks).
   - Never sleep; poll with a bound.
   - Prove an absence only after an ordered positive fence (`AssertNoMessageBeforeFence`).
   - Exact assertions, with failure messages that list what was found.
7. **Don't trust what you test.** A persistence test passes data between steps in test code, not
   through saved tags (#1728).
8. **Gotchas that bite most.**
   - The first account is GM.
   - ScriptArgs shapes.
   - Defname resolution of bare words.
   - Underscores in names.
   - Character creation isn't idempotent.
   - One full-boot run at a time.
   - Don't edit `scripts/` during a run.
   - Fixed ports.

   Each points to `known-gotchas.md` for detail.
9. **Validating a change.**
   - Red-check (A/B).
   - Run the related classes together.
   - Run the fast tier.
   - `test-full.sh` filters are class-name substrings: a filter that matches nothing passes without
     running anything.
10. **Examples:** short excerpts from converted classes (`CommandTests`, `PerfCommandTests`,
    `PersistenceRoundTripTests`, `LocalizationEntryTests`), each annotated with the principle it
    shows.

**Decision (2026-12-12):** `1719-test-overhaul.md`, `test-infrastructure.md` and `known-gotchas.md` are deleted.
Their still-true content goes into the two new pages in `docs/current/07-testing/`. A reference section
in `writing-tests.md` covers the fixtures, clients, probes, runner and the gotchas catalogue.
`.claude/rules/testing.md` is updated to point at the new pages, and every link to the old pages is
repointed.

**`current-state.md`: current state of tests.** It is short: one screen.
- **Follows the guide:** shared Core, `Core/Lifecycle` and the fast tier.
- **Older tests:** the root `Tests/Protocol/*` gameplay classes. Some own their server pairs ad hoc,
  share the first (GM) account, sleep, copy login helpers or assert loosely. Treat them as
  regression coverage, not as examples.
- **Known plans:** `DefsAndDupesTests` (#1744), the localization gaps (#1641), #1753, #1574, the
  known flaky classes (#890, #1313). Otherwise, convert a class when its area is next worked on.

**Docs housekeeping**
- Link both pages from `docs/current/README.md`.
- `docs/wiki/Process/Dev-Process.md` describes the runner grouping.
- Fix comments and skills that cite the deleted pages.

### 4. Audit

- Map every class that was under `Tests/Protocol/Core` at #1719's start (from `824b856a`) to where
  it went: a converted class, Lifecycle, the fast tier, the perf harness, the unconverted root, or
  deleted with a reason (e.g. `ItemDecayPersistenceTests`, deleted by the maintainer as useless).
- Post the table on #1719 so no regression silently disappears.

### 5. Proof (targeted runs only; the maintainer runs the full suite)

- `scripts/test-fast.sh`, including the new ownership guard.
- Runner selection: check the batch's class list and the per-class list against
  `--list-tests`. Prove the discovery checks fail by injecting an overlapping class and an empty
  selection temporarily.
- One mixed shared run with one boot and teardown, and order independence: run the shared batch
  as the runner does. It must show a single `BOOT`/`STOPPED` pair, and every shared class must pass.
- Lifecycle independence: run one representative Lifecycle class (`ShutdownSaveTests`) the way the
  loop does. It boots its own servers, and the batch doesn't pick it up.
- Cleanup-failure propagation is already red-checked in #1729 (`Shared-session cleanup failed`).
  Cite it rather than repeat it.

### 6. Close-out

- Independent review: one for the runner and guard change, and the docs reviewed fact by fact
  against the code.
- PR from the template, title `tests: batch shared Core protocol tests, add testing guide (#1730)`.
- Post on #1719:
  - the audit table;
  - the remaining gaps (#1641, #1744, #1753, #1574);
  - real-client limitations (the 7.0.15.1 test client proves nothing about 3.0.6m);
  - "full suite: run by the maintainer".

  Close #1730 when its PR merges. Close #1719 after the maintainer's full-suite result.

## Order

1. Work on top of the #1729 branch (`1730-shared-batch-and-guide`). The maintainer merges.
2. Move `DefsAndDupesTests`.
3. Runner, plus the ownership guard.
4. The docs (both pages and housekeeping).
5. The audit.
6. The proof runs.
7. Review, then the PR, then the comments on #1719.
