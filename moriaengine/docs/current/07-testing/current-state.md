# Current state of tests

[Writing tests](writing-tests.md) says how tests should be written. Many existing tests don't follow it
yet. Treat those as regression coverage to keep, not as examples to copy.

## What follows the guide

- The fast tier: `Tests/` outside `Protocol` and `Perf`, `AuxiliaryServer.Tests/` and
  `Tools/SteamEngine.Generators.Tests/`.
- `Tests/Protocol/Core/` with its `Lifecycle/` folder, and some protocol classes elsewhere.
- `Tests/Perf/`, the opt-in harness scenarios.

A protocol class that derives from `ProtocolTest`, gets its accounts from `Scope.NewAccount()` and
registers cleanup before it changes anything is probably following the guide.

## What doesn't yet

Most protocol classes outside `Tests/Protocol/Core/` don't. Typical departures:

- **Own boots:** the class defines its own collection and boots its own pair, which is most of the
  full suite's running time.
- **Sleeps:** `Thread.Sleep` to let the server settle.
- **Login code:** a private copy of the login and retry loop instead of `TestCommands`.
- **Shared accounts:** fixed account names, or `protocoltest`, which as the first account runs with
  GM authority and is shared by every test in the class.
- **Assertions and cleanup:** loose assertions, or cleanup only on success.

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
- Outside Core, `scripts/test-full.sh` still runs each protocol class in its own `dotnet test`, which
  hides tests that fail when run with others. #1757 runs the whole tier in one process and fixes
  those tests.
- `BankerDialogTests` fails when its class isn't first in a run (#890). `ThingErrandTests` can fail in a
  mixed run (#1313).
- The protocol test client is 7.0.15.1. A green protocol test proves nothing about the 3.0.6m client
  most players use.
