# moriaengine documentation

This is the current, maintained documentation for moriaengine - a .NET 10 (ported from .NET Framework) rewrite of
SteamEngine, itself a C# reimplementation of a Sphere-style Ultima Online server emulator,
carrying the Czech "Erebor" shard's converted content and lore (Lord of the Rings themed:
Gondor/Mordor realms, Carn Dûm, etc).

**This is not the same thing as `docs/` one level up.** That folder is the *original*
SteamEngine project's own historical material (LScript language notes, CVS history, trigger
lists, old Erebor planning pages) - useful background, not maintained, not guaranteed
accurate against the current code. Everything in `docs/current/` is written against the
code as it stands today and is expected to be kept that way - see "How changes land" in the
repo-root `AGENTS.md`: a change to a documented system updates its page here in the same PR.

## How to use this

Each page is written at a "middle ground" depth: enough to explain how a system actually
works and *why* it's built the way it is (pitfalls the design avoids, alternatives rejected,
open gaps), stated as how it works now: the story of a fix belongs in the issue and PR. It
doesn't reproduce exact method signatures the code itself already states better. A page
should write its conventions (how new code must do something) as rules ("must", "should",
"never"), apart from its description of how existing code works. File:line references point at the real, current location of the thing being
described - if a reference goes stale, that's a documentation bug, fix it.

A lot of the "why" content here was mined from the old session log, now archived as
`docs/history/claude-md-log.md` - hard-won design reasoning that would otherwise have stayed
buried in a log whose job was session continuity, not permanent reference.

## Table of contents

### 1. Overview
- [Architecture overview](01-overview/architecture-overview.md) - the whole repo at a
  glance: what each top-level project is, how the processes relate at runtime (AuxiliaryServer
  + GameCore + a real UO client), and the Sphere-style `[ThingTemplate]` content model.
- [Repo structure](01-overview/repo-structure.md) - a directory-by-directory tour.
- [Glossary](01-overview/glossary.md) - Sphere/UO/engine-specific terms used throughout
  these docs (ItemDef, TagHolder, FieldValue, DupeItem, plevel, cliloc, etc).

### 2. Engine core (GameCore)
- [The Thing model](02-engine-core/thing-model.md) - `Thing`/`AbstractItem`/`AbstractCharacter`,
  UIDs, the Item/Character class-per-template split, and def-vs-instance data ownership.
- [Scripting & code generation pipeline](02-engine-core/scripting-pipeline.md) - how
  attributed script C# and definition files feed the compile-time Roslyn generators (nothing is
  generated at runtime or written to disk).
- [Scripting generators](02-engine-core/code%20generators/scripting-generators.md) - every
  Roslyn generator, with examples.
- [LScript](02-engine-core/lscript.md) - the embedded scripting language used by `.scp`/`.def`
  content and raw-LScript dialogs: triggers, the `{a,b}` random-range operator, known parser
  quirks.
- [Persistence & saving](02-engine-core/persistence-and-saving.md) - how a def's values come
  from scripts and a save (`FieldValue`'s default and current value), typed fields vs tags,
  and the generic save/load pipeline.
- [Tags & timers](02-engine-core/tags-and-timers.md) - `TagKey`/`TagHolder`, `Timer`/
  `BoundTimer`, why timers are "just tags" and what that buys you for persistence.
- [Trigger system architecture](02-engine-core/trigger-system-architecture.md) - triggers, chains, trigger groups vs
  plugins, adding a trigger point, the `@denyX`/`@X`/`@afterX` naming convention, GMs.
- [Trigger catalog](02-engine-core/trigger-catalog.md) - every chain with its order, args and handlers, and the old
  and Sphere names (#1558).
- [Deny results and the default check](02-engine-core/trigger-system-architecture.md#10-deny-results-and-the-default-check) - the
  `TryCancellableTrigger`/`On_Deny*`/`args.Result` pattern used everywhere an action can be
  blocked (pickup, drop, trade, equip), and why reach is checked after it.
- [Plugins](02-engine-core/plugins.md) - objects attached to a thing that hear its triggers,
  keep data and a timer, and save with it: how to declare, install and use one.
- [Regions](02-engine-core/regions.md) - `Region`/`StaticRegion`/`DynamicRegion`/
  `FlaggedRegion`, how dynamic regions (houses, ships) take priority over static ones.
- [Networking & the protocol layer](02-engine-core/networking-protocol.md) - packet
  read/write, `GameState`, login → character list → enter world, the target-cursor flow.
- [Performance review](02-engine-core/performance-review.md) - #1161: how EreborNext and Sphere 0.56b handle load,
  measurements of ours with a populated world and 50 simulated players, ranked problems and fixes, the stress-test setup.
- [Performance report after the plan](02-engine-core/performance-report-2026-11.md) - #1176: the same measurements
  after every step of the review's plan, each number beside its "before", where the time goes now, what to do next.
- [Multithreading with STM](02-engine-core/multithreading-and-stm.md) - #1165: the Shielded library and newer options,
  measured costs, whether optimistic multithreading would help this server (no), what to do instead if cores are needed.

### 3. Admin & GM tooling
- [The `.info` and `.settings` dialogs](03-admin-tooling/info-and-settings-dialogs.md) -
  using them, `[ViewableClass]`/`[ViewDescriptor]`, adding a GM-tunable setting, tips,
  generator rules and diagnostics.
- [GM commands](03-admin-tooling/gm-commands.md) - `CommandsAuthorization`, the
  default-deny-above-plevel-4 fallback, the target-cursor command pattern (`.flip`/`.kill`
  shape) vs self-referential commands (`.TagList` shape).
- [World setup](03-admin-tooling/world-setup.md) - `.SetupWorld`, the add-only way to get things into the world
- [Dialog framework](03-admin-tooling/dialogs-framework.md) - `CompiledGumpDef`,
  `ImprovedDialog`/`GUTATable`/`GUTAButton`/`GUTACheckBox`, `DialogArgs`, dialog stacking.

### 4. Gameplay systems
- [Combat](04-gameplay-systems/combat.md)
- [Skills (overview)](04-gameplay-systems/skills-overview.md)
- [Magery & spells](04-gameplay-systems/magery-spells.md)
- [Notoriety & murder counts](04-gameplay-systems/notoriety.md)
- [Leveling & experience](04-gameplay-systems/leveling-experience.md)
- [Professions](04-gameplay-systems/professions.md)
- [Quests](04-gameplay-systems/quests/README.md) - one file per quest: the rank quests (Expert, Master, Grandmaster), the journal, and the rules for quest ports
- [Races & nations](04-gameplay-systems/races-and-nations.md)
- [Abilities & talents](04-gameplay-systems/abilities-and-talents.md)
- [Item ATTR flags](04-gameplay-systems/item-attr-flags.md) - the Sphere-style bitflag
  system (`attr_decay`, `attr_invis`, `attr_lockeddown`, ...), built out across #217-#225.
- [Item decay](04-gameplay-systems/item-decay.md) - the per-item-timer decay system and
  its corpse/item rate split.
- [Housing](04-gameplay-systems/housing.md)
- [Travel stones](04-gameplay-systems/travel-stones.md)
- [House lockdown & security](04-gameplay-systems/house-lockdown.md) - `attr_lockeddown`/
  `attr_secure` on top of the Housing system.
- [Doors](04-gameplay-systems/doors.md)
- [Corpses & death](04-gameplay-systems/corpses-and-death.md)
- [Trading & secure trade](04-gameplay-systems/trading-secure-trade.md)
- [Economy: banking & vendors](04-gameplay-systems/economy-banking-vendors.md)
- [Bankers, cheques and purses](04-gameplay-systems/banker.md)
- [Guilds and guildstones](04-gameplay-systems/guilds.md) - Erebor's guildstone, its menu and ranks (#884).
- [Parties](04-gameplay-systems/parties.md) - short-term groups and the `.party` dialog (#916).
- [Towns](04-gameplay-systems/towns.md) - Erebor's town stones: citizens, tax, treasury, mayors (#892).
- [Spawning](04-gameplay-systems/spawning.md)
- [Guard bosses](04-gameplay-systems/guard-boss.md)
- [Pets & NPC AI](04-gameplay-systems/pets-and-npc-ai.md)
- [Monster loot](04-gameplay-systems/monster-loot.md) - Erebor's @NPCRestock loot and
  i_monster_create gold, ported (#791); human NPCs' @NPCRestock clothing as newbie gear (#793).
- [Elite monsters](04-gameplay-systems/elite-monsters.md) - Erebor's rare elite form of spawned
  high-experience monsters: stronger, absorbs player damage, richer loot, leaves after 20 min (#794).
- [Monster abilities](04-gameplay-systems/monster-abilities.md) - Erebor's `TEVENTS=e_*` special
  attacks as passive abilities: every implemented one, where it hooks in, how it's tuned (#653, #797).
- [NPC speech](04-gameplay-systems/npc-speech.md) - Erebor's `[SPEECH]` blocks (TSPEECH), how hearing
  works, and the converted `[SpeechStub]` placeholders that hint GMs which speech is unported (#825).
- [Movement & character collision](04-gameplay-systems/movement-and-collision.md) - the
  `WalkRunOrFly` pipeline and Sphere's stamina-gated shove past other characters (#767).
- [Crafting & gathering](04-gameplay-systems/crafting-gathering.md)
- [Item double-click & the "use" action framework](04-gameplay-systems/item-use-and-dclick.md) -
  how dclick/`.usehand` decide what an item does, and the data-driven equip-and-use hook.
- [Day/night cycle & weather](04-gameplay-systems/day-night-weather.md)

### 5. Localization
- [Localization](05-localization.md) - the resx-based `CompiledLocStringCollection<T>`
  pipeline, `ScriptedLoc`, per-language override flow.

### 6. Separate tooling projects
- [SphereShardConverter](06-tooling/sphere-shard-converter.md) - the one-time Sphere →
  moriaengine content migration tool.
- [RemoteConsole](06-tooling/remote-console.md)
- [AuxiliaryServer](06-tooling/auxiliary-server.md) - login/account-list server, separate
  process from GameCore.

### 7. Testing
- [Test infrastructure](07-testing/test-infrastructure.md) - `GameServerPairFixture`,
  `TestGameClient`, the two-tier (fast/full-boot) test split, account/character conventions.
- [Known gotchas](07-testing/known-gotchas.md) - the accumulated list of sharp edges found
  while building protocol tests against this engine (encoding, account caps, the
  CanReach-after-deny-chain trap, ScriptArgs' dual shape, and more).

### 8. History & decisions
- [Design decisions log](08-history/design-decisions-log.md) - durable "why it works this
  way" reasoning distilled from session history, organized by system.
- [Known gaps & tech debt](08-history/known-gaps-and-tech-debt.md) - what's deliberately
  incomplete, deferred, or flagged as needing a future decision.
