# SM1 — ships, ripcord targets, orders and build sites on the sector map

Both sector maps, the small one and the expanded one, now show what the original's map shows. A new option, `visuals.sectorMap.look`
(Options, Visuals, "Sector map"), chooses how: `classic` or `a`. `a` is the default: the owner chose it on 2026-12-25.

## What a player sees

![Today, classic and a](docs/reports/SM1_assets/sheet.jpg)

Columns: today, `classic`, `a`. Top: a battle with 160 ships. Bottom: a ripcord to a ship in Gaia.

| Mark | `classic` | `a` |
| --- | --- | --- |
| Ships in a sector | A row of dots for each team, at most seven ships | A plate for each team with the true number. My own team's plate has a white edge |
| A number changes | The dots change | The plate lights up for 0.7 s, at most once in 1.5 s |
| Sectors I can ripcord to | Red arrow, a taller one for a station | Violet ring with a light turning slowly, two rings for a station |
| The sector I ripcord to | The arrow blinks | White ring with a soft glow |
| Teleport targets, build sites | The red arrow | Violet ring |
| My order | Green arrow on the left, dark green while only queued | Green arrow on the left, hollow while only queued |

- On a small map without room for numbers, `a` shows bars. They grow up to 40 ships; the dots stop at 7. That happens on the largest maps,
  and from three teams on the map shown above. In a 1280x720 window it happens there with two teams as well.
- **The red cross is gone.** The original has none, and the rows say the same and also whose ships and how many.
- With the colour-blind option on, all six teams get different safe colours, and the owners' rings use the same ones.

More pictures: [27 sectors, six teams](docs/reports/SM1_assets/largest-map-six-teams-a.jpg) ·
[colour-blind colours](docs/reports/SM1_assets/colorblind-six-teams-a.jpg) ·
[in the real client, Classic and Modern HUD](docs/reports/SM1_assets/in-the-game.jpg)

Not in the commit, in `.scratch/SM1/`:

- `sector-map-a.mp4`: 6 s, 1280x720, 150 KB. Look `a`, changing numbers, a ripcord target chosen at 2 s and another at 4 s.
  It shows both maps at once, which the game never does.
- 3840x2160: `shot-3840x2160-2-m2xspiderw-ripcord-classic.png`, `shot-3840x2160-2-m2xspiderw-ripcord-a.png`, `shot-3840x2160-6-m2xhighway-orders-a.png`
- 5120x2160: `shot-5120x2160-2-m2xspiderw-ripcord-a.png`, `shot-5120x2160-6-m2xhighway-ripcord-a.png`

## Recommendation: `a`

It says the same, and in a big battle more: 34 against 37 reads as that, where the dots show 7 against 7. The dots are two pixels high on the
small map at 1920x1080 and hard to tell apart. `classic` is right for a comparison with the original.

## What counts, and what does not leak

- A ship counts in the sector of its last status, as long as that is current (`WinTrek/sectormap.cpp:51-76`, `clintlib/clintlib.h:432-437`).
  Pods, observers and turret gunners do not count. Docked ships, miners and builders do, as in the original.
- **One leak closed on the way in.** When an enemy goes out of sight, our server still names the sector it is in now. The original keeps the old one
  (`FedSrv/fsship.cpp:287-291`). The client now keeps the last seen sector, and uses that for an order's target too.
- Gunners see no ripcord marks: the original sets the target only on the ship that ripcords (`clintlib/appmsg.cpp:900-950`). Observers see the counts.
  Training uses the same code.
- If a queued and an accepted order lead to different sectors, both are marked. The original decides sector by sector (`WinTrek/sectormap.cpp:1101-1108`).

The brief's statements about native and about our map were right, with two details to add: that last one, and probes that take ripcords,
which the original marks like stations (`Igc/probeigc.h:248-254`).

## Differences from the original in `classic`

- In the expanded map the red arrow stands above the sector, mirrored, because our map writes the name below. In the small map it changes sides
  only where a name is in the way.
- The dots begin a little further right, because our sector rings are wider.
- The browser's art pack does not have these six pictures, so its `classic` would draw plain bars instead. The browser uses `a`.

## Cost

400 ships, software drawing on the processor, median:

| | Time |
| --- | --- |
| Counting, five times a second | 0.08 ms |
| Drawing `classic` | 0.06 to 0.12 ms a frame |
| Drawing `a` | 0.12 to 0.18 ms a frame |

Neither the count nor the drawing of the marks allocates memory. The expanded map around them did before and still does.

## Checks

- Solution build: 0 warnings, 0 errors. The four tools that use the map build.
- 26 new tests, passed three times alone. They cover every exclusion, old sightings, 1/2/7/40 ships, six teams, allies, each ripcord case, probes,
  teleport, build sites, orders, the option's values and the cost.
- One fast suite: 21,468 cases, 6 failed. Five are on the known list with the same values; `NaniteThreatBonusLiveTests` is known too and passed 3 of 3 alone.
  41 tests were over the time limit, none of them new; the machine was busy.
- **After the suite** I made one small change: where the red arrow of `classic` goes when a name is in its place. Build, new tests and pictures were repeated, the suite was not.
- The checks for port additions, glossary links and the parity tables pass.
- `scripts/publish-guard.sh` reads commits, so it has nothing to check yet. I searched the changed files for home paths, addresses and emails: none.
- The packing lists have the six new pictures. The generator needs a git checkout of the artwork, which this machine does not have. I ran it over the
  plain folder and left out three files it picked up only for that reason. Please run it once with `--check` on the real checkout.

## Needs a person at a real screen

1. Is the small map in `a` quick to read in a fight, or too much? That decides the default.
2. Is the pulse calm enough when many ships move at once?
3. 3840x2160: the map panels do not grow with the screen, so the small map is small there in both looks.
4. The browser: it compiles and its tests pass, but I have not looked at it.
5. The teleport and build marks come from tests only; I made no picture of them in the running game.

## Found on the way, not changed

- Our server sends nothing about an enemy that dies or that launches again unchanged. It is missing from the count until its status changes (`Server.ShipStatusGate.cs`).
- Our server may not tell a team that an enemy boarded another ship as a gunner. Such a gunner could be counted; I did not check it.
- The yellow arrow of the sector you chat about is drawn upside down, below the sector instead of above it (`MdlTexture2D.cs:40` flips it).
- `AutopilotRipcord` asks a ship for all wanted ripcord abilities, the original for any one of them (`clintlib/clintlib.h:1050-1072`).
- `RadarInvestAsteroidSelection.IsBuildSpot` does not treat special rocks as `WinTrek/sectormap.cpp:893-917` does.
- `racemap.igc` has 35 sectors, more than the 32 the network message can carry. The largest usable map has 27.
