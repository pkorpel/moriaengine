# Current state of tests

[Writing tests](writing-tests.md) says how tests should be written. Many existing tests don't follow it
yet. Treat those as regression coverage to keep, not as examples to copy.

## What follows the guide

- **Fast tier** (`Tests/` outside `Protocol` and `Perf`, plus `AuxiliaryServer.Tests/` and
  `Tools/SteamEngine.Generators.Tests/`).
- **`Tests/Protocol/Core/`**: the classes on the shared admin pair, with owned sessions,
  verified cleanup and fenced output. `CommandSetupPermissionTests` deliberately runs on its own
  pair.
- **`Tests/Protocol/Core/Lifecycle/`**: tests that boot, reload, restart or shut down their own servers.
- **`Tests/Perf/`**: opt-in harness scenarios.

## What doesn't yet

About 235 older protocol test files in `Tests/Protocol/` (the gameplay areas, `Skills/`, and
`DefsAndDupesTests`) don't follow the guide. Typical departures:

- **Own boots:** almost every file defines its own collection and boots its own pair, which
  makes the full suite take about 3 hours.
- **Sleeps:** about 200 files use `Thread.Sleep` to let the server settle.
- **Login code:** about 110 files carry their own copy of the login and retry loop instead of
  `TestCommands`.
- **Shared accounts:** about 60 files log in as `protocoltest`. As the first account, it runs with GM
  authority and is shared by every test in the class.
- **Assertions and cleanup:** some assert loosely, or clean up only on success.

There is no plan to convert the older classes in bulk. A class must be converted, following the guide and
keeping its regressions, before any new test is added to it.

## Deliberate coverage choices

- **The smoke repeats area tests on purpose.** `CoreSmokeTests` drives speech, movement, items,
  equipment, a potion and a dialog across a recompile and across a restart. The area tests own the
  details and the refusals; the smoke proves that the same interactions still work on a reloaded world.
- **Generic menus and their gameplay are tested apart.** `MenuStyleTests` checks the gump and
  picture-menu adapters with deterministic content; `MenuGameplayTests` checks real Tracking,
  Summon and Polymorph choices. Random skill outcomes never prove generic UI behaviour.
- **Visibility sets `Flag_Insubst` directly.** Hiding, stealth, spells and `.invis` belong to
  gameplay tests, not to the replication rules `WorldVisibilityTests` covers.
- **No movement sequence rejection test.** The movement worker echoes the client's sequence
  number without validating it, so there is nothing to refuse.
- **No SIGTERM test.** Nothing handles the signal, by design
  ([persistence and saving](../02-engine-core/persistence-and-saving.md)), so it never saves.
- **No first-save buffer reservation test.** The maintainer removed the assertion together with
  the save-pool accessors that existed only for it.
- **No timing assertions in functional tests.** Large container deletion checks the packets and
  the deleted contents, not the time it took; speed belongs to the perf harness.
- `TriggerDispatchTests` keeps on the shared pair only the dispatch cases that need real things.
  They should move to the fast tier once fast tests can create things; no issue tracks that yet.

## Known problems with tracked plans

- `DefsAndDupesTests` (the #937 defs check) stays unconverted outside Core. Its dupe checks are being
  replaced by #1744.
- Localization: the fast `LocalizationEntryTests` checks that every live entry resolves. Lifecycle
  registration, orphaned or one-language resx keys, and Czech diacritics are untested (#1641).
- A `TimerKey` saved as a value reloads with the wrong name (#1753), so `PersistenceRoundTripTests` doesn't cover
  `TimerKey` values.
- `AttrFlagTests.InvisItemHiddenUnlessExplicitlyRevealed` fails (#1574).
- `BankerDialogTests` fails when its class isn't first in a run (#890). `ThingErrandTests` can fail in a
  mixed run (#1313).
- The protocol test client is 7.0.15.1. A green protocol test proves nothing about the 3.0.6m client
  most players use.
