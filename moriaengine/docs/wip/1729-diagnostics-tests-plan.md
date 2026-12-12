# #1729 plan: localization and perf diagnostics

Parent: #1719. Principles: [`1719-test-overhaul.md`](1719-test-overhaul.md). Dependency #1721 is closed.

## Goal

Each diagnostic check runs in the cheapest tier that proves it, and no test leaves process-global
diagnostic state behind. Afterwards `Core/WIP` holds only `DefsAndDupesTests` and its README.

## Coverage review

| Check | Today | After |
|---|---|---|
| Every live loc entry resolves in English and Czech | Full-boot `Core/WIP/LocalizationVerificationTests`: own boot, copied login helpers, asserts only `missing=0` (passes vacuously) | **Fast tier** `Tests/Infrastructure/LocalizationEntryTests`. The resx is embedded in `Common`, the loc classes live in referenced assemblies, and `ScriptedLocResxBridge.RegisterAll()` is idempotent, so no server is needed |
| `PerfCounters` semantics (off, on, off keeps counts, reset, percentiles) | Fast `Tests/Infrastructure/PerfCountersTests`, repeated by `PerfCommandTests` | Fast tier only |
| `.perfon`/`.perfoff`/`.perfreset`/`.perf` reach `PerfCounters` with admin authority; a live packet and lock wait are counted | `Core/WIP/PerfCommandTests`: a private boot per fact, sleeps | `Core/PerfCommandTests` on the shared pair, owning and restoring the counter state |
| `.TestPerf` report samples the longest GC pause | A `PerfCommandTests` fact that leaves the probe thread and timer running | `Tests/Perf/PerfProbeReportTests`: opt-in `[PerfFact]`, own boot like the other harness scenarios, run with `scripts/test-perf.sh PerfProbeReportTests`. It tests harness tooling, not engine behaviour, and its server exits afterwards, so `PerfProbe` needs no `stop` |

The localization gaps found (registration lifecycle, orphaned keys, English/Czech parity, diacritics)
are recorded on #1641 and are not fixed here.

## Design

### Localization (fast tier)

- `Tests/Infrastructure/LocalizationEntryTests.cs`, one fact:
  1. Reflect over the `Common`, `GameCore` and compiled-scripts assemblies for non-abstract
     `CompiledLocStringCollection<>` subclasses.
  2. Read every language through the real `Loc<T>.Get(Language)`.
  3. Call `ScriptedLocResxBridge.RegisterAll()`, then read every `KnownDefnames` entry through
     `LocManager.GetLoc`.
  4. Take the missing-entry text from the real API, by asking `GameTextResources.GetEntry` for a
     key that doesn't exist, rather than copying the literal.
  5. Assert that each language checked more than zero entries and that nothing is missing. The
     failure lists every missing `type:language:key`.
- Delete `Tests/Protocol/Core/WIP/LocalizationVerificationTests.cs` and its server helper,
  `scripts/Tests/LocalizationVerificationTests.cs`.
- Red check: temporarily rename one resx key; the test must fail and name it.

### Perf commands (shared pair)

- `git mv` the test to `Tests/Protocol/Core/PerfCommandTests.cs`. It becomes a
  `[Collection(GameServerPairCollection.Name)]` `ProtocolTest` and runs as `Scope.Admin`.
- Ownership:
  1. Before changing anything, read the prior state from `.perf` (`PERF: perfCounters on|off`).
  2. Register cleanup first. If the prior state was off, it runs `.perfoff` and `.perfreset`; if
     on, it runs `.perfon`.
  3. Cleanup then checks that `.perf` reports the prior state, with no counts when off. A failure
     marks the shared fixture unusable through `GameTestScope`.
  4. Counts from before the test can't be restored, because `.perfon` always opens a fresh window.
     A comment in the test says so.
- No sleeps. `AsyncCore.HandlePacket` records `Held` inside the global lock, and a connection's
  packets are handled in order, so the next `.perf` sees the earlier speech's count.
- The single fact, `PerfCommandsDriveLiveCounters`:
  1. `.perfon`, a speech, then `.perf`: the report shows `on`, `TalkRequestInPacket: n=` and
     `lockWait n=`.
  2. `.perfoff`, then `.perf`: the report shows `off` and still has the counts.
  3. `.perfreset`, then `.perf`: the report has no counts.

  The off/on edge cases stay in the fast tier.

### GC report (perf harness)

- `Tests/Perf/PerfProbeReportTests.cs`: a `[PerfFact]` in `PerfCollection` that owns its own
  `GameServerPairFixture` and account.
  - It runs `start`, `gc`, then `report gctest`.
  - It keeps the `timers=`, `fullBlocking >= 1` and pause-above-zero assertions.
  - It reads the report line up to its ` |` end marker, as `PerfProbeTests.Do` does.

### Docs

- `docs/current/07-testing/test-infrastructure.md`: add `PerfCommandTests` to the shared collection
  list.
- `docs/current/05-localization.md`: point to the fast test.
- `docs/current/02-engine-core/performance-review.md` section 9: name the GC report test and how to
  run it.

## Validation

1. `scripts/test-fast.sh "FullyQualifiedName~LocalizationEntryTests"`, plus the red check.
2. `scripts/test-full.sh 'PerfCommandTests|WorldVisibilityTests'`. Red check: a restore that
   targets the wrong state must mark the fixture unusable.
3. `scripts/test-perf.sh PerfProbeReportTests`.
4. `scripts/test-fast.sh`, then an independent review, then the PR.
