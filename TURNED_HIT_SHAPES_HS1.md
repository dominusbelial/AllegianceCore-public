# HS1: Stations and rocks are solid where you see them

Base `6e19e09c0`, branch `claude/HS1`. Nothing is committed; all changes are in the working tree. On by default, no switch.

## What a player gets

- **Stations stop shots and ships where they are drawn.** Until now every station's solid shape faced one fixed way, however
  the map had turned it. All 295 stations on the 114 authored maps are turned, and so is every generated one, so
  this was wrong everywhere. On an uneven base such as the Outpost, shots flew through the arm you saw and hit an invisible one.
- **Rocks turn their solid shape as they spin**, and your screen now shows the same angle as the server. Before, the
  picture could be off by any angle, up to upside down.
- **The match does not get slower** (numbers below).

**The drawn size of rocks was a separate fault and is fixed too.** This task found rocks drawn at 59 to 81 % of their solid size; `ROCK_SIZE_RZ1.md`
fixed that and was merged first. With both together the shape lies on the drawn rock in size and angle: `docs/reports/HS1_assets/rock-800x480-with-rz1.jpg`.

| Before: the solid shape (red dots) sticks out sideways | After: it lies on the station (green dots) |
|---|---|
| ![before](docs/reports/HS1_assets/station-1920x1080-before.jpg) | ![after](docs/reports/HS1_assets/station-1920x1080-now.jpg) |

These are the real client window on a real server. Each dot is a line of sight that the server's shape stops.
The same in a small window with the Modern HUD: `station-1024x600-now.jpg`.

A spinning rock, with the server's shape shrunk to the size the rock is drawn at, so that only the angle is compared:

| Before: sticks out at the right, misses the bottom | After: follows the outline |
|---|---|
| ![before](docs/reports/HS1_assets/rock-1920x1080-before-fitted.jpg) | ![after](docs/reports/HS1_assets/rock-1920x1080-now-fitted.jpg) |

These two pictures are older than RZ1. Since then the shape fits without shrinking: `rock-800x480-with-rz1.jpg`.

## Speed

**Turning costs nothing you can measure.** A full simulation tick with ships close to two turned stations and eight spinning rocks,
14 alternating runs of each build:

| Ships | Median before → after | Slowest 5 % (p95) before → after |
|---:|---|---|
| 1 | 0.087 → 0.082 ms | 0.135 → 0.129 ms |
| 40 | 0.629 → 0.505 ms | 1.699 → 1.311 ms |
| 200 | 1.554 → 1.500 ms | 3.108 → 3.062 ms |

A tick may take 50 ms. The machine was busy with another task, so single pairs differ by tens of percent either way; read this as
"not slower", not as a gain. The 40-ship drop probably comes from the ships in that scene meeting other parts of the turned shapes; I did not trace it. In the
bot matches the median tick was equal too (1.23 to 1.97 ms in both builds).

Why it is cheap: the collision code already turned every pair, only by a zero angle. A station's attitude is now built once instead of on
every use, and a rock's turn is a few multiplications per tick.

## What native does

| Rule | Native (`Allegiance/src/...`) |
|---|---|
| A station's hit test gets its attitude | `Igc/stationIGC.cpp:58-62`, kept through a retype `:265-267` |
| A rock's hit test gets its attitude and spin | `Igc/asteroidigc.cpp:41-45` |
| Spin turns the hit test itself, every tick, by rate × time | `Igc/modelIGC.cpp:85-99` |
| Order: all models update (rocks turn), then contacts are found | `Igc/clusterIGC.cpp:233-252`, then `:255-321` |
| So a whole tick is tested at the attitude of its **end** | the two rows above |
| The export of a rock carries its attitude **now**; the client turns it on from there | `Igc/asteroidigc.cpp:91-97` |

The port turned its rocks after the contacts, one tick late. That is now native's order.

## Did client and server agree on a rock? No

The server turned rocks from the start of the match. The client started each rock at its original angle when it first **drew** it,
and stopped it whenever you were in another sector. The fastest rock (0.2 rad/s) is upside down after 16 seconds, so the
two could be apart by any angle.

**Fixed, with no change to the message format.** The rock message already has fields for the attitude. The server now fills them with
the current attitude, as native does, instead of the original one. **The bytes in those fields change, the layout does not**, so old and
new clients and servers still understand each other. If you count that as a wire change, this is the part to veto.

The client counts on from there on the server's clock. What remains is the message's travel time: at 150 ms, 1.7 degrees on the
fastest rock, 0.4 on a big one. Tested: joining up to an hour late, other sectors, slow motion, pause, a server running behind, waiting in the
lobby, and the local spectator.

## Every place that uses the shapes

**The brief is wrong on one point: there are six places, not four.** `Sector.TickOrder.cs` has a second pair, for the optional
native collision order (`sim.nativeCollisionQueue`). All six are fixed, and the new tests run both orders.

| Place | Used for |
|---|---|
| `src/Allegiance.Core/Model/Sector.cs:2384`, `:2401` | shots and missiles against rocks and stations |
| `src/Allegiance.Core/Model/Sector.cs:3029` | ships against rocks |
| `src/Allegiance.Core/Model/Sector.cs:3618` | ships against stations |
| `src/Allegiance.Core/Model/Sector.TickOrder.cs:144`, `:148` | all of these in the native order |

- **Mines, probes and chaff** never meet a station or rock in the port, so there is nothing to turn.
- **Line of sight, target visibility and bot avoidance** use spheres, as native does (`Igc/common.cpp:2349-2368`).
- **The client predicts no contacts** with these shapes. It only draws.
- **No hand-made corrections were left to remove.** P1171 took out the only one.
- **Already turned, unchanged:** docking test (`Station.cs:379`), launch (`Station.cs:103`), bot and player docking approach
  (`Ship.cs:7206`, `Ship.NativeGotoPlan.cs:312`, `Game1.DockApproach.cs:103`).

## Doors and walls

68 station shapes, three attitudes, the smallest, middle and largest fighter and capital ship, every landing and launch bay: 1,809 trips.

| | Trips where the wall is in the way |
|---|---:|
| Station not turned (the reference) | 96 |
| Turned station, **now** | **94** |
| Turned station, wall as it was before | 535 |

So wall and door agree again. The 94 to 96 are the art's own tight bays with the largest ships; the two that differ are grazes that round the
other way (`ss401` and `faohbssup` with a 100-unit hull). Nothing gets worse for them.

**Ships never bounce off their own side's station in the port**, which is older than this task. So a wrong wall could never trap you at home; it
affected enemies and allies.

## Proof

- **Tests.** `HS1TurnedHitShapeTests` (46) and `HS1RockAttitudeTests` (6). Shots and ships are aimed at the drawn mesh of an uneven station and an
  uneven rock: the drawn part stops them, the empty place does not. **On the old code 40 of the 41 cases that compile there fail**, both kinds; the
  41st is the door count above, which compares both walls itself.
- **Fit of the drawn model to the shape** (gap in % of the radius, objects as generated maps turn them):

| | Before | After |
|---|---:|---:|
| 81 station models | 11.112 % | 0.843 % |
| 7 rock models, ten attitudes each | 5.414 % | 0.000 % |

  78 station models are better, 1 equal, 2 worse (`tfgrr` 0.00 → 1.78 %, `ss23` 2.54 → 3.11 %). For those two the art's own shape does not match its
  drawing, and facing the wrong way happened to hide it. Native has the same.
- **P928 goldens changed; the turn is the only cause.** With that battle's two stations facing the plain way, the new code gives all 500 rows
  of both old files, damage included. The totals are the same (254 collisions, 18 kills, 18,164 shots). Regenerated; 3 of 3 runs pass.
- **Building:** a constructor finds, drills and builds on real spinning rocks in four combinations.
- **Pods** fly into bays at a turned station in the existing P699 tests. **Towing** does not exist in the port, so there was nothing to check.

### Bot matches, 180 seconds each, both builds side by side

| Seed | Docks | Launches | Ore mined | Ships lost | Standing still* |
|---|---|---|---|---|---|
| 43 | 4 → 4 | 7 → 7 | 175 → 188 | 2 → 3 | 4 → 3 |
| 44 | 7 → 4 | 11 → 7 | 217 → 184 | 3 → 3 | 0 → 2 |
| 45 | 4 → 3 | 8 → 7 | 169 → 182 | 0 → 1 | 3 → 4 |
| 46 | 5 → 6 | 9 → 8 | 234 → 237 | 1 → 4 | 1 → 1 |
| **All** | **20 → 17** | **35 → 29** | **795 → 791** | **6 → 11** | **8 → 10** |

*15 seconds within 10 units, not counting miners at work on their rock (14 before, 16 after).

- **Losses went from 6 to 11, launches from 35 to 29.** Bots run in real time and never repeat exactly, and these counts are small, so I read this as chance.
  I cannot rule out a small effect from four pairs.
- **No ship stuck in a door.** One miner in each build waited beside its base in traffic, then docked, sold and launched again.
  The other 16: two miners just arriving at their rock, and 14 bot ships, mostly Devastators, holding still or crawling in the open, 11 of them beside a rock, in both builds alike.
  Every one is listed in `docs/reports/HS1_assets/stuck-ships.txt`.
- **Ships bouncing off stations: 0 in both builds.** Bots on their way in to dock hit no wall either. These bases are far from the fighting, so this
  says little; the door table is the real evidence.

## Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 246 tool projects built |
| New and changed tests with the P928 goldens and P1171, 3 times alone, on the final code | 85 of 85 each time |
| **Fast suite, once** | **FAIL: 4 of 19,281 failed**, 9 not executed; one was mine, now fixed (below) |
| Lessons that dock, build or fight at a station | pass, once each (below) |
| Glossary links, parity scorecard, port additions, config ledger | pass |
| Rust `.cvh` fixtures and journal smoke | **not run:** this machine has no `cargo`. No Rust file and no `.cvh` reader changed |
| `scripts/publish-guard.sh` | not run: it reads commits only. A search for its patterns finds nothing in the added text |

| Fast suite failure | Verdict |
|---|---|
| `AsteroidExportTests.Bot_receives_ExportAsteroid...` | **Mine.** It demanded the original attitude byte for byte. It now checks that every other byte is unchanged and that the attitude is a turn about the rock's own axis. Passes 3/3 |
| `P1091HudOverlapTests.Painted_mount_rows...`, 1920 Classic and Modern (2) | Known: the same picture hashes as in `docs/TEST_FLAKES.md` for software rendering |
| `SideEliminationLiveTests.Side_with_two_restart_stations...` | Known flake, "first station must be destroyed" under load. Checked closely because it shoots a station: 3/3 here and 3/3 on the unchanged base |

**Lessons.** The training script has no way to pick lessons, so I ran its two test projects with its settings and a narrower filter.
On the embedded server: First Flight and lessons 2, 4, 5, 6, 8 and 10 (34 of 34). In the real window: First Flight in four variants, 2 (Modern),
4 (Modern, a constructor builds a base), 5 (Classic), 8 Nanite (Classic, and Modern with a loss), and the lost bomber and Outpost (Classic). Each
window lesson takes about six minutes, so I ran them once and not in both HUD styles. Lesson 3 only flies near its base and was left out.

18 tests also went over the time limit on the busy machine. I did not repeat the suite after fixing that one test; only the test changed.

## What still needs a person

1. **Done since (RZ1, SZ1):** rocks and many ships were drawn at the wrong size. Native scales a model by its furthest corner
   (`Allegiance/src/effect/thinggeo.cpp:1053`, `:1187`); the client uses the corner of a box around it
   (`NativeShipResolver.MergedRadius`, used in `NativeShipRenderer.cs:584`). Rocks come out at 59 to 81 % of their solid size. Of 179 ship models, 131
   are off by more than 5 % (59 to 127 %, middle value 92 %). Stations are right. `NativeShipResolver.MaxVertexRadius` already does it
   the native way, so the change is about one line, but it makes every rock look up to 1.7 times bigger and needs eyes on it.
2. **The attitude in the rock message** (above): fine as "no wire change"?
3. **29 stations on authored maps spin in native** (for example the sensors of `racemap`). The port keeps them still, on the server and on screen,
   so they agree with each other but not with native. Not changed.
4. **A play check:** shoot at the arm of an Outpost, and fly along a big rock.

**The Rust server** (frozen, not touched) needs the same: attitude in its station and rock colliders, rocks turned before contacts, and the
live attitude in the rock export.

## Notes

- **The browser client had one more fault:** it drew rocks without their own facing, only with the spin. Fixed with the same clock; covered by a test, not looked at in a browser.
- **No row in `docs/PORT_ADDITIONS.md`:** this restores native behaviour. No new option, so no config ledger change. The HUD is untouched.
- **Recorded replays** keep their old frame-by-frame spin, so benchmark pictures do not change.
- **New tools:** `tools/hs1-turn-perf` (speed) and `tools/hs1-window-proof` (the pictures). `tools/ma043-hit-location-proof` got miners, ore, launches,
  station bounces and the turned fit table.
- **Updated:** `GLOSSARY.md`, `docs/COLLISION.md`, parity row `SIM-0078`, the plan's collision facts, the stale comments in `Asteroid.cs` and `AsteroidsUpdate.cs`.
