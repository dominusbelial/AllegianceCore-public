# Your own station stops your ship, and an allied station does not destroy it (OS1)

## What a player notices

- **Your own station is solid.** Fly into its wall and you bounce off, with the usual crunch and shake, and without
  damage. Before, you flew straight through it.
- **An allied station is safe.** You bounce off its wall without damage. Before, the wall hurt or killed you. You could
  already land there, if you came straight at the door.
- **You land at the door.** Before, you were docked as soon as you were near the station and on the right side of the
  door, still well out in space. Now you fly on until you reach the door, as in the original. That is 1 to 7 seconds
  later, depending on speed. Hitting the door is not harder: in the measured approaches as many ships landed as before,
  or a few more.
- **You can turn round sooner after launch.** A player can dock again 2 seconds after launching, not 8.
- **Lifepods** are also picked up by allied ships and by allied stations with a rescue bay, as in the original. An
  allied station sends the pod home to a base of its own side. A pod now has to touch the rescue station; before,
  coming close was enough.
- **Enemy boarding ships** also have to use the door. Before, with the shields down, they could fly in through the wall.
- With **friendly fire on**, own and allied stations do hurt you when you ram them, and you hurt them.

One thing still feels wrong, and it is not new: **you see the bounce late.** See "The player's own view".

## Native, before and after

The order is that of `Allegiance/src/Igc/shipIGC.cpp:719-1012`. The "before" column comes from running the new tests on
the unchanged code. "Bay" means: at the moment of contact the whole ship is
in front of the door (`Igc/stationIGC.cpp:385-447`). FF is friendly fire.

| Ship and station | Native | Before | After |
|---|---|---|---|
| Own ship, bay | docks on the contact (`shipIGC.cpp:735,843-847`) | docked, already near the station | as native |
| Own ship, wall | bounces at 0.75 (`:868-1012`), no damage with FF off (`shipIGC.cpp:1222-1228`, `stationIGC.cpp:126-133`) | flew through | as native |
| Allied ship, bay | docks (`:735`) | docked when it came straight at the door, already near the station | as native |
| Allied ship, wall | bounces, no damage with FF off | bounced with damage, could die | as native |
| Own or allied, wall, FF on | bounces, both are hurt | own: flew through; allied: both hurt | as native |
| Enemy, bay or wall | bounces, both are hurt | the same | the same |
| Enemy boarding ship, shields down, bay | boards (`:849-858`) | boarded | boards, on the contact |
| Enemy boarding ship, shields down, wall | bounces | flew through | as native |
| Enemy boarding ship, shields up | bounces | bounced | bounces |
| Own ship, station cannot land this hull | bounces (`:727-729`, then `:868`) | flew through | as native |
| Own lifepod, rescue station without a bay for it | rescued on the contact (`:861-867`) | rescued when near | as native |
| Allied lifepod, the same | rescued, goes to a base of its own side (`FedSrv/FedSrv.CPP:13063-13073`) | bounced | as native |
| Allied lifepod at a shipyard, allied drone carrier; bay | bounced first, then still docked (`:737-847`) | docked, already near the station | docks |
| The same, wall | bounced twice in one contact | bounced; the carrier was hurt | bounces once, no damage (see below) |
| Dock refused | bounces | flew on | as native |
| Launch | a player can dock again 2 s after the first update (`FedSrv/fsship.cpp:1018-1024,1185-1191`), a drone at once (`:175-184`) | 8 s for everyone | 2 s for players, at once for drones |
| Gunner in another ship | no body of its own (`Igc/shipIGC.h:283-287`) | had a body, which could bounce off an enemy station by itself | as native |
| Ship and ship, FF off | friends unhurt | already right | the same |
| Ship and allied lifepod, FF on | unhurt (`shipIGC.cpp:1027,1166-1168`) | hurt | as native |
| Allied lifepod and a rescue ship | rescued (`:1027-1042`) | bounced | as native |
| Ship and rock | the ship is the cause, so its kill bonus counts for the damage to the rock (`:985-992`, `Igc/asteroidigc.h:137-139`) | bonus missing | as native |

The bounce, the docking and the rescue are now one method for both collision paths: `ResolveShipStationContact` in
`src/Allegiance.Core/Model/Sector.cs`. A station whose shape or bay planes are not in the artwork keeps the old docking
by distance, and own ships still pass through it. Otherwise nobody could land there. Of the 117 station types in `PCore001` that
ships can land at, none is in that state.

### Where the port still differs, on purpose

- **The double bounce.** Native bounces an allied lifepod or drone carrier twice in the same contact. The second one
  turns it back into the wall. The port bounces it once.
- **A ship that is already moving away is not bounced.** That is the port's older rule for all bodies. It keeps ships
  that launch, or that stand inside a new station, from being knocked about.
- **The shield does not make a ship larger.** In native a ship with its shield up is hit on an ellipse round the hull
  (`Igc/shieldIGC.h:77`). The port uses the hull everywhere. I tried the ellipse here: it lets about 0.1 % more
  approaches in. It would also change how ships hit enemy stations, so it is left for a task that does it for every body.

## The extra docking sphere

Native has none. It docks only when the ship touches the station while in front of the door. The port docked anywhere
inside the station's bounding sphere on the right side of the door, and `DockRadius` (200 m) was the substitute when the
bay was unknown. Both now apply only to stations without a loaded shape or bay.

Nothing was made wider. Straight approaches to every door of 82 station shapes, at 25, 100 and 250 m/s, up to one ship
radius off centre, own side:

| Ship | Approaches | Docked before | Docked after | Middle time before | after |
|---|---|---|---|---|---|
| Scout | 2,592 | 98.6 % | 99.3 % | 2.2 s | 3.6 s |
| Bomber | 2,592 | 98.9 % | 99.1 % | 2.2 s | 3.6 s |
| Miner | 2,592 | 91.0 % | 91.3 % | 2.2 s | 3.8 s |
| Constructor | 2,592 | 99.7 % | 100 % | 2.2 s | 3.6 s |
| Lifepod | 2,592 | 99.0 % | 100 % | 2.4 s | 3.9 s |
| Carrier | 243 | 74.9 % | 76.5 % | 5.0 s | 6.2 s |

A few approaches that used to dock now touch the frame of the door first, nearly all at one Research station (`ss404`):
12 of the scout's, 15 of the bomber's and 18 of the miner's. The doors and hull come from the same native file, so an
unshielded ship meets the same frame in native.

**Launch and starting inside.** 1,884 launches (six in a row from each station, unshielded): none touched the station and
none docked again by itself. Ships placed deep inside a hull, with the autopilot told to leave: 98.9 % were free within
30 seconds. Of the 346 that were not (of 31,980), 278 started at the very centre and 3 started near the wall. They are
pushed out by native's own rule (`shipIGC.cpp:514-616`), and enemy ships always were. In a match nothing starts at the
centre: a new station replaces a rock, and its constructor is used up.

## Drones and bots

Flights home from 1,500 m outside each station shape, from 26 directions, 6,578 flights:

| Drone | Home before | after | Middle time before | after | Slowest 5 % before | after | Flights with a bounce |
|---|---|---|---|---|---|---|---|
| Wingman scout | 100 % | 100 % | 23.1 s | 25.6 s | 28.1 s | 34.9 s | 0 |
| Bomber | 100 % | 100 % | 31.3 s | 35.3 s | 36.3 s | 43.0 s | 4 of 1,586 |
| Miner | 100 % | 100 % | 39.4 s | 43.9 s | 44.1 s | 61.5 s | 5 of 1,586 |
| Constructor | 100 % | 100 % | 26.6 s | 30.1 s | 30.9 s | 36.0 s | 3 of 1,586 |
| Carrier | 100 % | 100 % | 50.5 s | 64.3 s | 67.8 s | 78.5 s | 0 |

None stood still for more than 30 seconds, before or after. The extra time is the last stretch to the door. The way
round a station needed no change: native's is already ported (`Igc/common.cpp:1157-1320,1693-1790,2136-2226`, in
`src/Allegiance.Core/Sim/NativeGotoPlan.cs`).

From close by it holds too: 7,590 flights from random places within 200 m of the station, at random headings and speeds, all
came home, before and after. 234 of them bounced on the way. The middle time for a miner rose from 28.7 to 44.3 s.

One bot match before and one after, 15 against 15, the same map and seed, 900 seconds:

| | Before | After |
|---|---|---|
| Landings of pilots in pods | 187 | 168 |
| Landings of miners | 14 | 12 |
| Middle time home, miners | 24.0 s | 30.6 s |
| Middle time home, pods | 17.9 s | 22.8 s |
| Ships that stood still over 30 s | 2 | 0 |
| Bounces off a station | 0 | 0 |

Bots play differently each time, so the small differences in landings mean little. **Miners do take longer to
unload**, as in native, so a side earns a little more slowly.

## The player's own view

The real server and the real client-side ship, with no delay and with 60 ms each way. The pilot holds full throttle into
the wall. "Correction" is the first time the server puts the ship back on the player's screen.

| Speed, delay each way | Own station: correction after | jump | Enemy station: after | jump | Rock: after | jump |
|---|---|---|---|---|---|---|
| 30 m/s, 0 ms | 0.75 s | 34 m | 0.75 s | 34 m | 0.95 s | 34 m |
| 30 m/s, 60 ms | 1.0 s | 41 m | 1.0 s | 41 m | 1.2 s | 41 m |
| 120 m/s, 0 ms | 0.9 s | 60 m | 0.9 s | 60 m | 0.5 s | 65 m |
| 120 m/s, 60 ms | 1.35 s | 87 m | 1.35 s | 87 m | 0.75 s | 91 m |
| 250 m/s, 0 ms | 0.55 s | 105 m | ship destroyed | | ship destroyed | |
| 250 m/s, 60 ms | 1.1 s | 152 m | ship destroyed | | ship destroyed | |

The own station behaves exactly like an enemy one. But the player **flies up to 130 m into the wall and is put back
about a second later**. The client has no collisions, and the server first accepts the poses the client goes on sending.
In native the player's own machine works out the bounce. With enemy stations and rocks few pilots met this. At the own
base more will.

- **Sound and shake** are sent for every bounce, with the same strength as at an enemy station (`shipIGC.cpp:1003-1006`).
  Native shows no message for it, and neither does the port. I checked what the server sends; I did not listen to it.
- **Landing with delay** works: 52 or 53 of 54 approaches at 0, 60 and 120 ms and at 30, 120 and 250 m/s, against 53
  before. The new miss is again the door frame of `ss404`.
- I took no screenshots. Nothing that is drawn was changed, and no claim here is about the picture.

## Tests and gates

| Gate | Result |
|---|---|
| `AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | the full run built 260 of 265. The other 5 (Rust comparison tools) search the text of `Sector.cs` and no longer found it; I updated `tools/rs-dock-oracle/prepare.py`, and those 5 now build. I did not repeat the full run. |
| New tests, with the changed station tests | 93 passed, 3 times alone |
| P928 goldens | 10 passed, 3 times; nothing renewed |
| Fast suite, once | 20,484 cases, **7 failed**, 9 not executed, 69 slower than the limit |
| Training without a window, once | 423 passed, 1 skipped |
| Training lessons that dock, in a window, once | mission 2 in Classic and Modern 2 of 2, First Flight 4 of 4. The lessons that never dock were not run. |
| `scripts/parity-scorecard.py`, glossary links | clean |

The runner reports the fast suite as FAIL, for the failures and for the slow tests on a busy machine. Of the seven failures:

- **Two were caused by this change**, both in `P656cFinaleLiveTests`. The test parked a ship in front of the door, touching
  nothing, and waited for it to dock. Native would not dock it either. The ship now flies in; 3 of 3 pass.
- **Five are in `docs/TEST_FLAKES.md` already.** Two are picture checks that fail every time; the other three pass alone.
  One of these is a miner that never gets home, so I looked further: the test's station stands among random rocks, and
  sometimes a big one overlaps it. It gets stuck as often on the old code (4 of 280 each), and never without those rocks.

I also ran the live tests that dock, launch or buy, because the fast suite leaves them out. Those that fail are not from this
change: a bot conquest match and eight cases of `P682NextMatchCombatLiveTests` fail on the old code too, and one buying test
fails now and then with a known colour error. Three cases of `P694` (many stations dying at once) also fail on both.

## What still needs a person

1. **Decide whether the client should work out its own bounce**, as native does. It is the real cure for the late
   correction, for rocks and enemy stations too. I recommend it as the next task.
2. **Fly it once on a real connection**: scrape the own base, miss the door by a little, listen for the crunch.
3. **The shield ellipse** for all bodies, if exact native hit shapes are wanted.

## Notes on the brief

- `docs/REVIEWED_PARITY*` does not exist. The rule is now row SIM-0869 in `docs/parity/sim-rules-matrix.csv`, with a note
  on SIM-0666.
- There is no list named "known differences" for the Rust server. The line is in
  `docs/plans/rust-server/ledger/changes.csv`. The Rust server itself is unchanged. `tools/rs-dock-oracle/check.py`, run by hand, compares it with
  the C# docking and should now report differences; I did not run it, and left its recordings and stored hash as they were.
- `docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no OS1 task. The nearest pillar is P6, native damage rules.
- `docs/PORT_ADDITIONS.md` has no new row: everything here is native behaviour. No server option was added.
