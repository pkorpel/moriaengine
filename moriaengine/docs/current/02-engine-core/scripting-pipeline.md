# Scripting & code generation pipeline

moriaengine content is split across three input roles. Roslyn source generators turn
attributed C# into additional C# code during compilation, whether the build is started
by GameCore at boot or separately.

## The three input types

| Input | Role | Example |
|---|---|---|
| Attributed C# (`.cs`) | **Class templates** - declares a C# class's shape (def-level vs instance-level fields, persistence/copy participation, template wiring) | `scripts/Basic/ItemClasses/Item.cs` |
| `.def` | **Content data** - configures one `*Def` instance's values (an `ItemDef`, `CharacterDef`, etc) | `scripts/converted/item_deed.def` |
| `.scp` | **LScript source** - trigger groups, functions, raw-LScript dialogs; real executable script code, not data | `scripts/Basic/Spawning/spawn.scp` |

A `.def` file's `[ItemDef i_something]` block configures an instance of a class whose shape
the attributed C# template pipeline already generated. It never defines a new class. A
`.scp` file is interpreted LScript, not compiled - see [lscript.md](lscript.md).

## Thing and Plugin templates

`SteamEngine.Generators.ThingAndPluginClasses.Generator` reads template attributes in script
C# and emits the equivalent partial-class glue during build (as Roslyn-generated source in
the compilation, not source-adjacent files). The other generators work the same way - see
[Other attribute-driven generators](#other-attribute-driven-generators).

Template classes are authored directly in C#, for example:

```csharp
[ThingTemplate]
public partial class Item : AbstractItem {
	[SaveableData, CopyableData]
	private int amount = 1;
}

[ThingDefTemplate]
public partial class ItemDef : AbstractItemDef {
	[DefField(typeof(int), DefaultExpression = "1000")]
	private FieldValue difficulty;
}
```

For each `[DefField]`, generated def code initializes the typed `FieldValue` and emits a
typed property wrapper (see
[persistence-and-saving.md](persistence-and-saving.md)), so a `.def` line
`DIFFICULTY = 500` sets `ItemDef.Difficulty` with no per-field parsing code. For
`[SaveableData]` / `[CopyableData]` members, generated code provides save/load/deep-copy
plumbing on the thing/plugin class.

See [Scripting generators](code%20generators/scripting-generators.md)
for the exact generated members and constraints.

### A def value and a thing's own value

A thing reads a value from its def in one of three ways, all in the original engine:

- **The def's value only.** The thing has no field of its own and always asks the def:
  an item's weight is its def's weight per piece times its amount (`Item.Weight`,
  `scripts/Basic/ItemClasses/Item.cs`).
- **Copied when the thing is made.** The thing has its own field, filled from the def at
  creation and changed freely after; a later change to the def doesn't touch things already
  made. `Thing`'s `model` and `color` (`this.model = myDef.Model`, `GameCore/Thing.cs`); the
  model is saved only when it differs from the def's, the colour whenever it isn't 0.
- **Falls back to the def while unset.** The thing's field stays `null` until something sets
  it, and the getter returns the def's value meanwhile: an item's `name` (`AbstractItem.Name`
  returns the def's name, or its plural for a stack, while `name` is null; saved only when it
  differs from the def's).

Pick by whether a later change to the def should reach things already in the world (first
and third) or not (second). `Item`'s Sphere `ATTR` flags (#215/#217) are the second kind:
def-level and instance-level fields both called `attributes`, with the instance copied in
`Item.On_Create`. Sphere's own `ATTR` keyword reaches the def field through a hand-written
`"attr"` alias in `AbstractItemDef.LoadScriptLine`. (The def field was `attributesDefault`
until #1382.)

## Other attribute-driven generators

The generic and other generators also run inside the scripts compilation. Each scans
attributes on script types and adds its output as generated source. Nothing is written to
disk, and there is no separate runtime generation pass or `Generated/` project (#1563).
Older clones can still hold the old generators' output: a gitignored `*.Generated.cs` beside each script, from the
`.ct` templates, which duplicates every generated member, and this pass's dead `Generated/` folder. `build.ps1`
deletes both before building (#1592).
GameCore can still invoke the scripts compilation at boot.

`[SteamFunction]` dispatch is now generated at scripts compile time by the Roslyn source
generator `Tools/SteamEngine.Generators/CompiledScriptHolders/Generator.cs` (see
`docs/current/02-engine-core/code generators/scripting-generators.md`).

Deep-copy implementors are now generated at scripts compile time by
`Tools/SteamEngine.Generators/DeepCopyImplementors/Generator.cs`. See
`docs/current/02-engine-core/code generators/scripting-generators.md`.

Save implementors for `[SaveableClass]` types are now generated at scripts compile time by
`Tools/SteamEngine.Generators/SaveImplementors/Generator.cs`. See
`docs/current/02-engine-core/code generators/scripting-generators.md`.

Compiled trigger groups are now generated at scripts compile time by
`Tools/SteamEngine.Generators/CompiledTriggerGroups/Generator.cs`. See
`docs/current/02-engine-core/code generators/scripting-generators.md`.

Plugin trigger dispatch is now generated at scripts compile time by
`Tools/SteamEngine.Generators/PluginTriggerDispatch/Generator.cs`. See
`docs/current/02-engine-core/code generators/scripting-generators.md`.

The `.info` DataViews are emitted at scripts compile time by
`Tools/SteamEngine.Generators/ViewableClasses/Generator.cs`; see
[The `.info` and `.settings` dialogs](../03-admin-tooling/info-and-settings-dialogs.md).

### One boot

A boot runs, in order (`MainClass.Init`, `CompilerInvoker.CompileScripts`), after the core settings and client data have loaded:

1. the scripts project is compiled if needed, or its last build is reused, then the
   assembly is loaded with every generator's output included;
2. `ClassManager` reflects over it and registers its types;
3. `Main` loads a script generation with script services discovered in the compiled
   assembly and an allowlist of generation services defined in GameCore. It supplies the assembly to
   `ScriptsClassManager`;
4. `CompiledFunctionsRegistrar` and `CompiledTriggerGroupsRegistrar` construct the generation's
   function holders, compiled trigger groups and C# speech and add them to `IFunctionRegistry`
   and `ITriggerGroupCatalog`; `ScriptRegistrar` then calls each `IScriptBootstrap.Bootstrap`.
   `ScriptFilesService`, listed after them, then loads `.def` and `.scp` files through
   `ScriptSectionLoader` before `WorldSaver.Load`.

So a new `[ViewableClass]` member is picked up by the next Scripts compilation, and
compiled functions are owned by the same generation as that assembly.

The core `FunctionRegistry` owns the shared, case-insensitive name table for compiled and
LScript functions. Holders do not register themselves. Every discovered compiled holder must
have a public parameterless constructor: a missing one fails the script generation's load, or
server startup for a core holder. The core service `CoreCompiledFunctionsRegistrar` registers the
core's compiled holders at startup; each generation's function services register their
own holders and remove those same holders on disposal. Static callers look up functions through
`Service<IFunctionRegistry>.I.Find(name)`; `ScriptHolder.AllFunctions` forwards to that registry's `All`.

The core `ScriptCatalog` (`IScriptCatalog`) owns the case-insensitive name table of every
`AbstractScript`: defs, trigger groups, gumps and speech. A script can be registered under more than one
name (a def's altdefname). Callers use `Service<IScriptCatalog>.I`: `Find(name)`, `All`. Two kinds of
entries share the table:

- **Service-owned:** a kind-specific service adds the script with `TryAdd` and removes it with `Remove`.
  Trigger groups and speech are added this way.
- **Self-registered:** kinds without a service of their own call `AbstractScript.Register()`, which registers
  through the catalog's `Register`. `ForgetAll` unregisters these on recompile, through each script's
  own `Unregister`; service-owned entries stay until their service removes them.

Trigger groups (`GameCore/Scripting/TriggerGroups/`) are added through the core `TriggerGroupCatalog`
(`ITriggerGroupCatalog`), which forwards their names to `IScriptCatalog` and applies the naming
conventions as a group is added and removed: `*_global` is added to `Globals`, and `*_allthings`,
`*_allitems` and `*_allaccounts` run for every `Thing`, `AbstractItem` and `AbstractAccount`.
`*_allplayers` and `*_allnpcs` run for every character with an account (`IsPlayer`) and every one without.
`CoreCompiledTriggerGroupsRegistrar` registers the core's compiled groups for the process,
`CompiledTriggerGroupsRegistrar` a generation's compiled groups, and `LScriptTriggerGroupsRegistrar` the
`[typedef]`, `[triggergroup]`, `[events]` and `[event]` sections. Each removes its own groups on
disposal. ClassManager does not construct compiled trigger groups. A def's own triggers form a
`ScriptedTriggerGroup` that the def holds and refills (`ScriptedTriggerGroup.LoadOwned`); it is not
registered by name.

Speech (`GameCore/Scripting/Speech/`) uses the same catalog and compiled scanners. The scanners
construct every `AbstractSpeech` subclass that has a public parameterless constructor.
`LScriptSpeechRegistrar` owns `[Speech]` and `[SpeechDef]` sections; the converted `[SpeechStub]`
sections belong to the scripts' `SpeechStubLoader` (see [NPC speech](../04-gameplay-systems/npc-speech.md)). Text resync
empties and refills the same object; a deleted section stays registered but empty. Each service
withdraws its registrations when disposed. `AbstractSpeech.GetByDefname` remains a typed lookup
through `IScriptCatalog`.

A speech with one instance should declare a public parameterless constructor that passes its name to
the base class; it can keep a reference to itself in a static field set by that constructor. A script
type that constructs several named instances of one class implements `IScriptBootstrap` (`GameCore/Scripting/ScriptRegistrar.cs`). Its
`static void Bootstrap(IScriptRegistrar registrar)` registers them through the registrar's methods
(`Register`), never by self-registering through `AbstractScript.Register()`. `ScriptRegistrar`, a generation service started
after the compiled scanners and before the script files, calls it once on each script type that
implements the interface itself (not on subclasses that only inherit it). It forwards trigger groups to
`ICompiledTriggerGroupsRegistrar`, which owns their registrations alongside scanned groups and removes
them when the generation unloads; a taken name throws and fails the load.
The script-facing registrar exposes only these methods, not the core catalogs. A speech
should use one of the two conventions, not both, or it is registered twice.
`ClassManager` calls a public static parameterless `Bootstrap()` when it loads an assembly;
that older convention is being phased out in favour of `IScriptBootstrap`.

On recompile, `Main` saves the world and clears the old world and its timers, unloads
the current generation, then clears the static script registries and the self-registered scripts
(`IScriptCatalog.ForgetAll`). It compiles and loads
the replacement generation before loading its script files and the saved world. A failed
generation load disposes its partially initialized services. A failed compile or generation
load during recompile pauses the server for retry, which uses the same teardown and load path.
The host disposes the generation before core services at shutdown. `Main` does not
call into generation-owned services; the orchestrator owns their lifecycle. Any
compiled functions and trigger groups registered by the core services live across generation changes.

Boot can write a sound report and stub files for missing defs. It starts the listener and
registers the resx localization bridge. Recompile clears pending object-load jobs, re-adds global
trigger groups before world load and relinks connected characters afterward.

`ScriptFilesService` owns one generation's `.scp`/`.def` inventory and coordinates full
load and resync. It depends on `ScriptSectionLoader`, which parses each file and dispatches
sections through an immutable route table. `LegacyScriptSectionHandler` keeps the existing
built-in sections and `ScriptLoader.RegisterScriptType` registrations behind that table; the
registrations are frozen after class initialization. Full load and resync keep their separate
finalization hooks. The orchestrator injects these services by their interfaces.
The orchestrator publishes `ScriptFilesService` and `ScriptSectionLoader` on `Service<T>` as
`IScriptFilesService` and `IScriptSectionLoader`, for the static callers (`Main`'s resync and
the static-region recovery).

What owns what during a resync:

| What | Owner |
|---|---|
| Which files exist, and the stamp each had when it was loaded | `ScriptFilesService` (its `ScriptFileCollection`) |
| Section type to handler, and whether a body is parsed as code | `ScriptSectionLoader` |
| What each file loaded | each section handler |
| The identity of a function, def, trigger group or speech across a resync | its registry or service (`FunctionRegistry`, `LScriptTriggerGroupsRegistrar`, `LScriptSpeechRegistrar`, the def and constant tables) |
| Choosing a C# recompile or a text resync, and pausing the game | `Main` |

`Globals.Resync` (the `.resync` command, and once at boot after `@startup`) recompiles when a
C# source changed. Otherwise `MainClass.ResyncScriptFiles` asks `ScriptFilesService` to
prepare a resync: the file catalog reports added, changed and deleted paths without changing
anything, and the changed files are read while the old contents stay loaded. When something
can be applied, `Main` sets the startup run level, which also stops the game clock, and
broadcasts the pause. Applying unloads the complete affected path set, loads the readable
replacements, commits their stamps and finalizes once. The `.resync` command holds `globalLock`,
so nothing else runs meanwhile; the boot call doesn't take it, and runs before the timers start
dispatching. A failed read logs a warning and keeps the previous content
and stamp for another resync; unchanged paths are left loaded. Applying sections is serial.
Startup parses files through an ordered parallel pipeline while applying their sections
serially. `CompilerInvoker` uses the same catalog class for C# source change
detection.

`LScriptFunctionsRegistrar` owns `[function]` sections. A function holder keeps its identity
when its file is edited or the function moves to another file. Deleting the function leaves
its holder registered but unloaded until it is reintroduced or the generation is disposed;
the service removes only its own holders on disposal.

Failed-world-load region recovery uses `ScriptSectionLoader` directly to reparse only the
recorded region section types; it does not change file stamps or load unrelated sections.

## Reusing the last build

Since #1358 a boot doesn't compile the scripts when they haven't changed:

- **A fingerprint of the project's inputs.**
  - `BuildFingerprint.Of` hashes the content of every `.cs`, `.resx`, `.csproj`, `.props` and `.targets` file below the project. The top-level `bin/` and `obj/` folders and hidden folders are left out, as the SDK's default globs do.
  - It also hashes any `Directory.Build.*` files above the project, the `SteamEngine.*.dll` files the running GameCore was started from, the build type and the assembly number.
  - And the .NET runtime GameCore runs on (`RuntimeInformation.FrameworkDescription`, since #1551), so a runtime update builds again instead of loading what was built for the previous one.
  - `MsBuildLauncher.Compile` keeps it in `obj/<Configuration>/moria-build-stamp.<number>.txt`, next to the output's path, length and write time. While the stamp still matches, the output is loaded and `dotnet` doesn't run. That saves about 3 s per project even when MSBuild would find the project up to date.
  - A failed build deletes the stamp. An output rebuilt by anything else (an IDE, a plain `dotnet build`) no longer matches the stamp. A stamp pointing outside its project (a tree copied with its `obj/`) doesn't count. An in-game recompile has a new assembly number, so it always builds.
  - An input that can't be read, or a stamp that can't be written, only means a normal build.
  - The boot log says which happened: "Reused compiled C# scripts, no source changed." or "Done compiling C# scripts."

Measured on the test servers before the separate generated project was removed: a boot with
nothing changed reached ready in 11 s. A boot that compiled both projects took 27 s. With only
the first part (MSBuild finding both projects up to date), it took 15 s.

## Building outside a boot

A plain `dotnet build` of the solution (an IDE, the test scripts, the pre-push hook) runs every
generator, so it needs no boot. `build.ps1` boots GameCore once afterwards only when
`steamengine.ini` is missing: that first boot writes the default ini and exits.
