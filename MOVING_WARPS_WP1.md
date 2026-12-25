# WP1: warps move at the start of every game

2026-12-23. As in the original, on every map and in every kind of game except the lessons.

## What a player gets

- **The way out is somewhere else every game.** The warps (alephs) of a sector stand around a ring in a new order, from a new
  starting angle, each a little off its spot, and all face the middle. The next match on the same map has new places too.
- **Nothing else about the map changes.** The same sectors, the same links, the same bases. A warp still leads where it led.
- **You have to look for them again.** Your own copy of the map tells the game nothing: the server sends a warp when your side has
  seen it. Bots learn them the same way.
- **Lessons are unchanged.** In the original a lesson loads its map as it is, and so do we.
- **Two marks in a warp's name now work,** and no longer show. `*` in front keeps the warp where the map has it. `+` with a number after
  a colon lets only ships up to that mass through. Three of the 111 shipped maps use `*` (`m2xhighway` for 52 warps, `XXV_simple` and `xxv_special` for 2 each).
  None uses the mass limit.

The same sector of Spider Web, three games:

![Ganymede on Spider Web with map seeds 1, 2 and 3](docs/reports/WP1_assets/ganymede-three-games.png)

Sector Ganymede in the command view, map seeds 1, 2 and 3. I drew the rings afterwards: red is the warp to Terra, yellow to Bug Nebula, green to Rigel,
blue to Plato. The untouched pictures are beside it: `seed-1`, `seed-2`, `seed-3` (Modern, 1920x1080), and seed 1 in a small window in both
HUD styles (800x480). In all of them the warps stand where the server log says.

Who runs a server can repeat a layout: `--map-seed N`, or `mapSeed` for one game, now works for map files too. Without it the
server draws a seed for every match and writes it in its log.

## Is it the same as in the original?

I compared the port with a line-by-line copy of the native code.

- **Fed the same random draws, both give the same places and directions.**
- **Over 1,000 seeds** with 1, 2, 3, 5, 10 and 12 warps, ring, spacing, shift, height and order have the same spread. That includes the
  original's uneven shuffle, which prefers some orders.
- **Fixed warps never move,** on any shipped map.

The original has the routine twice. The two differ in three places, and only there:

| | Map files (`Allegiance/src/Igc/missionigc.cpp:3913-3971`) | Generated maps (`Allegiance/src/Igc/mapmakerigc.cpp:362-424`) |
|---|---|---|
| Ring | 0.6 of the universe radius | the warp's own z times it: 0.6, or 0.85 for a warp to an enemy home |
| `*` warps | stay, but still count for the spacing and take a place in the order | no such check |
| Spin | reset | nothing to reset, they never spin |

**Order.** The original moves the warps first and places asteroids and treasures after, clear of them; the briefing and the minimap come later
still. The port keeps that order. Bases, and asteroids that are in the map file, stand before the warps move and do not move.

**More than ten warps in a sector.** The original has room for ten and stops on an assert. Three shipped maps have twelve
(`m2xibawe`, `map25`, `map25_v2`). The port uses the same formula for any number.

## Warps in rocks and bases

The rocks and bases of a map file stay while the warps move, so a warp can land in one. The original has the same problem, and I kept its
rule. 200 games on each of the shipped maps, 1,067,600 warps:

| | Port | Native formula | In the files |
|---|---:|---:|---:|
| Middle of the warp in a rock | 0.062 % | 0.062 % | 0 |
| Touches a rock | 0.077 % | 0.078 % | 0 |
| Rock on the straight way in | 0.196 % | 0.191 % | 0.19 % |
| Middle in a base | 0.001 % | 0.003 % | 0 |
| Touches a base | 0.003 % | 0.005 % | 0 |

The base numbers are a handful of cases. Repeated with 8,000 games on the two maps where it happens, they are equal (0.067 and 0.071 %; 0.132 and 0.139 %).

Eleven maps you can play have rocks in the file. Three of them matter:

| Per game | Warps | In a rock | Rock on the way | In a base |
|---|---:|---:|---:|---:|
| Spider Web (`m2xspiderw`) | 44 | 0.14 | 0.7 | 0.02 |
| `racemap` | 84 | 3.1 | 5.7 | 0.05 |
| `m2xWeave` | 60 | 0.015 | 2.2 | 0 |

So on Spider Web about one game in seven has a warp whose middle is inside a rock. On the maps other than `racemap` it is at most one game in thirty.

**Do ships get past a rock on the way?** Yes. Server drones with an order in the next sector, on Spider Web (24 seeds) and `racemap`
(4 seeds): 17 of 17 came through a warp with a rock in the way, in 25 s (median), and 84 of 84 through a free one, in 24 s. Warps whose
middle is inside a rock are not in this test.

## Flying through them

Real server, moved map:

- **Enter and leave:** a player's ship through every warp of Spider Web on three seeds. It comes out within 60 units of the partner's
  new place, flying the way that warp faces.
- **Drones:** mine-layers as above; the existing route tests for layers, constructors and miners now also run on moved warps.
- **Ripcord and missiles:** the existing live tests pass on maps with moved warps (`NpcRipcordTravelLiveTests`), and the aleph test for
  missiles builds its cone from the warp's current place.
- **Client bots past a rock:** the client's autopilot, to a warp with a rock 446 to 647 units in front of it (map seeds 102, 433 and 970) and on seed 1:
  all four arrive without damage, in 46 to 56 s. `ClientWarpApproachDodgeLiveTests` now checks this.
- **In a bot match** on a layout with two blocked warps, 13 ships came out at them. No bot happened to enter by one.

**Bots, two matches in a row on Spider Web,** 8 minutes each, before and after the change:

| | Before, match 1 / 2 | After, match 1 / 2 |
|---|---:|---:|
| Small: bots through warps | 24 / 29 | 46 / 47 |
| Small: miners and constructors through warps | 4 / 4 | 5 / 8 |
| Medium: bots through warps | 87 / 81 | 97 / 116 |
| Medium: miners through warps | 4 / 6 | 5 / 11 |
| Stood still for a minute or more, Small | 14 / 9 | 9 / 11 |
| Stood still for a minute or more, Medium | 9 / 8 | 6 / 9 |

- **Nobody flies to an old place.** In the second match 4 ships came near a place where a warp was before, and 7 came near as many random
  places on the same ring (Medium); on Small 0 and 0.
- **Nobody is stuck longer.** The longest stop was 7 to 8 minutes both before and after: miners and parked drones, never closer than 900 units
  to a warp.
- These are single matches and they vary. More crossings on Small does not have to come from this change.

The conquest baseline numbers of MA033 are from before this change. Measure them again before you compare with them.

## Who reads the places

| Who | Where from |
|---|---|
| Client, minimap, command view, spectator, recordings | the live world the server fills; it is emptied when a match changes. No client reads warps from a map file |
| Bots: `SideIntel`, `AlephField`, `HomeDeparture` | store only the numbers of warps and sectors, and look the place up in the live world |
| Bots: `Siege`, strike staging, `Dispensers` | the live world |
| Routes between sectors: `ClusterGraph` | links only |
| `NativeGotoPlan` | live places. Of equally short routes it takes the one with the nearest warp, so ships may choose another way than before |
| `AutopilotRipcord` | counts sectors along the links, no places |
| Server drones and miners | keep the place of the next warp per ship. New match, new ships |

The brief's reading of the bots was right.

## Choices I made

- **One random stream per map file:** the seed gives the warps first, then the asteroids. So a seed someone wrote down for a *generated*
  map now makes another map. In the original there are no seeds, so there was nothing to follow.
- **A warp inside a rock of the map file slides free** (2026-12-25). The original does not look, and such a warp is a closed door: in a
  390-ship match nobody reached the enemy sector. Over 300 draws of the three-sector battle map one in ten had such a warp. It now
  slides along its line to the middle of the sector until no rock is nearer than 1.5 times its radius; all other warps keep their
  native place and no random number is used up. A ship that came out of such a warp appeared inside the rock.
- **The research showcase** adds its own rocks around the home bases. Those now keep the original's distance from warps. This is ours, not native.
- **The original's mistake in names is kept:** with both marks, `*+NAME:400`, it loses the first digit of the limit (`Allegiance/src/Igc/warpIGC.cpp:66`).
- **Not done:** the slow turning of warps. The original turns them around their spin axis. This only shows on the 56 fixed warps, since all others are reset.

## Tests and recordings that changed

| What | Why |
|---|---|
| `MA042BaseTraffic.txt`, recorded again | Its map has 36 moving warps. With the move switched off the old recording still matches byte for byte, so the places are the whole reason |
| `P939`, two fingerprints of generated maps | The warps draw before the asteroids now |
| `P1077`, a recorded stalled match | Its seed makes another map now. The map as it was is saved in `Fixtures/P1077Match13Map.json` |
| `P676`, ring radius | Compared to an exact ring. Now the same seed at double the radius must give exactly double the places |
| `P1168b`, traffic totals of four games | Their map has moving warps. With the move switched off the old totals still match |
| `WarpTransitServerTests`, exit speed | Map seed 2: with seed 1 the warp's direction rounds to 135.0005 instead of 135.000 |
| 62 configuration fixtures with their checksums, schema and manifest | The new `mapSeed` line, nothing else |
| `P926`, map file without rotation | Compares with the seeded move instead of the raw file |
| 66 test files that fly near warps | A fixed map seed. No tolerance was widened |

`P928` did not change: it has its own map without warps.

**The Rust server is untouched** and differs now: on generated maps it still puts warps on an even circle, on map files it leaves them where the file
has them. It does not know `mapSeed`: the manifest lists it as refused at startup. Its own comparison, `tools/rs-igc-oracle/check.py`, will report generated maps as different. It only runs
when someone starts it by hand.

## For the map viewer

`docs/MAP_VIEWER.md` now says that the page shows where the file has the warps, and that only those with a `*` stay.

## Gate

The task ran into its time limit during its last test run, so the reviewer finished the gate on the current base.

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| Tests of warps, maps, seeds, handshake and showcase, three times | 593 + 78 + 117, all pass |
| Config ledger, port additions, glossary | pass |
| Training lessons without a window, once | 143 + 270, all pass |
| `P926MapRotationLiveTests` (three bot matches in a row) | fails with this change **and without it**: the bots never reach the battle sector. An older fault, now task LM1 |
| Training lessons in a real window | not run; once before the next release |

## What still needs a person

- **Fly a few games on Spider Web.** Does it feel right that the way to the enemy is somewhere else each time?
- **Decide about Spider Web's rocks,** if one game in seven with a warp inside a rock is too many. The original has it too. A `*` on the warps
  concerned would solve it, but that changes the map file.
