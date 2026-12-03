# Design decisions log

Durable "why it works this way" reasoning distilled from session history (the old
session log, archived as `docs/history/claude-md-log.md`), organized by system rather than
chronologically. New decisions are recorded here directly (and on their issues). When a decision
here is superseded by later work, update this page in the same change (see the repo-root
`AGENTS.md`) rather than leaving two conflicting "why" stories.

## Item decay: per-item timers over a periodic sweep

**Decision**: the decay system schedules one `BoundTimer` per eligible item/corpse
(`ItemDecaySystem.ScheduleOrCancel`), rather than a single recurring sweep scanning every
`Thing` each tick.

**Why**: explicit user request, specifically citing engine performance as a first-class
goal ("we are aiming for full performant game, not just alfa/beta testing") - a sweep's
cost scales with total world item count every tick regardless of how many items are
actually decaying; the per-item approach costs nothing beyond the currently-eligible
count. It also happened to simplify persistence - a scheduled `BoundTimer` is "just a
tag" (see [Tags & timers](../02-engine-core/tags-and-timers.md)) and needs zero special
save/load code, whereas the original sweep design would have needed its own explicit
save-time bookkeeping to track "how long has this item already been sitting here."

See [Item decay](../04-gameplay-systems/item-decay.md).

## Non-corpse item decay defaults ON, not off (#371, supersedes the original #219 policy)

**Decision**: a non-corpse item loose on the ground is decay-eligible by default -
`attr_decay` no longer gates anything in `ItemDecaySystem.GetDecayMinutesIfEligible`.
Exempt: `attr_questitem`, `attr_lockeddown`, `attr_secure`, and a `Flag_NoDecay` region.

**Why**: the original #219 pass deliberately chose decay-OFF-by-default, matching this
engine's general "incomplete config defaults permissive" convention - but real
gameplay testing showed this meant nothing dropped by a player, and no non-corpse loot,
ever decayed at all, since nothing anywhere ever sets `attr_decay`. Real Sphere's own
model is the opposite: a global `DECAYTIMER` ini setting decays virtually everything
loose by default, and `attr_decay` is only ever used by authored content as a
forcing/override flag on specific items, never as the master on/off switch. User
explicitly confirmed flipping to match that real default. `attr_lockeddown`/
`attr_secure` were added as new exemptions alongside the flip (not present in #219) -
without them, a player's intentionally-secured house belongings sitting loose on a
house floor (not in a container) would have started vanishing the moment this shipped,
which would have been a severe regression, not the intended behavior.

See [Item decay](../04-gameplay-systems/item-decay.md).

## Three separate decay rates, not one generic interval

**Decision**: `DecaySettings` has `playerCorpseDecayMinutes`/`npcCorpseDecayMinutes`/
`itemDecayMinutes` as three independent GM-tunable values, not one shared interval.

**Why**: explicit user request - "a player's corpse, an NPC's corpse, and a loose
attr_decay item are three different real-world defaults," not variations on one concept.

## GM-togglable flags get a dedicated dialog, not reflection-surfaced booleans

**Decision**: when a feature needs many independent GM-toggle flags (the 21 ATTR flags),
build a dedicated checkbox dialog (`D_AttrList`, modeled on `D_TagList`/`D_PluginList`),
not individual boolean properties auto-surfaced through the generic `.info` reflection
view.

**Why**: the first draft of the ATTR flags system did exactly the opposite (22 scattered
boolean properties), and the user's explicit correction established this as a standing
preference: "I like the idea of having entire separate dialog (just as we have timers,
plugins, tags) with all the possible attributes and checkbox next to them." Apply this
preference by default for any future "many togglable things" GM tooling need, unless
told otherwise. See
[Item ATTR flags](../04-gameplay-systems/item-attr-flags.md#d_attrlist---the-dedicated-gm-dialog).

## Realm-based notoriety: a clean override, not Erebor's own hack

**Decision**: `Notoriety.GetHighlightColor` consults `Character.Realm` directly
(Gondor->blue, Mordor->red), layered *under* the existing murderer/criminal escalation.

**Why**: the reference Sphere implementation (Erebor) achieves the same visual effect by
giving every Mordor character a starting `kills=30000` to artificially trip the murder-
counter threshold - a hack that would have corrupted this engine's own, separate murder-
tracking mechanic. The user's explicit decision was a real, additive `Realm` check
instead, confirmed during the Races design pass (#161 decision #3). **General lesson**:
a faithful Sphere-behavior port is not always the same thing as a faithful Sphere-*code*
port - prefer the clean mechanism when the reference implementation's own approach would
collide with something this engine does differently.

## Race has zero mechanical effect; profession is where stats/skills attach

**Decision**: a character's `Race` never affects stats, skill caps, or any other
mechanical value. All of that comes from `Profession` alone.

**Why**: explicit, repeated user decision (#161 decision #2) - the original Sphere
source's own point-buy stats dialog never references race at all, only the chosen
profession's range; the wiki's prose vaguely gestures at racial traits that don't
actually exist anywhere in the executable source. Confirmed again, independently, for
profession/race *selection* order (profession is chosen before race in the creation
flow) and for weapon/armor restrictions (profession-gated, never race-gated).

## Abilities/talent-trees deliberately untouched by Professions and Races

**Decision**: neither the Professions pass (#134) nor the Races pass (#161) touches
ability/talent-tree content at all, including not finishing Mage's/Thief's existing
half-built trees.

**Why**: explicit, repeated user instruction across both passes - a possible future
ability-tree *redesign* is under consideration, and the user didn't want new work built
on top of the current half-done shape in the meantime. See
[Abilities & talents](../04-gameplay-systems/abilities-and-talents.md).

## Death's experience loss: user's own design, deliberately diverging from Erebor

**Decision**: on death, a player's experience-loss percentage and the killer's
cut-of-the-loss percentage are both independent, GM-tunable settings (default 100%/10%),
rather than Erebor's actual ~5%-capped-loss mechanic.

**Why**: explicit user design choice during the Leveling system's design pass (#125) -
at the chosen defaults, a dying player loses everything and the killer gets 10% of what
was lost, intentionally simpler and harsher than the reference shard's own mechanic.

## House lockdown: two separate restriction strengths, matching real UO

**Decision**: `attr_lockeddown` restricts movement only; `attr_secure` restricts
movement *and* restricts who can take items out of the container (if it is one).

**Why**: matches real UO's own distinction between the two mechanics - a friend can use
a house and see what's inside a secure container, but only the owner/co-owners can move
either kind of protected item, and only owner/co-owners/friends (not arbitrary visitors)
can take something out of a secure container. See
[House lockdown & security](../04-gameplay-systems/house-lockdown.md).

## `attr_opened` deliberately not implemented

**Decision**: closed not-planned after investigation, rather than built.

**Why**: `Door.IsOpen` is already fully derived from the door's own `Model` value with no
separate stored state - adding a parallel flag would either duplicate working logic for
no benefit, or create a mirror value that could drift out of sync with the real state.
**General lesson, worth reapplying**: when a reference spec's flag would duplicate state
this engine already derives correctly and cheaply, the flag is a liability, not free
compatibility - `attr_norepair` (no repair system exists to attach to) is the same
pattern from a different angle. See
[Doors](../04-gameplay-systems/doors.md#attr_opened---investigated-closed-not-planned-225).

## Localization: direct `Language`-keyed lookup, not `ResourceManager`+`CultureInfo`

**Decision**: `GameTextResources` looks up two plain embedded resx resources directly by
the `Language` enum, not via `ResourceManager.GetString(key, CultureInfo)` with
culture-named satellite resx files.

**Why**: this sandbox's `dotnet` CLI needs `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1` to
run at all (no ICU), which made MSBuild's culture-splitting behavior for
`*.cs-CZ.resx`-named files unreliable to validate locally - and there was never a real
need for `CultureInfo`'s general multi-culture machinery anyway, since this server has
exactly two known languages. See [Localization](../05-localization.md).

## Issue-driven workflow: raise first, comment while working, close with the PR

**Decision**: every bug or feature gets a GitHub issue filed *before* work starts, with
comments posted as findings/decisions land during the work, closed only at the end
referencing the shipping PR.

**Why**: explicit standing user instruction - issues should capture the *reasoning trail*
as it happens, not just a terse "found and fixed" summary after the fact. This is also
why so much of this very design-decisions log exists: the reasoning was already being
captured in issue comments and the session log, this page just consolidates it into a
reference someone can read without archaeology through dozens of closed issues.

## PRs are squash-merged onto `main` (#1580, reverses #1569)

**Decision**: pull requests are squash-merged (`gh pr merge --squash`): each PR becomes one commit on
`main`, its subject the PR title (`area: what changed (#n)`) with ` (#<PR>)` appended.

**Why**: the maintainer's choice. On 2026-11-26 #1569 switched to merge commits, so that every branch commit
reached `main`; the same day the maintainer went back to squash (#1580). #1567, #1568 and #1571 (like most PRs
before November) landed as merge commits and stay that way, so `main` history mixes squash, rebase and
merge commits.

## .NET 10, one target-framework property, SDK pinned (#1551)

**Decision**: every project targets .NET 10 (`net10.0`, RemoteConsole `net10.0-windows`), set once as
`SteamEngineTargetFramework` in `moriaengine/Directory.Build.props`. `global.json` pins SDK 10.0.1xx or a later 10.0
band (`rollForward: latestFeature`). The code compiles as C# 14, the language .NET 10 defaults to, without a
`LangVersion` pin. The source generators stay on `netstandard2.0` with Roslyn 4.11, so any compiler from VS
2022 17.11 or SDK 8.0.4xx onwards can load them.

**Why**: .NET 8 support ended on 10 November 2026, and .NET 10 is the LTS supported until November 2028.
.NET 9 was skipped because its support ends at the same time as 8's. Nothing had chosen 8 over a newer version:
the port began on 8 because that was the SDK installed (PR #1). One property means the next upgrade changes
one line, and the paths derived from it (`build.ps1`, `scripts/run-local.sh`, the protocol tests' fixture)
follow. Without `global.json`, whatever SDK was newest on a machine built the solution, and also built the
scripts at every boot. The upgrade was done in one PR at the maintainer's request.

## Erebor's broken brace values are converted to what they meant (#1587, for the maintainer to confirm)

**Decision** (mine, made in #1587; the maintainer can still ask for Erebor's real outcome): three archive values
that never worked on Erebor are written as what their authors meant.
- **`COLOR=08000|RAND{COLOR_DYE_HIGH}`** (seven ratman defs) becomes `08000|{0, (COLOR_DYE_HIGH - 1)}`, a random
  dye colour as Sphere's `RAND(x)` gives. Like every random def value here, it's rolled once per def per boot for
  now (#1590).
- **`{ i_sash 1 }`, `{ i_cape 1 }`, `{ i_spellbook 1 }`** (`random_belts`, `random_cloaks`, `random_spellbooks`)
  become the item.
- **`color_npc_saur_hat`** gets its missing opening brace (erebor-sphere-archive PR #8), so its whole weighted list
  of colour ranges counts.

**Why**:
- **What Erebor really did:**
  - Sphere's `RAND` needs parentheses, so `RAND{...}` was an undefined name worth 0, and every ratman's shirt was
    `08000`.
  - A two-entry list is always a range in Sphere, so `{i_sash 1}` ran from i_sash's resource id to 1 and gave nothing
    useful.
  - The saur hat value lacked its opening brace, unlike its two sibling lines, so Sphere read only `{051a 051d}`.
- **Here,** LScript couldn't read any of them:
  - the ratmen and saur-hat NPCs failed to be created;
  - the three constants threw wherever a template or loot line rolled them.
- **The intent is clear in each:** the `// shirt color` comment, the shape of a weighted list, and the sibling lines.

This is fixing clear Erebor bugs (`erebor-port.md`), not mirroring. Mirroring would write `08000`, drop the three
lists, and keep only the first saur hat range.

**janslav's review of #1591 (2026-11-30) added:**
- A constant read while it resolves throws, naming it, rather than giving its own text ("escape it like a normal
  person"). The converter writes Erebor's `br <br>` and `CENTER <CENTER>` as escaped text, `br "\<br\>"`.
- The converter writes every brace list in one form. janslav suggested `{defA x, defB y}`, but LScript reads
  `name value` as an assignment (#763), so the form is commas between all entries: `{defA, x, defB, y}`.
- Whether random def values should exist at all is open on #1590 (janslav suggests looking at other ways to set NPCs
  up, such as Sphere's `@Create`); the rest of #1591's docs on random values wait for that.

## Trigger convention and rework (#1558)

**Decision** (pkorpel and janslav on #1558, 2026-11-26): the AI-era triggers were reworked to janslav's
architecture page, core chains first as the template for the scripted ones, and every trigger is named by its
semantic type: `@denyX` (deny args, every participant, default check in `On_DenyX`, handlers only decide), `@X`
(cancellable implementation, or a plain notification when nothing can be cancelled), `@afterX` (notification after a
cancellable `@X`). The convention is in `trigger-system-architecture.md` section 9; the old names and Sphere's are in
`trigger-catalog.md` section 5.

- **D1, renames:** pkorpel chose renaming over keeping names, so the convention is visible in the keys (`@hitTry` →
  `@denySwing`, `@beforeSwing` → `@swing`, `@stepTaken` → `@step`, `@denyMove` → `@denyStep`, ...). The differences
  from Sphere's and Erebor's names are listed rather than avoided.
- **D2, D3, combat:** `@swingLanding` merged into `@hit`/`@getHit` after the dodge; the attacker's `@hit` also comes on a
  dodged blow (`Dodged`), the defender's `@getHit` only on a landed one, as Erebor's `@AfterSwing`/`@AfterGetSwing`.
  `@afterHit` merged into `@afterSwing`, whose handlers check `!Dodged`. The hard-coded damage refusals became
  `@denyDamage`.
- **D7:** `@hitTry` became `@denySwing`, raised for every attacker; a deny is Sphere's "retry in a second".
- **D4, death:** `@denyDeath` has deny args, and a refused death is defined: alive at 1 hit point (or what a handler
  set), and the blow counts only the hits really taken. The hypnosis plugins only refuse and act on their own timer.
- **D6, movement:** `@denyStep` (holds, then `On_DenyStep`: terrain in core, stamina and collision in scripts), region
  `@denyExit`/`@denyEnter`, the move, then `@step` as a notification. Region `@enter`/`@exit` are notifications.
- **D5, spells:** the casting rules became `Character.On_DenySpellCast`, after the `@denySpellCast` handlers.
  `@monsterSpellPower` and `@beforeGetEffect` stayed separate stages instead of the planned merges: the first is a term
  of the multiplier needed before there is a power, and merging the second into `@spellEffect` would re-run the
  caster's `@causeSpellEffect` on a reflected spell.
- **D8, doors:** no door triggers. A `Door : Item` class (assigned by the converter to `t_door*` defs) asks for its key in
  `Door.On_DenyDClick` and swings in `Door.On_DClick`; quests are `@denyDClick` handlers. Door code is never on `Item`
  (janslav). The client's OpenDoor macro runs the dclick chain with only the reach test skipped, although 0.99z8's
  bypassed `@UserDClick` (`Use_Item(false)`): janslav called skipping denies dangerous, and native doors behave the
  same. A locked door refuses closing as well as opening, as Sphere's native `Use_Item`; Erebor's "closing is never
  refused" came from its custom door types.
- **Q1, hunger:** a starving player takes Erebor's 10 hits **and the attempt fails**: pkorpel's deliberate change from
  Erebor's `hungryhurts`, which only hurt. `@spellCastTry` is gone. Hunger is one handler on the skill chain's attempt,
  `HungerPlugin` on `@skillStart` and a swing's `@skillStroke` (janslav's suggestion, pkorpel's call). The review found the
  chain's attempt fires before checks Erebor ran first; a review fix moved hunger back to per-skill calls, and pkorpel put
  it back on the chain, with each case handled there: a swing is charged only when `WeaponSkillDef.IsSwingAttempt` (target
  there, in sight, in reach, standing still), and retried a weapon delay later, once a swing as Erebor's; a cast only past
  Sphere's sight, mana and reagents (`MagerySkillDef.PassesOwnChecks`), before the casting rules; gathering's wait, saddle
  and dark moved before the start (`Gathering.Prepare`); a craft-menu order once, at its first item, with its light check
  moved after (`CraftingProcessPlugin.BeginOrder`); cooking on a fire is no order. Lockpicking isn't a skill start, so a
  lockpick try asks `PlayerHunger` itself: the one exception.
- **Q2:** the spell slayers keep their own step (`@beforeDoEffect`) before `@causeSpellEffect`, so plugin order can't
  change the result.
- **Q3, GMs:** a GM never receives hostile skill, spell or ability effects: one predicate,
  `Character.IsImmuneToHostileEffects`, asked where those effects come through, so holding plugins need no GM checks.
  `.freeze` is a GM tool and still holds GMs. A GM's "allow all" otherwise lives in the script `On_DenyX` overrides.
  The GM flag itself is #1582.
- **After review:** a swing at a GM ends (no retry every second) and NPC AI doesn't pick a GM, as Sphere's NPCs give up on
  an invulnerable target; a GM drops things on the ground anywhere (`Character.On_DenyPutItemOnGround`), which #1579's
  reach check would otherwise have taken away. The OpenDoor and potion macros are whole double clicks, so like any item
  use they end the presser's cast (Sphere's item use does for macro clicks too) and break their own paralysis (a real
  click already did).
- **`SkipReachChecks`:** Telekinesis, the OpenDoor macro and the potion macro run the whole dclick deny chain with only
  the reach test skipped (janslav asked for a name that says what it does).
- **janslav's review (2026-11-30) changed these:**
  - allowing and cancelling is force-allow in every deny chain: the holds set a refusing `Result` instead of a bare
    cancel ("we're not switching allow to deny, fix the scripts");
  - the terrain check works out the destination in `Trigger_DenyStep` for everyone before the deny chain, as in the
    original engine, so every handler sees the destination and nobody walks off the map;
  - the OpenDoor macro is a normal double click with the reach test (a normal player action keeps normal
    constraints); Telekinesis keeps `SkipReachChecks`, as Sphere's spell has no touch test. The potion macro keeps it
    until a character's own backpack counts as open (#1653; Sphere's touch test doesn't need an opened pack);
  - a locked door's key check is the `t_door_locked` type's `@denyDClick`; lock uids and keys moved off `Item` to `Locks`;
  - GM immunity compares plevels: a GM of the same or a higher plevel can affect another GM;
  - `.freeze` is a trigger group (`E_GmFreeze`), and a summoned creature carries `E_SummonedCreature`, whose `@dispell`
    deletes it, so a plain character's dispel does nothing.
- **janslav's second round (2026-12-02)** changed no code; his answers became issues: secure trade after it starts
  (#1652), the own backpack counting as open (#1653), house locks and the doorstep (#1654), a step deny on the
  destination's items for the dragon's cage (#1655), when the notifications fire (#1656, the `@pickingUp` timing and the
  ship's region check), `t_door_open` (#1657), flags through counters (#1658).

**Why**: the triggers added after the original engine had been placed ad hoc, often without a `Trigger_X`/`On_X`, with
deny names but no deny shape, and with duplicates. janslav reviews core and wanted one convention, proven on the core
chains, that scripters can read from the key. The region deny walks stopping at the first region (#1579) were fixed in
the same PR.

## Emotes: natural sentences between stars, no "You see" wrapper (#1604)

**Decision**: the caller writes the emote's whole sentence, the name included, in natural language: `Ork lets out a
war cry`, `Elvira looks spellbound`, `Pepa is eating some bread`. `Thing.Emote` adds the stars around it (`Thing.Starred`; a
text already between stars stays as it is). It never builds Sphere's `You see <name> <text>` / `You <text>` around a
phrase. A text may still say "You see" when it is written that way on purpose: the attack emote keeps Sphere's
`You see <attacker> attacking <target>` (the maintainer's choice). This holds for both `Emote(text)` (one text for everyone in range) and the multi-audience
`Emote(others, self, target, forTarget, color, crowdLimit)` (one sentence per audience). `ClilocEmote` stays without
added stars: the client shows a cliloc as its own localisation file words it. A busy-place limit is a per-call number
(`crowdLimit`), not a fixed rule.

**Why**: the maintainer's call (2026-11-30). Sphere 0.99z8's `CObjBase::Emote` glues `*You see <name> ` in front of a
phrase, so Erebor's texts were written as fragments and read awkwardly ("*You see Ork is hiding*", "*You see Orc s skin
becomes harder.*"). Sphere's own attack emote already bypasses that wrapper with whole texts. Natural sentences read
better and leave the wording to each text. Erebor's look is deliberately not mirrored here. The stars are what makes an
emote look like one, so they come from the function, the same for every emote. Sphere's crowd checks are per call site
with their own numbers (attack 7, alchemy 5), which the parameter mirrors.

## Emote texts: one collection, English for now, tense by kind (#1608)

**Decision**: every emote's text is in `EmoteLoc` (`scripts/Basic/Emotes/EmoteLoc.cs`), except kick's (`loc_kick`, read by
LScript), the attack emote's (`AttackEmoteLoc`) and the shapeshifters' GM-tunable `morphEmote`: a whole sentence with the doer
as `{0}` (other names as `{1}`). Present continuous for what goes on (`{0} is hiding`, `{0} is eating some {1}`), simple present for
an instant event (`{0} wakes up`, `{0} teleports`, `{0} throws a lava bomb`). `Hic!` stays as it was. Both resx files carry
the English text for now; Czech is #1609. A message about one player is told apart where the code knows the player:
that player gets "you" (`{0} is ignoring you`), the onlookers the name. A feeling in the second person ("You feel a strange
pain", the shaman's voodoo) goes to the one who feels it alone: our fix of an Erebor quirk, where Sphere's wrapper showed
the onlookers "*You see Pepa Citis podivnou bolest*".

**Why**: the maintainer's calls (2026-11-30), apart from the voodoo fix. The old texts were fragments for Sphere's wrapper, partly Czech and partly
English, hard-coded in many files. One collection makes the later Czech pass one file. The tense rule follows how an
onlooker sees it: something going on, or something that just happened.
