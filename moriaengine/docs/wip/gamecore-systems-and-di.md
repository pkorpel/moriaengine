# GameCore systems and the DI migration

This page maps GameCore's systems onto the DI orchestrator and records the original migration plan.
Implementation progress belongs in the issues and PRs under #1594 and in
[di-orchestrator.md](di-orchestrator.md), which describes how the orchestrator works.
The auxiliary link's current ownership, console adapter and log replay are described in
[Networking & the protocol layer](../current/02-engine-core/networking-protocol.md#auxiliary-link-ownership-and-startup-output).

The catalog and lifecycle traces describe the pre-DI GameCore at `3f080d7c`; they are a reference
snapshot, not migration status. Paths are relative to `moriaengine/`;
starting references are the [architecture overview](../current/01-overview/architecture-overview.md),
[scripting pipeline](../current/02-engine-core/scripting-pipeline.md), and
[persistence notes](../current/02-engine-core/persistence-and-saving.md).

## Catalog: 12 top-level GameCore systems

Read the owner column as **contains the live state**, not merely **calls into it**. A script generation means one loaded set of compiled script types and their registrations. A world can be cleared without replacing that generation. A connection can outlive both.

| System and entry points | What owns the state today; when it is populated and cleared | Callers, dependencies and capability to expose |
|---|---|---|
| **1. Host, execution gate and game clock** - [`MainClass`](../../GameCore/Main.cs), [`RunLevelManager`](../../GameCore/RunLevel.cs), `Globals.PauseServerTime` | `MainClass` owns the process lock and exit token; run-level flags and the pausable game clock are static. Boot, save, reload and shutdown change them. `Globals.Src` is ambient execution context, not a process configuration setting. | Packet handling, timers and commands need serialized access, a clock or a run-state check, not the whole host. Keep process cancellation distinct from stopping one world. |
| **2. Boot configuration and diagnostics** - [`Globals.LoadIni`](../../GameCore/Globals.cs), `CoreLogger.Init`, prototype [`GameConfiguration`](../../GameCore/Configuration/GameConfiguration.cs) | INI values, derived values such as `SquaredReachRange`, and the world tag holder currently meet in `Globals`. `instance = new Globals()` reads the INI; `Globals.Init()` is empty. `ClearAll()` constructs another `Globals` and reads it again. `perfCountersApplied` guards a process setting against being reapplied. | Boot and individual consumers need typed, local options. Persistence needs the *world's* global tags. File logging needs log options, not a world. Separate these before changing when settings take effect. |
| **3. Section-file reader** - [`PropsFileParser.Load`](../../GameCore/PropsFileParser.cs), `PropsSection`, `TriggerSection`, `PropsLine` | Line number, current section and current trigger belong to one lazy enumeration over the caller's stream. No persistent registry or `Init`. Sections are mutable: consumers pop lines. | `ScriptLoader.LoadFile`/`ReloadSections`, `WorldSaver.InvokeLoad`, and the offline converter supply their own `StartsAsScript` policy. Expose parsing, not interpretation or save loading. Preserve line numbers, duplicate properties, trigger text and diagnostics. This is **not** the INI reader. |
| **4. UO client data** - [`TileData.Init`](https://github.com/pkorpel/moriaengine/blob/3f080d7c/moriaengine/GameCore/TileData.cs), `ItemDispidInfo` in `DispidInfo.cs`, [`MultiData.Init`](https://github.com/pkorpel/moriaengine/blob/3f080d7c/moriaengine/GameCore/MultiData.cs), `SoundMul`, `CharData`, `Regions/StaticSector.cs` | Boot fills land flags, item display records and multi descriptions; these are not rebuilt by `MainClass.LoadAll`. Static sector data and facet readers are cached on demand. `SoundMul.Init` optionally writes a report; it isn't a live sound registry. | Def finalization, movement, LOS and map placement need read-only lookups. `TileData.GenerateMissingDefs` and `CharData.GenerateMissingDefs` need **both** client data and loaded script defs: keep generation a later operation, not a reader constructor. The converter also calls `TileData.Init`. |
| **5. Scripts and content** - [`CompilerInvoker`](https://github.com/pkorpel/moriaengine/blob/3f080d7c/moriaengine/GameCore/CompiledScripts/CompilerInvoker.cs), [`ClassManager`](https://github.com/pkorpel/moriaengine/blob/3f080d7c/moriaengine/GameCore/CompiledScripts/ClassManager.cs), [`ScriptLoader`](https://github.com/pkorpel/moriaengine/blob/3f080d7c/moriaengine/GameCore/ScriptLoader.cs) | Owns logically one generation: assembly/file tracker, type and factory tables, functions (`ScriptHolder`), named content (`AbstractScript`), thing model and plugin type indexes, constants, skills, trigger groups, gump defs and localization contributions. Bootstraps, generated classes and file sections populate different indexes; `ForgetAll` fans out to their individual cleanup methods. | Commands, entities, packets and persistence need narrow capabilities: e.g. find a function, construct a saved type, resolve a def, run a trigger. `PluginDef` is content; a plugin attached to a `PluginHolder` is live state. A dialog definition is content; an open gump belongs to a connection. LScript parsing/evaluation is an implementation used by several of these, not another top-level lifetime. |
| **6. World objects and global state** - [`Thing`](../../GameCore/Thing.cs), `UIDArray`, `TagHolder`, `PluginHolder`, `Globals.Instance` | `Thing.things` owns the UID index. Normal creation registers the object; loading restores saved identities. Instances own their def reference, containment, tags and plugins. Global tags also persist. `Thing.ClearAll()` invalidates UIDs and clears the index; `MainClass.ClearWorld()` replaces the global holder and clears view/command caches. | Save coordinators, commands, maps and packets need UID lookup/enumeration; creation needs defs. Sectors and connections reference things; neither should own the UID table. Keep input/source context and last-created references out of a future process singleton. |
| **7. Accounts and character ownership** - [`AbstractAccount`](../../GameCore/AbstractAccount.cs), `AccountSaveCoordinator` | A case-insensitive static name table is filled by account construction during login or load and emptied by `ClearAll`. Accounts own character slots; a live account and its `GameState` can point at each other. Account creation can invoke the script function `CreateGameAccount`. | Login needs authenticate/create; save needs enumeration and `$name` resolution; character selection needs slot lookup. The account store is **world**, not socket or process, lifetime. |
| **8. Spatial world and regions** - [`Map`](../../GameCore/Regions/Map.cs), `Sector`, `StaticRegion`, `ActivityGrid` | Plane objects are cached; their dynamic sectors, players, regions and awake-area counts describe the current world. `Map.Init()` indexes loaded things. `ClearAllDynamicStuff` clears contents/regions, not the process MUL files. `Map.ForgetScripts()` also drops ground-type references and activity hooks. | Movement, AI, visibility and networking query this index. It needs geometry from UO data, ground types from scripts and live things from the world. `StaticRegion.ReloadFromScripts` needs retained **source filenames** after a failed world load. |
| **9. Timers** - [`Timer`](../../GameCore/Timers/Timer.cs), `TimerPriorityQueue`, `BoundTimer`, `FunctionTimer`, `TriggerTimer`, `MethodTimer` | A static worker, wake signal, change queue, heap and clear-generation counter schedule work. Scheduled entries refer to a particular owner/callback; the worker survives a recompile. Load can enqueue timers *before* the worker starts. `Clear` invalidates old work; it is not worker shutdown. | Gameplay schedules deadlines; persistence restores them. Dispatch needs the game clock, run state, lock and callback environment. A `BoundTimer` weakly references its holder, but a `FunctionTimer` also holds a `ScriptHolder` and arguments. |
| **10. Persistence, codecs and copy support** - [`WorldSaver`](../../GameCore/Persistence/WorldSaver.cs), [`ObjectSaver`](../../GameCore/Persistence/ObjectSaver.cs), `DeepCopyFactory` | Bootstrap supplies codecs/coordinators, including generated script implementors. These tables are not the per-operation UID maps, delayed loader/saver queues or copy identity maps. `WorldSaver.pending` owns a formatted save until written and finished. `ClearJobs` abandons work; `ForgetScripts` removes script registrations. | World load/save needs defs, entity/account resolvers, timer hydration and script stream hooks. Deep copy similarly needs an implementor catalog and a *separate* operation's identity map; it isn't a disk save. |
| **11. Game networking and client sessions** - [`GameServer`](../../GameCore/Networking/GameServer.cs), [`GameState`](../../GameCore/Networking/GameState.cs), `GameServerProtocol`, `IncomingPackets`, `MovementState`, `SyncQueue` | The listener and client set belong to the process; cipher, socket, target cursor and open-gump tables to each connection. Movement/sync workers queue live objects. `GameServer.Exit` disposes the listener; recompilation instead backs up/relinks characters. | Transport calls packet handlers; handlers call login, world, scripts and maps; world changes send packets back. Expose transport/encoding separately from session-to-world dispatch. `Communication/` already supplies transport and packet infrastructure; don't move gameplay into it. |
| **12. Auxiliary-server link** - `GameCore/AuxServerPipe/AuxServerPipeClient.cs`, `AuxServerPipe/IncomingPackets.cs` in the reference snapshot | GameCore creates a named-pipe factory and reconnect timer. A connected instance subscribes to logger events; `On_Close` unsubscribes and schedules reconnect. A game timer announces startup. The peer is another process, not a GameCore service. | Host/diagnostics send identity, readiness and log output; incoming console packets call command, exit or retry paths. Inject a small outbound link and inbound command sink. Link availability must not be a prerequisite for world readiness. |

## What must be ready, and why

These are the key readiness constraints in [`MainClass.Init`, `RecompileScripts`, `ForgetAll`, `LoadAll` and `Exit`](../../GameCore/Main.cs):

1. **First boot:** touching `Globals` can read or write `steamengine.ini` before `Globals.Init`; initialization must honor the missing-INI exit request before compiling scripts.
2. **Compiled registrations precede script sections:** `ClassManager` bootstraps and discovers compiled types before file loading, including generated holders, codecs, template glue, and def section loaders/constructors.
3. **File loading precedes content binding:** script sections and UO data are available before `ThingDef`, `Map`, defs, trigger holders, and dialogs finish deferred work; some field and constant resolution remains lazy.
4. **Defs and codecs precede world loading; world loading precedes indexes:** load hooks and delayed references finish before timers and map indexing; `CheckCodeMadeDefs` is a post-load diagnostic, not a producer.
5. **Startup follows readiness:** the listener binds before map indexing on boot; then Common types and late script `Init` run before `@startup`. Live-world enumeration and save hooks remain under the game lock.
6. **Recompile is not first boot:** save, run shutdown hooks, clear world/timers/script registrations, then compile and load again; do not start a second listener, MUL reload, or timer thread. Failed compilation enters `AwaitingRetry`.
7. **Save policy stays explicit:** `.exit` saves, `.exitnosave` does not; finish pending writes and run shutdown hooks in `Exit`, not implicitly in `Dispose`.

The sequence is not a general rule that every expression must be evaluated before gameplay; `ResolveEverythingAtStart` controls that behavior.

## Text resync is an identity-preserving edit, not a new scope

For a concrete example, edit one `[events ...]` section. [`ScriptFileCollection.GetChangedFiles`](https://github.com/pkorpel/moriaengine/blob/3f080d7c/moriaengine/GameCore/ScriptFilesCollection.cs) finds new files and calls `ScriptFile.CheckChanged` on tracked files. Changed metadata or disappearance calls `Unload()` on **that file's** `IUnloadable` entries. Detection itself mutates state. [`ScriptedTriggerGroup.Unload`](../../GameCore/LScript/ScriptedTriggerGroup.cs) clears its trigger dictionary and marks the group unloaded; it does not remove its identity from `AbstractScript.byDefname`. `ScriptLoader.Resync` rereads existing changed files. `GetNewOrCleared` finds the old group; `Load` installs **new `LScriptHolder` bodies on the same group** and unmarks it. A holder already referencing the group sees the new behavior. An unchanged file's group and bodies are not rebuilt. A removed group is not silently replaced with an empty, ready group.

Defs have a related but stricter rule: [`AbstractDef.LoadFromScripts`](../../GameCore/AbstractDef.cs) resolves primary/alternate names, refuses a type change or duplicate live definition, and reuses/re-registers the compatible unloaded instance. [`FieldValue.SetFromScripts`](../../GameCore/FieldValue.cs) updates the default without overwriting a manually changed current value. `LScriptMain.LoadAsFunction` likewise recompiles an unloaded named function holder in place. Keep file provenance, aliases and object identity; do not dispose the script or world scope on text edits. Today's resync is **not** an atomic transaction: unloading precedes rereading, and section errors can be logged and skipped.

## Services and lifetimes

The orchestrator has two lifetimes: core services (`ICoreService`) live as long as the host, and script
services (`IScriptService`) live from `LoadScripts` to `UnloadScripts`. Core never depends on a script
service; the planner rejects it. The catalog's systems split like this:

| Group | Lifetime | Candidates |
|---|---|---|
| UO data | core | `TileData` with `ItemDispidInfo` (one service: they share the item array), `CharData` body defs, map and statics readers. Multi data is done. `SoundMul` writes a report and holds nothing, so it is a startup step, not a service. |
| Host and process | core | The run level and `globalLock` (the execution gate), the game clock, the timer worker (scheduling, not timer entries), the aux pipe link, the game listener (transport only). |
| Script compiling | core | `CompilerInvoker`: produces the assembly that `DiscoverScripts` scans. |
| Registries | core lookup, script contents | Functions, defs, constants, trigger groups, skills, codecs, deep-copy implementors, loc strings: today's `ForgetAll` list. See [Registries](#registries-lessons-from-the-steam-function-spike). |
| World | shorter than a script load | Things, accounts, the `Globals.Instance` tags, the dynamic parts of `Map`, timer entries, `ObjectSaver` jobs. The orchestrator has no tier for it yet. |
| Connections | per client | `GameState` and packet dispatch. |

**Readiness is not a lifetime.** A started service has loaded its own data; that doesn't make the server
ready for gameplay. Defs bind after every file is read, the world loads after the defs, and `Main` keeps
those steps explicit. Don't start threads in constructors, and don't do I/O in them: `Init` does it.

## Migration order

Each step is its own issue and PR. A migrated system keeps its old static API as a facade over the running
service, so callers change later, one at a time, or never.

1. **The other UO data registries**, one per PR: tiledata with dispid, then chardata, then the map readers.
   `TileData.GenerateMissingDefs` and `CharData.GenerateMissingDefs` need loaded defs, so they stay later
   steps, not part of a reader's `Init`.
2. **The orchestrator in `Main`.** `Init` starts the orchestrator where it now calls the migrated systems'
   static `Init`, with a core root that needs those services; `Exit` disposes it. Every other line stays.
   Each later migration removes one static call and adds one service. Before this, `steamengine.ini` needs
   one writer: `SettingsLoader` and `Globals.LoadIni` both read it and both write a default file on first
   boot.
3. **Configuration, one consumer at a time:** `Globals` keys move into typed settings classes, and the
   `Globals` getters forward to them while callers remain.
4. **Process edges:** the aux link, the listener, the timer worker. They have few dependencies.
5. **Script loading in `Main`:** compiling becomes a core service, `ForgetAll` becomes `UnloadScripts`, and
   a failed recompile (`AwaitingRetry`) maps onto a failed load followed by a retry. At first each registry
   is wrapped the way `MultiDataService` wraps `MultiData`.
6. **Registries made real**, one at a time, starting with functions (the spike below).
7. **World and persistence**, after the world-tier question is decided.
8. **Connection dispatch.**

## Registries: lessons from the steam function spike

The [SteamFunction implementation](../../GameCore/Scripting/SteamFunctions/) runs compiled and LScript
functions as services. Its patterns should carry over to other registries (defs, trigger groups):

- **The lookup is a core service; the scripts fill it.** Core reads the registry and can't depend on a script
  service, so the registry is core. Entries the core itself contributes are registered by the registry and
  survive a script reload; each script service removes exactly the entries it added when it is disposed.
- **Static callers use the published interface.** `FunctionRegistry` owns the name table;
  callers use `Service<IFunctionRegistry>.I.Find(name)`. `ScriptHolder.AllFunctions` forwards to it.
- **Types are found by reflection,** not from a generator-emitted list, because other registries have hand-written
  types (defs, plugins). A core class manager scans the core assemblies; a scripts class manager adds the
  assemblies of one load. The function services construct the holders and register them explicitly; the
  constructors do not touch the registry.
- **Per-load inputs go to `LoadScripts`,** such as the newly compiled assembly. They resolve like the host's
  externals and are not owned.
- **Script file sections go to handler services.** One loader parses each file once and hands every section
  to the `IScriptSectionHandler` of its type, received as a collection dependency. Two handlers of one type
  are a composition error.
- **Resync keeps identity.** Unloading a file only empties its entries; loading them again fills the same
  objects, so anything that holds them sees the new content. All affected files unload before any loads, so
  an entry can move between files.
- **Section and scanned-content errors are logged and skipped.** A duplicate name or a bad section is logged
  with its file and line or compiled type. An explicit `IScriptRegistrar.Register` duplicate throws and fails
  the script load, as do composition errors.
- **Core must not cache reloadable entries in static fields.** Look them up when needed, or keep the name.
- **Kinds that share a name space share one catalog.** Defs, trigger groups, gumps and speech share
  names, so `ScriptCatalog` owns the one table; a kind's catalog (`TriggerGroupCatalog`) forwards its names
  there and adds only the kind's own behaviour, such as naming conventions. Kinds not yet converted keep
  self-registering through the shared catalog, and `ForgetAll` forgets only those.
- **Scanners are separate from catalogs.** The core's compiled entries are made by a core scanner service
  (`CoreCompiledFunctionsRegistrar`, `CoreCompiledTriggerGroupsRegistrar`) next to the generation's scanner, so a
  catalog is only a table and core entries survive a recompile.
- **Behaviour attached by name belongs to the catalog.** A group's `_global`/`_all…` subscription is
  applied and withdrawn with its registration, not in its constructor, so unloading a generation also
  unsubscribes its groups.
- **Code-made scripts register through `IScriptRegistrar`.** A script type that makes its own instances
  implements `IScriptBootstrap.Bootstrap(IScriptRegistrar)`; the generation's `ScriptRegistrar` calls it and
  forwards registrations to their generation-owned registrars, which remove them on unload. It exposes only
  registration methods, never the core catalogs. `ClassManager` calls only a parameterless `Bootstrap()`, the
  older convention being phased out.
- **ClassManager must not also construct a converted kind.** A no-op `RegisterSupplySubclasses` claim per
  converted base type keeps ClassManager from supplying its instances, until every kind is converted.

## Risks and decisions

- **Logical unload is not CLR unload.** `ClassManager.ForgetScripts` filters some discovery lists; `MemberWrapper` caches reflection objects. `DynamicAssemblyResolver` in Common resolves by simple name across loaded assemblies. Move or invalidate these references, including generated wrappers, rather than relying on `CollectGarbage`. `ActivityGrid.ForgetScripts` is an example of explicitly dropping script delegates.
- **A socket surviving does not mean its world binding is safe.** `GameState.BackupLinksToCharacters` saves a UID, not a detached session; `RelinkCharacter` gets the new character/account and clears gump dictionaries. The `-1` case has no character to relink, and pending target delegates are separate fields. Define what a logged-in client at character selection, or a client with a pending target, sees on rebuild. Do not accidentally dispatch into its previous world.
- **Two apparent cycles have smaller cuts.** Persistence need not construct scripts: inject a populated codec/name lookup and supply hooks for that operation. Geometry need not construct `Map`: return multi descriptions; maps place live components later. Similarly, register timer entries before starting dispatch. These splits avoid forcing scripts, maps, timers and persistence into the same change.
- **Decisions to make deliberately:** whether changing the INI during a world reset should still take effect; whether config defaults may come from reloadable scripts (first-run output currently precedes compiling them); whether physical assembly collection is required or logical replacement suffices. Preserve existing behavior until each change has a test and an explicit decision.
