# World events

Step 23 of the living world (#1237, #1284) builds the design's section 6: the world itself starts things. Code is in
`scripts/Basic/LivingWorld/Events/`: `WorldEvents.cs` (the framework), `OrcRaid.cs`, `Caravan.cs` and `events.def`. The
numbers are in `.settings` "Udalosti". Step 24 adds more kinds on the same framework (#1286): the corsairs, the beacons, the troll, fire and fever. Step 25 adds
the festivals by season (#1289).

## How an event starts

The scheduler runs on Globals and ticks every 5 s (`WorldEventTimer`). It starts at a player's login and at a GM's
`.udalost`, and survives a save.

An event starts by itself only when all of these hold:
- `enabled` is on;
- fewer than `maxRunning` (1) events are running;
- at least `gapMinutes` (45) real minutes have passed since the last start;
- each minute after that, a roll of `startChance` (25%) succeeds.

When the roll succeeds, the scheduler picks at random among the kinds whose time it is and the pilot cities they're for.
A city qualifies only if it has no event running and at least one non-GM player stands within `playerRange` (40) tiles of
its centre. The centre is the spawn point of the city's main area, `a_<City>`. If an event finds no room to start
(no route out of the city), the scheduler tries the next choice.

The players near the centre at the start decide the event's size.

**Saved with the world** (#1307, the user's "save everything"): the running events with their NPCs, items, heroes and their
kinds' own state; the cities' outcomes and their history; the realms' experience bonus; the landmarks; the scheduler's clock;
and the criers' news. A restart goes on where the save left off, and the events' clock starts at once when an event is running.
- **How:** each event writes its own state into a `WorldEventRecord` (named ints, doubles, strings, things and numbers) in its
  `SaveTo`, and reads it back in `LoadFrom`. `WorldEventsStore` saves them with the world (`StaticMemberSaver`: a snapshot at
  each save, the restore once everything is loaded, before the timers start).
- **Leftovers:** on the scheduler's first tick after a boot, it deletes any NPC that still carries an event's tag (`_wev_`) while
  no event of that id is running: one whose record couldn't be restored or whose kind is gone. The world and the events come
  from the same save, so everything else comes back together.
- **What a restore mends:** a frozen NPC stays frozen (the NPC AI's freeze is saved), an ambush's bandits go for the merchant
  again, and a thing deleted just before the save counts as a Tick would have counted it: a sick resident lost, a festival's
  animal replaced, a missing troll or beacon ending the event.

## The orc raid (`najezd`)

**Where and when:** the Gondor realm's cities (since #1304 more than the pilots; `.udalost`'s description lists them), at dusk: game hours `raidDuskFrom` to
`raidDuskTo` (17 to 21).

**Start:** a warband comes in from a tile `raidSteps` (24) real walking steps out of the city and makes for the centre:
- size: `raidBase` (3), plus `raidPerPlayer` (2) for each player near, at most `raidMax` (12);
- the first one is a chief (`c_event_raid_chief`), the rest are raiders (`c_event_raider`);
- they're hostile, and attack anyone they meet;
- each raider's home and go point are the centre (leash 6). A go order given up on a blocked street is given again
  while the raider is still far off.

**Won** (every raider dead within `raidMinutes`, 15):
- every player who fought a raider (as experience counts fighters, `LevelingSystem.FindFighters`) gets `raidGold` (300),
  plus `raidKillGold` (50) for each raider they killed;
- they also get `raidExp` (500) experience and `raidFavour` (20) standing in the city (not for the enemy realm);
- the city feasts: prices change by `raidWonPercent` (-5%) for `raidWonMinutes` (60).

**Lost** (time runs out):
- the raiders leave with the harvest;
- prices change by `raidLostPercent` (+15%) for `raidLostMinutes` (a day).

A raid beaten by the city's guards alone still counts as won, with nobody paid.

## The caravan (`karavana`)

**Where and when:** any pilot city, at any hour.

**Start:** a merchant (`c_event_merchant`, named from the city's name list) and `caravanPack` (2) pack horses start
`caravanSteps` (36) walking steps out. The merchant walks the route into the centre a few steps at a time, and the
horses follow him.

**The ambush:** halfway along the route, bandits (`c_event_bandit`) come out on both sides of the road and go for the
merchant:
- their number is `banditBase` (2), plus `banditPerPlayer` (1) for each player near, at most `banditMax` (8);
- they're hostile to anyone;
- the merchant stops and calls for help, and walks on only when they're all dead.

**Arrived** (within 3 tiles of the centre, inside `caravanMinutes`, 15):
- paid: everyone who fought one of the caravan's attackers, and every player within `escortRange` (15) tiles of the
  merchant;
- each gets `caravanGold` (250), `caravanExp` (400) and `caravanFavour` (15) standing;
- prices change by `caravanPercent` (-10%) for `caravanOutcomeMinutes` (120).

**Lost** (the merchant dies, or time runs out): the caravan is gone, with no price change.

## Corsairs at the harbour (`korzari`, #1286)

**Where and when:** Umbar's ships land raiders at Pelargir, Dol Amroth's harbour (city `Dol_Amroth`, area `a_Pelargir`), at
any hour.

**The fight:** it runs as the orc raid does, on the same `Warband` code with its own numbers (`corsair*`):
- a captain (`c_event_corsair_captain`) and corsairs (`c_event_corsair`);
- size: `corsairBase` (4), plus `corsairPerPlayer` (2) for each player near, at most `corsairMax` (14);
- they come from `corsairSteps` (20) walking steps out, and there are `corsairMinutes` (15) to beat them.

**Beaten:** the defenders are paid as in the raid (300, plus 50 a kill, 500 experience, 20 standing), and the harbour stays
open: prices -5% for 60 minutes.

**Not beaten:** the harbour closes, and prices rise `corsairLostPercent` (+20%) for `corsairLostMinutes` (6 hours).

Both outcomes count for all of Dol Amroth's city (Pelargir is one of its areas): prices are kept per city.

## The beacons of Gondor (`majaky`, #1286)

**Where and when:** Minas Tirith, at any hour.

**The chain:** `beaconCount` (5) beacons (`i_event_beacon`, kindling) follow a line from the city's centre towards Edoras's,
one point every `beaconSpacing` (30) tiles. If both cities aren't on one map, the line runs west. Gondor's chat calls for them to be lit.

**Lighting:** a double click within 2 tiles lights a beacon, but only the next one in the chain: the others answer which
must burn first. A lit beacon turns into a campfire, and Gondor's chat counts them. A ghost can't light one. Neither can
anyone of the enemy realm, though a GM can.

**Spots:** a beacon stands on the tile nearest its point on the line that a walker reaches from the beacon before it (from
the centre, for the first) within twice the spacing, and at least half a spacing on. That keeps beacons off ledges, islands
and closed houses, and the chain bends round walls and hills while still heading towards Edoras.

**All lit in time** (`beaconMinutes`, 20):
- every lighter of the city's side gets `beaconGold` (200), `beaconExp` (300) and `beaconFavour` (15);
- every Gondor player gets `beaconBonusPercent` (10%) more of each experience gain for `beaconBonusMinutes` (60). It's
  added in `LevelingSystem.AddExperience` beside boosters and RP rank, as a percentage of the base gain, and only to gains.
  The bonus is saved with the world (#1307);
- a GM can light beacons, but isn't paid. A chain lit by GMs alone gives no bonus.

**Not lit in time:** the beacons go, and the criers say Rohan never heard.

## The troll at the ford (`trol`, #1286)

**Where and when:** the Gondor realm's cities, at night (game hours `trollNightFrom` to `trollNightTo`, 22 to 4).

**The troll:** a strong hostile troll (`c_event_troll`, ~2000 hits) stands on a road `trollSteps` (30) walking steps out of the
city, at least 10 tiles from the centre. When nobody keeps it busy, it walks back to its spot.

**At sunrise:** the first morning after a night, on the game clock. A GM's start in the morning waits for the next sunrise.
- **Still fought:** if players of the city's side fought it lately (as experience counts fighters), it turns into a stone
  troll (`c_event_stone_troll`: invulnerable, frozen, grey). The stone stays as a landmark for `trollStoneMinutes` (4
  hours), or until a restart. The fighters get `trollGold` (400), `trollExp` (800) and `trollFavour` (25).
- **Nobody fought it:** it walks off into the hills, and nobody is paid.

**Killed before dawn:** those who fought it are paid the same, and no stone is left.

**No sunrise in time:** after `trollMinutes` (30) without one (for example, with a long night setting), the troll leaves as if
nobody had fought it. A troll a GM removes ends the event with nothing told.

## Fire in the city (`pozar`, #1286)

**Where and when:** any pilot city, at any hour.

**The fire:** it starts in a house, a marked venue of the city picked at random (on a spot inside it). With no venues marked,
it starts on a spot a few steps from the centre. `fireStart` (3) fires (`i_event_fire`) burn there. Every `fireSpreadSeconds`
(30), one more starts beside a burning one, on a free tile.

**Beating it out:** a double click within 2 tiles, alive, on the same floor (within 15 of height) and in sight, is a blow.
New fires spread from a burning one's own tile, so indoors they stay on its floor. It costs `fireBeatStamina` (5) stamina, and a tired
player can't strike. `fireBeats` (3) blows put a fire out.

**All out in time** (`fireMinutes`, 10):
- every player of the city's side who struck at least `fireBeats` blows (one fire's worth) gets `fireGold` (200), `fireExp`
  (300) and `fireFavour` (15) once, however many more blows;
- each also gains `fireFriendship` (2, on the residents' 0-10 scale) with every resident of the house.

**Lost** (`fireMax`, 12, fires burning at once, at least one more than the start; or time up): the house burns down, and the criers tell of the ruins.

## Fever (`horecka`, #1286)

**Where and when:** any pilot city, at any hour.

**The sick:** `feverCount` (4) of the city's residents fall ill, picked from those with a living body. The criers and the
journal name them, and they cough now and then. They stay the city's residents, not the event's NPCs, so nothing of theirs goes when it ends.

**Curing:** a double click on a sick resident, near enough and in sight, tries to cure them instead of opening their usual
talk. A cure takes one clean bandage (`i_bandage`) and one ginseng root (`i_reag_ginseng`, kingsfoil's stand-in). Without
them, the player is told what's needed and the resident's usual talk opens, so errands with them go on.

**All cured in time** (`feverMinutes`, 30):
- each curer of the city's side gets `feverGold` (100) and `feverExp` (150) per cure, and `feverFavour` (15) standing. In
  Minas Tirith, the Houses of Healing (`mt_healers`) rise as much;
- each cure also gives `feverFriendship` (2) with the one cured, once the fever is beaten;
- a GM can cure, but isn't paid.

**Lost:**
- time up: nobody dies; the criers say the sick get better only slowly;
- a sick resident who dies or is taken away before being cured: the fever isn't beaten, whatever the other cures, and
  nobody is paid.

## Festivals by season (#1289)

Festivals follow the real calendar (UTC dates). The scheduler checks it once a minute: a festival starts in a place of its own
on one of its days, when a player of the city's side stands near the centre and no other event is running there.  A place holds
at most one festival every `festivalGapHours` (20) real hours, whichever festival: Hobitin's harvest and party share days,
but don't both run on one. The time is kept on Globals, so a restart doesn't hold the day's festival again, and a festival
over midnight isn't held twice. If one can't start in a place (no room), the place isn't tried again until then, and the
log says so. No chance roll and no gap
apply, and festivals don't count toward `maxRunning`: a feast doesn't hold up a raid elsewhere. A GM's `.udalost` starts
any festival on any day, and that counts as the day's.

| Festival | Key | Places | Days | Food |
|---|---|---|---|---|
| Slavnost slunovratu (Midsummer) | `slunovrat` | Minas Tirith, Edoras, Dol Amroth, Fornost, Dol | 20-26 June | cake |
| Dozinky (harvest) | `dozinky` | Edoras, Hobitin, Dol, Fornost | 15-30 September | bread |
| Hobiti oslava (the hobbit party) | `oslava` | Hobitin | 20-24 September | cake |
| Svatek Yule | `yule` | Minas Tirith, Edoras, Hobitin, Dol Amroth, Erebor, Dol, Fornost | 20 December - 2 January | ale |
| Den Oka (the day of the Eye) | `den_oka` | Barad-dur, Harad, Umbar, Nurn, Rhun | 20-26 March (my pick) | ham |

**A festival in a city** (`festivalMinutes`, 60):
- **The host:** a host stands by the centre (`c_event_festival_host`, an orc in Mordor's cities), frozen and invulnerable.
  A double click at talk distance gives each player one of the festival's food, once.
- **The game:** catch the runaway animal, a piglet (`c_event_festival_pig`), or in Mordor a rat (`c_event_festival_rat`). It
  starts a few steps from the centre, can't be hurt, and every second its own clock sends it running from the nearest player
  within 3 tiles. A double click right beside it (same floor, in sight) catches it. Only the city's side may catch, though GMs
  can:
  - the catcher of the city's side wins `festivalPrizeGold` (150) and `festivalPrizeExp` (200);
  - another one runs, up to `festivalRounds` (5) in all;
  - an animal a GM takes away is a round with no prize.
- **Prices:** the city's prices are `festivalDiscount` (5%) lower for the festival's minutes. A GM's stop takes the discount
  away with it, so stopping and starting again can't stack it.
- **The end:** every guest (fed, or a catcher) of the city's side gets `festivalExp` (100) and `festivalFavour` (5).

No cosmetics, by the rewards rule.

## Outcomes

**Prices:** an outcome changes the city's prices by a percentage for a while. `Reputation.PriceFor` applies it after the
standing and bath-house discounts, so the vendor dialogs show it. Several outcomes in one city add up, within -50% to
+100%. They expire on the server clock and aren't saved.

**The criers:** every outcome goes to `CityNews`, and the start of an event does too.

**The journal:** the Udalosti tab shows what's happening now (each running event's line) and the latest outcomes.

## GM command

- `.udalost` opens the GMs' dialog (#1315, `D_WorldEvents`): the events under way with their place, line and minutes left, each with *go there* and *stop*, *Zastavit vse*, whether events start by themselves (`.settings` Udalosti), and every kind to start: pick one, then one of its places (a place where something runs already is marked). From the console it lists the running events.
- **What a kind does** (#1335): the info button beside each kind (and *Popis* on its places page) opens its description: where it
  can run (from the kind itself), when it starts by itself, what happens, how it's won or lost and what it pays, in Czech with
  `.settings`' live numbers (`WorldEventKind.Description`). *Zacit...* goes on to its places, *Zpet* back to the overview.
- `.udalost "start <kind> [City]"` (kinds: `najezd`, `karavana`, `korzari`, `majaky`, `trol`, `pozar`, `horecka`, and the
  festivals' keys) starts one now, whatever the hour. Without a city, it starts in the city
  the GM stands in. As with other GM commands, the words go in quotes.
- `.udalost stop` ends the events in the GM's city (all of them outside a city, or with `"stop vse"`), with no
  outcome.

## The engine log (#1601)

Every event writes `Info:` lines to the engine log (console and log file), each after the event's id, so a search for
`najezd/Edoras/12` shows one event's whole story. The lines use only what the code has at hand: nothing is looked up for
the log. An event writes one line per thing it creates or pays, plus its start and end.

| When | Line (after `[udalost <id>] `) |
|---|---|
| it starts | `started by GM <name> (acc <account>)`, `the scheduler`, `the calendar` (or `a script`, the tests' direct starts; `the console` for a start without a character): kind, city, centre, minutes |
| an NPC appears (`WorldEvent.Spawn`, also mid-event: the ambush, a festival's next animal; and the troll's stone) | `spawned <def> "<name>" (uid <n>) at x,y,z,m` |
| an item is placed (`WorldEvent.Place`: beacons, each fire as it spreads) | `placed <def> (uid <n>) at x,y,z,m` |
| fever picks its sick (residents, not created) | `sick: <name> (uid <n>), ...` |
| a festival's host gives food | `gave <def> (uid <n>) to <player>` |
| a reward (`WorldEvents.Reward`) | `reward <player>: <gold> gold, <exp> exp[, +<n> standing in <city>]` |
| a price change (`SetOutcome` with the event) | `prices <+/-n>% for <n> min` |
| the beacons' realm bonus | `experience bonus for Gondor: +<n>% for <n> min` |
| a curer's Houses of Healing standing (fever in Minas Tirith) | `standing <player>: +<n> with mt_healers` |
| the end (`WorldEvent.End`, before the rewards) | `won` or `lost` (a troll a GM removed: `the troll was removed`, then `lost`) |
| a stop (`WorldEvents.Stop`) | `stopped`, `stopped by GM <name> (acc <account>)` or `stopped after an error` |

A GM's start that's refused has no id yet: `GM <name> (acc <account>) couldn't start <kind> in <city>: not a place of it`
(or `already running there or no room`). The lines written while an event begins wait for its start line, so the start
comes first; an event that finds no room logs nothing. What an event removes when it ends isn't listed thing by thing, and
neither is the residents' friendship a fire or a fever gives. Items are logged by def, without a name.

The lines go through the static `Logger.WriteInfo`, as the other GM audit lines do (`.sethome`, `.presun`, kick). The DI
logger prototype (`GameCore/Orchestration`, #1577) is internal to GameCore and forwards to the same call.

## Not done here

- The NPCs' looks and strength are mine. The archive's own bandits (`c_zm_bandita`, ~2000 hits) are a dungeon's.
- The route is a breadth-first walk from the centre, so it can come from any direction, roads or not.
- Outcomes, events and `CityNews` are saved with the world since #1307.
- Nothing has been tried in a real client yet.

## Test

`Tests/Protocol/WorldEventsTests.cs` has four facts, on one server.

**FestivalTests** (#1289):
- **In the client:**
  - on midsummer's day the calendar starts Minas Tirith's festival for the player there;
  - a double click on the host gives the food;
  - a double click beside the piglet catches it.
- **On the server:**
  - food once;
  - the game: a catch from afar refused, a player's prize, a killed animal, the last round;
  - cheaper while it lasts, and the guests' experience at the end;
  - the calendar: its days, Yule over the new year, once a day per place, the next day again, no festival on other days,
    and not holding up the random events;
  - Mordor's day of the Eye: an orc host and a rat, and a Gondor catcher wins nothing.

**CityEventsTests** (#1286):
- **In the client:**
  - three double clicks beat the first fire out;
  - a double click on a sick resident cures them, carrying a bandage and a ginseng.
- **On the server:**
  - the fever: the cure takes both things, an empty pack is refused, every cure is paid, and friendship with the cured
    goes up;
  - the fever not cured in time: the sick stay;
  - the fire at the test tavern: blows from afar and tired blows refused, stamina spent, the fire spreading;
  - the fire put out: paid once, friendship with the house;
  - too many fires.

**OutdoorEventsTests** (#1286):
- **In the client:** a GM starts the beacons. A double click on the second beacon is refused (not its turn), and one on the
  first lights it.
- **On the server:**
  - the chain's spots;
  - out of order refused;
  - the rest lit by a player, who's paid; a GM isn't;
  - the realm's bonus through `AddExperience` (Gondor only);
  - the beacons not lit in time;
  - the corsairs at Pelargir (a captain first, the harbour's centre, the harbour closing);
  - the troll fought until dawn: the stone, the pay, the landmark expiring;
  - the troll left alone;
  - the troll killed.

**RaidsAndCaravansComeAndGo** (#1284) is below. Since #1601 it and the festival fact also check the engine log: the GM's
start with its spawns, rewards, prices, won and lost, the bandits, a scheduler's start, the GM's stop and a refused start;
the calendar's start and the host's food.

`Tests/Protocol/WorldEventsTests.cs` (server side: `scripts/Tests/WorldEventsTests.cs`, account `worldeventtests`).

**In the client:**
1. A GM starts a raid on Edoras with `.udalost`.
2. The journal's Udalosti tab lists it.

**On the server:**
- the kinds' rules and sizes;
- the raid as the GM started it (the chief, no sleeping, home at the centre);
- a raid won (gold per kill, standing, the feast price, the criers);
- a raid lost (the prices through `Reputation.PriceFor`);
- refused starts;
- the caravan: on the road, ambushed, the merchant waits at his waypoint, arrives, escorts paid, the price;
- a caravan lost;
- leftovers deleted after a restart;
- the scheduler: off, on, only a caravan at noon, one event at a time.
