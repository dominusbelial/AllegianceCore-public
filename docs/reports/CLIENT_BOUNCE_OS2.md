# OS2 — your own game works out the bounce at once

Base: `5ff488e31` (OS1). Nothing is committed. OS1 was held for this; both can go in together.

## What a player feels

- **You turn back at the wall.** Fly into a station or a rock and the ship bounces in that very frame. Before, it flew on into
  the hull for a third of a second to two seconds and was then thrown back.
- **No throw-back afterwards.** The server works out the same bounce, so it has nothing to correct. The bounce itself can still push the ship a visible
  way off a big rock (see below).
- **One hit, not three.** Before, one crash could count three to six times on the server, with a bang and damage each time,
  because your game kept reporting a ship that was still flying into the wall. A crash into an enemy station at 120 m/s
  now costs about a third of what it did.
- **The bang and the shake come at the touch**, once.
- **Doors work as before.** Every straight approach to every door still lands.
- **Not changed:** hitting another ship. That still comes from the server, late.

## Before and after

All flights use the real server, its real packet path and the client's own flight code in simulated time, 60 pictures a second
(`tools/os2-bounce-lab`). "Before" is the same program built on the base commit. Eight pilots for each cell; "in" is how far
the drawn ship went past its first touch. Station: the Garrison, at the wall farthest from its doors. Rock: slowly turning.

| Speed | Delay each way | Target | Turns back after, before (middle / worst) | now (worst) | In, before (middle / worst) | now (worst) | Largest correction, before | now | Bounces on the server, before → now |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 30 m/s | 0 ms | own station | 0.78 / 0.85 s | 0.00 s | 26 / 28 m | 0.0 m | 34 m | none | 5.6 → 1.0 |
| 30 m/s | 0 ms | enemy station | 0.78 / 0.85 s | 0.00 s | 26 / 28 m | 0.0 m | 34 m | none | 5.6 → 1.0 |
| 30 m/s | 0 ms | rock | 0.53 / 0.58 s | 0.02 s | 17 / 19 m | 0.1 m | 33 m | none | 3.9 → 1.0 |
| 30 m/s | 60 ms | own station | 0.85 / 0.92 s | 0.00 s | 28 / 31 m | 0.0 m | 36 m | none | 5.8 → 1.0 |
| 30 m/s | 60 ms | enemy station | 0.85 / 0.92 s | 0.00 s | 28 / 31 m | 0.0 m | 36 m | none | 5.8 → 1.0 |
| 30 m/s | 60 ms | rock | 0.58 / 0.65 s | 0.02 s | 19 / 21 m | 0.1 m | 35 m | none | 4.1 → 1.0 |
| 30 m/s | 150 ms, 5 % loss | own station | 1.12 / 2.03 s | 0.00 s | 49 / 96 m | 0.0 m | 74 m | none | 5.5 → 1.0 |
| 30 m/s | 150 ms, 5 % loss | enemy station | 1.12 / 2.03 s | 0.00 s | 49 / 96 m | 0.0 m | 74 m | none | 5.5 → 1.0 |
| 30 m/s | 150 ms, 5 % loss | rock | 0.85 / 1.33 s | 0.02 s | 28 / 44 m | 0.1 m | 57 m | none | 4.9 → 1.0 |
| 120 m/s | 0 ms | own station | 0.42 / 0.48 s | 0.00 s | 51 / 59 m | 0.0 m | 71 m | none | 3.3 → 1.0 |
| 120 m/s | 0 ms | enemy station | 0.42 / 0.48 s | 0.00 s | 51 / 59 m | 0.0 m | 71 m | none | 3.3 → 1.0 |
| 120 m/s | 0 ms | rock | 0.33 / 0.42 s | 0.00 s | 40 / 49 m | 0.0 m | 65 m | none | 2.8 → 1.0 |
| 120 m/s | 60 ms | own station | 0.48 / 0.55 s | 0.00 s | 58 / 66 m | 0.0 m | 78 m | none | 3.4 → 1.0 |
| 120 m/s | 60 ms | enemy station | 0.48 / 0.55 s | 0.00 s | 58 / 66 m | 0.0 m | 78 m | none | 3.4 → 1.0 |
| 120 m/s | 60 ms | rock | 0.40 / 0.47 s | 0.00 s | 48 / 56 m | 0.0 m | 71 m | none | 2.9 → 1.0 |
| 120 m/s | 150 ms, 5 % loss | own station | 0.75 / 1.57 s | 0.00 s | 91 / 191 m | 0.0 m | 203 m | none | 3.9 → 1.0 |
| 120 m/s | 150 ms, 5 % loss | enemy station | 0.75 / 1.57 s | 0.00 s | 91 / 191 m | 0.0 m | 203 m | none | 3.9 → 1.0 |
| 120 m/s | 150 ms, 5 % loss | rock | 0.75 / 1.03 s | 0.00 s | 94 / 502 m | 0.0 m | 124 m | none | 4.0 → 1.0 |
| 250 m/s | 0 ms | own station | 0.38 / 0.42 s | 0.00 s | 93 / 104 m | 0.0 m | 126 m | none | 2.9 → 1.0 |
| 250 m/s | 0 ms | enemy station | 0.38 / 0.42 s | 0.00 s | 93 / 104 m | 0.0 m | 126 m | none | 2.9 → 1.0 |
| 250 m/s | 0 ms | rock | 0.35 / 0.45 s | 0.02 s | 86 / 109 m | 0.1 m | 111 m | none | 2.9 → 1.0 |
| 250 m/s | 60 ms | own station | 0.42 / 0.48 s | 0.00 s | 101 / 118 m | 0.0 m | 139 m | none | 2.9 → 1.0 |
| 250 m/s | 60 ms | enemy station | 0.42 / 0.48 s | 0.00 s | 101 / 118 m | 0.0 m | 139 m | none | 2.9 → 1.0 |
| 250 m/s | 60 ms | rock | 0.45 / 0.52 s | 0.02 s | 111 / 128 m | 0.1 m | 122 m | none | 3.1 → 1.0 |
| 250 m/s | 150 ms, 5 % loss | own station | 0.63 / 1.15 s | 0.00 s | 164 / 1054 m | 0.0 m | 311 m | none | 3.9 → 1.0 |
| 250 m/s | 150 ms, 5 % loss | enemy station | 0.63 / 1.15 s | 0.00 s | 164 / 1054 m | 0.0 m | 311 m | none | 3.9 → 1.0 |
| 250 m/s | 150 ms, 5 % loss | rock | 0.78 / 1.05 s | 0.02 s | 1068 / 1103 m | 0.1 m | 223 m | none | 4.0 → 1.0 |

- "0.02 s" is one picture: the touch falls between two of them.
- **Own and enemy station** move the ship the same way; only the damage differs. Damage in the lab at an enemy station: 60, 790 and
  3,360 points now, against 340, 2,590 to 3,090 and 9,680 to 12,070 before (30, 120, 250 m/s).
- At 250 m/s with loss some ships flew right through before. None does now.

### Harder cases (120 m/s, along the wall 80 m/s)

| Case | Delay | In, before (worst) | now | Largest correction, before | now | Bounces on the server, before → now |
| --- | --- | --- | --- | --- | --- | --- |
| Twelve seconds along a wall | 0 ms | 71 m | 0.0 m | 42 m | none | 30.0 → 5.5 |
| Twelve seconds along a wall | 60 ms | 74 m | 0.0 m | 45 m | none | 31.5 → 5.3 |
| Twelve seconds along a wall | 150 ms, 5 % loss | 148 m | 0.0 m | 84 m | none | 31.0 → 5.5 |
| A rock turning 0.2 rad/s | 0 ms | 45 m | 0.4 m | 71 m | none | 2.4 → 1.0 |
| A rock turning 0.2 rad/s | 60 ms | 58 m | 0.4 m | 82 m | none | 2.5 → 1.0 |
| A rock turning 0.2 rad/s | 150 ms, 5 % loss | 108 m | 0.4 m | 121 m | none | 3.0 → 1.0 |
| Into the corner of two rocks | 0 ms | 85 m | 0.0 m | 66 m | none | 10.8 → 2.8 |
| Into the corner of two rocks | 60 ms | 98 m | 0.0 m | 73 m | none | 11.0 → 2.8 |
| Into the corner of two rocks | 150 ms, 5 % loss | 745 m | 0.0 m | 323 m | none | 15.4 → 2.8 |

- **Along a wall:** nose held into the rock for twelve seconds, four rock sizes. It is a row of small hops, as the rules make it.
- **Two contacts in one step** are a test: each is taken at its own moment and the ship stays between the two walls.
- **A wrong clock** (50 ms fast, 50 or 150 ms slow) and **the server's other collision mode** (`NativeCollisionQueue`): one bounce
  on each side and no correction, at all three speeds.

**One thing still looks rough: the push out of a big rock.** The rules do not only turn the ship round, they also push it clear of the shape, and on large
faces that push is coarse. In the real window the ship was moved 42 m in one frame off a rock about 500 m in radius; in the lab up to 16 m along a wall, and 83 m
on a rock blown up to 1,500 m. The server uses the same rule (native: `Allegiance/src/Igc/shipIGC.cpp:514-616`, 27 fixed directions), so the client must do the same or
it would be corrected. Also, a ship forced into a narrow door frame at full throttle can shake between two walls.

## Docking

Straight at each of the 96 doors, at 30, 120 and 250 m/s and 0, 60 and 120 ms: **864 of 864 land, before and after**, with no
bounce and no correction.

Beside the middle, up to 1.2 ship lengths off, so that many touch the frame (672 approaches in each cell, the straight ones included):

| Speed | 0 ms before → now | 60 ms | 120 ms | Ships corrected, before → now |
| --- | --- | --- | --- | --- |
| 30 m/s | 548 → 551 | 547 → 552 | 546 → 551 | 94–97 → 1 |
| 120 m/s | 482 → 479 | 480 → 479 | 481 → 479 | 107–118 → 2 |
| 250 m/s | 479 → 479 | 480 → 480 | 482 → 480 | 68–99 → 1 |

In total 4,525 before and 4,530 now, but **four of the nine cells are 1 to 3 lower**. A script compared every approach: in each of the 17 that no longer land the
server had bounced the ship before OS2 too. It landed because the player's game flew on through the frame into the hangar. Now the ship
turns back at the frame, as in native. 22 others land that did not before.

## Where there is no wall

"In doubt, no bounce": the late correction is better than a wall that is not there. The client leaves out

| Case | What it does | Test |
| --- | --- | --- |
| Own or allied door | the server's own bay test, at the contact; then that station stays open for 2 s | `Stations`, `Every_straight_docking_approach_lands` |
| Boarding an enemy | open unless the client knows that the shields are well up | `A_boarding_ship_at_an_enemy_door` |
| Pod at a rescue station that has no bay for it | not there | `A_lifepod_is_taken_in_…` |
| Station or rock gone, dead, in another sector, or never told of | not there | `A_station_that_is_gone_…`, `A_rock_is_solid_until_…` |
| Rock being built on | not there from the start of the building | `A_rock_is_solid_until_…` |
| Own side not known yet | no stations | `A_station_that_is_gone_…` |
| Miner at helium rocks, constructor at any rock | not there | `Miners_and_builders_…` |
| Launching | every launch slot of every station shape: no bounce | `Launches_leave_the_station_…` |
| Put inside a hull (ripcord, a station finished around you) | gets out as on the server | `A_ship_put_inside_a_hull_…` |
| Carriers | ships are never in the list | by construction |
| Flying exactly along a wall | below 0.05 m/s towards it the server decides; rounding alone could give either answer | the docking table |

**Far from anything solid the flight gives the same numbers to the last bit** (`Away_from_everything_every_number_is_the_same`, 100 seconds of
turns, boost and side thrust).

## How it fits together

- **One set of rules.** The bounce, the push out of the wall, the shake and the bay test moved out of `Sector` and `Station` into the pure
  classes `Separate` and `HullLandingBayGeometry`. Server and client call the same lines. The contact test was already pure.
- **Turning rocks** use the clock and the export time the drawn rock uses (HS1), so all three agree.
- **The server got one new rule** (`Ship.PredatesBounce`). It looks up to one tick ahead and so often bounces first. A report the
  player sent just before the touch would then put the ship back into the wall for a second bounce. Such a report, at most 0.15 s
  younger than the contact and still flying at the wall, no longer moves the ship; its controls and heading count. No reset is sent. Native has no such rule. It is in
  `docs/PORT_ADDITIONS.md`, and the ten-second summary line counts it as `before-bounce=`. **Please approve or refuse it.**
- **The server still judges** damage, docking, boarding, rescue and death.

**Sound and shake: at the client's own contact.** That is where native plays them (`Allegiance/src/Igc/shipIGC.cpp:1003-1006`), and the server's message comes one
delay later, which would put the bang after the bounce. The message for the same bounce is then left out. If it comes first, which
happens without delay, it is played and the client's is left out. If the client did not see the bounce coming, the message is what you hear. A jammed ship makes at
most ten noises a second.

## Without collision shapes

No shape for the ship, or for a station or rock: that body is not in the list and everything is as before OS2, with the late correction. A missing or broken file
gives the same. Tested (`Without_shapes_it_flies_as_before`).

**Browser:** it compiles the same files and gets the same bounce for whatever shapes its art packs carry. Its project builds, and its 713 tests pass in the fast suite. The packs carry the
shapes that were recorded for them (`tools/p1051-browser-packs.py:82`). I did not play it in a browser or measure the
cost there. The browser build has no collision sound or shake, before or now.

## Cost

One flight step, best of six runs of 200,000 (.NET Release build, this machine):

| Around the ship | Before | In the open | Close to a rock |
| --- | --- | --- | --- |
| 0 rocks, 0 stations | 120 ns | 144 ns | – |
| 40 rocks, 4 stations | 123 ns | 211 ns | 509 ns |
| 134 rocks, 2 stations | 120 ns | 335 ns | 643 ns |
| 400 rocks, 20 stations | 120 ns | 806 ns | 1037 ns |

The fullest sector in the 114 maps here has 134 rocks. At 60 pictures a second that is far below a thousandth of the frame. **Nothing is allocated in a step** (test, zero
bytes with bounces). The list of rocks is made again only when a rock comes or goes; shapes are read on a background thread.

## Ship against ship: what it would take

The other ship is the difficulty, not the bounce. A rock is where the client thinks it is; another player's ship is drawn from reports that are one or two delays old
and is steered by someone else in between. At 100 ms and 200 m/s closing speed that is 20 m or more, about a ship length: the client would often bounce off a ship
that is not there, or miss one that is. Both ships also change course, and the damage depends on both. It would need the other ship's place worked forward
to now for the contact test only, a rule for which of the two views counts, a soft pull instead of a jump when the server disagrees, and the same for bots and drones. The shared code from OS2 (contact test,
`Separate`, the once-only noise) could be used; `Separate` already handles two moving bodies. I would try it only for slow or head-on contacts first, and measure how often it is wrong.

## In a real window

The real game against a real server on the same machine, with a software renderer (`tools/os2-window-proof`). I looked at five of the pictures; they show an ordinary flight picture after the
bounce, in Classic and Modern. Nothing on the HUD changed. There was no sound device, so "noise" is what the game logged, **not something I heard**.

| Flight | Window | At the wall | Noises for bounces | Corrections | Client and server right after |
| --- | --- | --- | --- | --- | --- |
| Own station | 1920x1080 Classic, 1024x640 Modern | 131 m/s in → 33 m/s out, then a light second touch | 2 for 2 | 0 | 0.6 to 4.2 m apart, then 0.1 m |
| Rock, 47 m/s | 1920x1080 Classic, 1024x640 Modern | 47 m/s in → 34 m/s out, armor down to 46 % | 1, plus 1 or 2 for light touches at the start, where my program held the ship against the rock | 0 | 0.8 m apart, then about 1 m |
| Rock, 109 and 128 m/s | both | the scout is destroyed; the server decides that and puts the pilot into a pod | 1 for 1 | 0 | – |

## Checks

| Check | Result |
| --- | --- |
| `AllegianceCore.slnx` | 0 warnings, 0 errors, on the final code |
| `tools/build-tools.sh` | all 279 projects built. Afterwards I fixed one field in `Game1` (next row but one) and added one `InternalsVisibleTo` line; I did not repeat the full run. |
| New tests | 27 of 27, three times |
| Fast suite, once | 20,871 cases, **12 failed**. Two were mine (`P781Game1RipcordTests`: a new field was null in a bare `Game1`): fixed, 3 of 3 pass. The other ten fail on the base commit too: seven "byte identical" pins (same hashes on both), `BB1CameraFacingTests` and the two known `P1091HudOverlapTests`. 26 cases were over the time limit, none of them mine. I did not run the suite again after the fix. |
| Flight goldens (`ShipKinematicsGoldenTests`, `OwnShipSimulatorTests`), P928, OS1's tests | pass, three times |
| Parity table, glossary links | clean. New rows: `SIM-0870`, a ledger row for the frozen Rust server, `docs/PORT_ADDITIONS.md`, `docs/TEST_FLAKES.md` |
| Server options | none added, so nothing to add to `config.csv` |
| Private data | no home path, e-mail or address in the changed files (searched by hand; `scripts/publish-guard.sh` only looks at commits, and will refuse one that contains `OS2_BRIEF.md`) |
| Not run | live and performance tiers other than P928; a real network; a real sound card; the browser |

## What still needs a person

1. **Fly it.** Hit your base, an enemy base and rocks on a normal line, scrape along a wall, miss a door by a little. Does it feel right, and is the bang at the right moment?
2. **Approve the server rule** above, and the choice to leave out rocks that are being built on.
3. **Dock within two seconds of launching:** the server refuses, but the client expects to dock and flies on, so there you still get the late correction.
4. **The push off big rocks**, up to 42 m in one frame, follows native's rule. Leave it, or smooth how it is drawn?

The plan (`docs/plans/MODERN_ALLEGIANCE_PLAN.md`) has no entry for OS1 or OS2.

## Other things I noticed

- Seven "byte identical" tests and `BB1CameraFacingTests` already fail on the base commit. OS1's report does not list them, so they came in or changed around it.
- When the client reports a position after a delay, the server moves it forward without looking for walls. At high speed that can skip a thin part of a station. It did so before OS2; I think it is behind
  some of the one or two corrections left in the docking table; I did not prove it for each.
