# P1157 + P1158 — The Crystal Parasite race: a core you can build, a fighter you can fly

**Date:** 2026-12-23 · **Base:** `db8f49e44` · Nothing is committed.

A server can now run a game with a new race, the Crystal Parasite. Its fighter can be bought, launched, fired, docked, lost and
bought again, on either side. It is off by default. **No person has played it yet**, and its look and balance are not final.

## What a player gets

- **A new race in the picker**, "Crystal Parasite". Its bases, pod, miners and research are borrowed from Dreghklar for now.
- **One new ship from the first minute, the Crystal Fighter.** It is free and carries two Crystal Lances: red energy guns that use no
  ammunition. No other race can buy the ship or the gun.
- **What the Lance is good at:** big ships and shields. It is weak against fighters and does nothing to normal bases.
- **It does not infect anyone yet.** That is P1166.
- **It looks like an existing ship.** The hull is a copy of the stock Belters fighter and the shot is a stock Disruptor bolt,
  until our own art is ready. The build prints `PLACEHOLDER ART` for both.

Normal games do not change: they still load `PCore001.igc`, which is never written to.

### Try it

```
tools/build-crystal-core.sh --overlay            # makes .scratch/crystal-art from your own artwork
ALLEGIANCE_ARTWORK_PATH=$PWD/.scratch/crystal-art   # for the server and for every client
server option: --staticcore PCrys001.igc         # and civ 150 for one side
```

Every client needs the same built core in its artwork folder. The file is not in the repository because it contains original game data.

### Pictures

Taken from the real client window (software GL), playing on the built core. I looked at them in both HUD styles.

| | 1920x1080 | 1024x768 |
| --- | --- | --- |
| Loadout | [Classic](docs/reports/P1157_assets/loadout_classic_1920x1080.jpg) | [Classic](docs/reports/P1157_assets/loadout_classic_1024x768.jpg), [Modern](docs/reports/P1157_assets/loadout_modern_1024x768.jpg) |
| Cockpit, firing | [Modern](docs/reports/P1157_assets/cockpit_modern_1920x1080.jpg) | [Classic](docs/reports/P1157_assets/cockpit_classic_1024x768.jpg), [Modern](docs/reports/P1157_assets/cockpit_modern_1024x768.jpg) |
| Chase, firing | [Classic](docs/reports/P1157_assets/chase_classic_1920x1080.jpg), [Modern](docs/reports/P1157_assets/chase_modern_1920x1080.jpg) | [Classic](docs/reports/P1157_assets/chase_classic_1024x768.jpg), [Modern](docs/reports/P1157_assets/chase_modern_1024x768.jpg) |

The weapon and cargo lines overlap SYSTEMS and the map at 1024x768 in Classic. `FIRST_FLIGHT_MA008.md` reported the same overlap
at 800x480 with stock ships.

## Two problems the pictures showed

1. **Fixed: the client drew the new ship as a plain diamond.** The shop already followed the mission's core, but the tables that
   drawing, HUD and radar use were filled once, at startup, from `PCore001.igc`. They now follow the mission's core
   (`UseCatalogHulls` in `src/Allegiance.ClientCore.Game/Game1.Orders.cs`). This is the only change to game code. With the stock
   core the tables hold the same rows as before. Any later core with new hulls needs this too.
2. **Fixed at merge: "NOT READY" beside the guns.** Every gun showed it, stock ones too, and fired anyway. `Game1.HudInfo.cs` waited for a
   mounted value of 255, but full is native's 240 (`Allegiance/src/_Utility/Utility.h:1311-1327`). The pictures are from before the fix.

## Reserved ids

| Kind | Reserved | Used now |
| --- | --- | --- |
| Civilization | 150–159 | 150 Crystal Parasite |
| Part | 1010–1049 | 1010 Crystal Lance |
| Projectile | 1010–1049 | 1010 Lance shot |
| Hull | 1500–1549 | 1500 Crystal Fighter |
| Tech bit | 396–399 | 399 "grown by the crystal"; 396–398 are free for the cure and later tiers |

No stock record uses these ids or bits. A civilization id must stay below 300 or the native picker hides it
(`Allegiance/src/WinTrek/teamscreen.cpp:2667`).

## How the builder works

`tools/build-crystal-core.sh` runs the new `core2txt Expand` command: it exports the stock core to text, adds the rows in
`expansions/crystal/rows/`, and compiles `PCrys001.igc`. The repository holds only our own values. A row can say "copy the rest from
stock hull 515", and that part is read from the player's own core at build time.

It lists every problem at once and writes nothing if there is one. It refuses:

- duplicate ids, and ids outside the reserved ranges;
- references to a projectile, part, hull, station or tech bit that does not exist;
- a race without exactly one `GlobalAttributes` row with the same id **and** name. Native leaves the attributes unset in that case
  (`Allegiance/src/Igc/missionigc.cpp:2248-2301`);
- values the core would cut or misread, a wrong stock file, and art names that are neither stock nor marked as stand-ins.

Native stamps each build with the clock, so two builds never match. Ours takes the version from the content.

## Choices I made

1. **Hull 515 is the Belters fighter, not Dreghklar's.** The task says `fig30` is Dreghklar; the core says Belters (civ 101). I kept
   the lab's choice and its numbers: 600 hull points and no shield, where a normal starting fighter has 300 and a small shield.
2. **The fighter is a new hull.** The lab changed the stock fighter itself; stock hull 515 is untouched here.
3. **The race gate is one tech bit** that only civ 150 starts with. Native's buy rule does the rest
   (`Allegiance/src/Igc/stationIGC.h:383-391`). The lab forgot the bit for games without research
   (`Allegiance/src/Igc/missionigc.cpp:3869-3883`), so the fighter could not be bought there. Fixed and tested.
4. **The Lance has a stand-in bolt.** Without one, the client drew yellow boxes over most of the cockpit view.
5. **The builder is part of `core2txt`,** so MA-049/050 can use its checks. Those tasks have not landed.

## Lance damage against each target

Two Lances, every shot hits, no bonuses. The ×4 on heavy hulls and ×3 on shields from the plan are right.

| Target | Damage per second | | Target | Seconds to destroy the hull |
| --- | --- | --- | --- | --- |
| Light hull | 51 | | Destroyer (1500) | 7.3 |
| Medium hull | 82 | | Corvette (2000) | 9.8 |
| Heavy and super heavy hull | 205 | | Assault Ship, Attack Carrier (3000) | 14.6 |
| Utility hull | 26 | | Devastator, Frigate (3500) | 17.1 |
| Ship shields, large ship shields | 154 | | Cruiser (4000) | 19.5 |
| Light and heavy bases | 0 | | Large shields (3000 / 3750 / 4687) add | 19.5 / 24.4 / 30.5 |

**The Lance is probably too strong against capital ships.** Two of the best stock Disruptors do 160 per second to a heavy hull, need
research and use 120 energy per second. Two Lances do 205, use 96, and are there from the start: 28 % more. Against light ships the
Lance (51) is weaker than the first Gat Gun (64).

## Checks

| Check | Result |
| --- | --- |
| Two clean builds | Same file: sha256 `a15cf143…d55a12`, version 1729879530 |
| Stock records and stock file | Every stock record unchanged, byte for byte, with 4 new records after them. `PCore001.igc` still has sha256 `f73aa7bb…a55de8` |
| Bad input | All 34 bad fixtures refused, each with the expected reason |
| Play test: crystal on side 0, on side 1, and with research off | Pass. A server in the test process and two real client sessions |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | All 234 tools built |
| New tests, 3 runs alone | 39 of 39 and 3 of 3, every time |
| Fast suite, one run | **FAIL**: 18,839 passed, 4 failed, 7 not executed; 12 tests over the 10-second limit |
| Glossary and port-additions checks | Pass |

In each play test both players buy and launch, and the crystal player fires both Lances for three minutes of game time (about 505 hits;
the other player sees the shots leave both sides of the ship). The crystal player then docks, launches again, ejects, docks the
pod and buys a new fighter. The other race is not offered the fighter, and the server refuses a direct request for it.

All four Fast failures are already in `docs/TEST_FLAKES.md`; this run is added there. Two are `P1091HudOverlapTests` picture hashes,
which fail the same way with my client change taken out. `P1042bScreenChromeTests` and `WarpTransitServerTests` passed when run alone.

I used .NET SDK 10.0.405 from a scratch folder, not `~/.dotnet`, because `global.json` asks for that version and
`~/.dotnet` has 10.0.404.

## For the tasks that build on this

| Task | What it can rely on |
| --- | --- |
| P1164 beam | Projectile 1010 has the texture name `laserstreak`. Check for that name before loading the texture: the overlay holds a stand-in file, `laserstreakbmp.mdl` |
| P1166 infection | Lance part 1010, raw damage 12.8, damage type 3 |
| P1181a art | Put `cryfig01.mdl` and `.cvh` in a folder and build with `--overlay --art <folder>`. The guns sit on the frames `lwepemt` and `rwepemt` |
| P1160b bots | Core `PCrys001.igc`, civ 150. The bots' `Catalog.RepresentativeCore` still opens `PCore001.igc` |
| MA-042 / P1191 core download | The version comes from the content, so equal versions mean equal cores |

Seams used here: the shared text codecs in `src/Allegiance.Core/StaticCoreText/`, the `staticCore` server setting, and the client's own
loading of the mission's core by name (`Game1.Orders.cs`).

**For P1166:** as I read the code, a destroyed fighter can drop its Lance as treasure, so another race might pick one up and mount it. I
did not test this. It matters if only the hive's Lances should infect.

## What still needs a person

1. **Play it,** on real hardware, against people.
2. **Balance:** is 28 % above the best Disruptor right, from minute 0? Should the hull keep 600 points without a shield?
3. **Is the Belters hull the right base,** or should it be Dreghklar's own fighter?
4. **Art:** our own fighter model, and the beam from P1164.
5. **How players get the core.** Today each player must build it.
