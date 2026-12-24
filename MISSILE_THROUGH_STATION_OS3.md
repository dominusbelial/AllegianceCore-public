# OS3 — a missile no longer flies through a station

Base: `b855f3bef` (OS1 and OS2 are in it). Nothing is committed.

## What a player notices

- **In a normal game with the original artwork: nothing, most likely.** All 81 station types of the core have their own collision shape,
  and with a shape no missile was lost, before or after (62,860 shots).
- **Where a station's shape is missing, the server tests it as a plain ball.** There about 1 to 7 of 100 straight shots with an
  accelerating missile flew through the station and did nothing. Now none does. The missile ends at the surface, and the blast is drawn there.
- **Shots from right in front of such a station** always went through if fired less than one step away. They hit now, guns included.
- **Launching is as before.** A round fired from inside a station still gets out without blowing up against it.
- **The test that failed now and then** (`SideEliminationLiveTests`) used such a ball. It failed in 4 of 20 runs before and in none of 20 now.

TF12 said a real player could lose a missile this way at any station. My measurements do not support that; see the next section.

## The cause, checked again

My own trace on the old code (missile type 8, station as a ball of radius 40, start 129 of 400):

| Step | Surface ahead | Speed | Stretch checked | Stretch then flown |
| --- | --- | --- | --- | --- |
| 12 | 3.713 | 74 | 3.700: no touch | 3.850, because it had gained speed |
| 13 | -0.137, already inside | 77 | touch at time 0, thrown away by the P125 guard | flies on and out at the far side |

TF12's mechanism is right. The unchecked gap is acceleration × step²: 0.15 units for this missile, 0.25 for the strongest one tried.

**What TF12 left out:** the guard asks for a touch at time 0. A real collision shape reports a touch at the start of a step a little later than 0, so the
guard never caught those. Only stations tested as a ball lost missiles: missing artwork, or a station made up by a test.

## Native against ours

| Question | Native | Ours |
| --- | --- | --- |
| When does the missile gain speed? | Before the sweep: `Allegiance/src/Igc/missileigc.cpp:367-419`, called from `Allegiance/src/Igc/clusterIGC.cpp:239-251` | After it: the next step is swept with the old speed |
| Which stretch is swept? | Position + new speed × time: `Allegiance/src/_Utility/HitTest.cpp:14-110` | Position + old speed × time |
| Where does it move to? | Exactly the end of the swept stretch: `Allegiance/src/_Utility/Utility.h:878-882`, `Allegiance/src/Igc/clusterIGC.cpp:344` | A little farther |
| A touch at time 0? | A hit like any other: `Allegiance/src/_Utility/HitTest.cpp:155`, `Allegiance/src/Igc/missileigc.cpp:423-513`, `Allegiance/src/Igc/projectileIGC.cpp:161-230`. Only the launcher is left out (`missileigc.cpp:99`) | Thrown away at a station (P125); a hit everywhere else |

**Is native free of this gap? Yes, by its code:** it sweeps exactly the stretch it flies. I read the code; I did not run native.
Both halves of our fault, the order and the guard, are ours.

## The repair, and why this one

The guard now lets a round through only if it was **launched inside that station and has not been outside it since**
(`InsideSinceLaunch`, `src/Allegiance.Core/Model/Sector.cs`). A round that flew in is a hit. No shape or tolerance grew.

The other candidate, sweeping the stretch really flown, is closer to native. But it can move the moment of any hit by an accelerating missile, on
every target, and so could change the recorded matches. The guard changes only touches that used to be thrown away. It also covers three things a longer sweep ahead would not:
uneven steps, launches right at the surface, and gun rounds. The price: such a hit comes one step (0.05 s) late, at most 0.25 units
past the surface at the server's even steps. Native's full order already exists here as an experiment, `sim.nativeCollisionQueue`, off by default; it lost none either.

## Shots, before and after

400 starting distances spread over one step; "lost" means it flew through. Every shot in these tables should hit.

| Missile | Ball 40, straight | Ball 423, straight | Both balls, slanted or grazing | Platform 25 and Garrison 423, real shapes, all three angles |
| --- | --- | --- | --- | --- |
| Nerve Gas, slow (28) | 3 → 0 | 3 → 0 | 0 → 0 | 0 → 0 |
| EMP, the test's (8) | 12 → 0 | 12 → 0 | 0 → 0 | 0 → 0 |
| Dumbfire, strongest acceleration (32) | 26 → 0 | 26 → 0 | 0 → 0 | 0 → 0 |
| Hunter 3, homing (24) | 9 → 0 | 13 → 0 | 0 → 0 | 0 → 0 |
| Lightning, fast, constant speed (81) | 0 → 0 | 0 → 0 | 0 → 0 | 0 → 0 |

| Harder cases | Lost, before → after |
| --- | --- |
| Ball 40 with shields up (8) | 12 → 0 |
| Ball 40, uneven steps of 0.05, 0.07 and 0.04 s (8) | 116 → 0 |
| Launched less than one step from ball 40 (8, and 81) | 400 → 0, and 400 → 0 |
| Gun round, ball 40, within two steps of the muzzle | 102 → 0 |
| Gun round, ball 40, two to six steps away | 4 → 0 |
| All of these at the Garrison's real shape, shields apart (not run) | 0 → 0 |
| With `sim.nativeCollisionQueue` on | 0 → 0 |
| All 81 station shapes, 26 directions, 3 missiles, 62,860 shots | 0 → 0 |

No missile hit without touching. In uneven steps a hit can come up to 2 units late; a Lightning launched right at a ball ends up to 44 units inside.

**Rounds fired from inside:** 16 cases of 600 rounds, output identical before and after, byte for byte.

## The same gap elsewhere

| What | Result | Done |
| --- | --- | --- |
| Missiles from 60 units at rocks, probes and ships | 0 of 400 lost, before and after. They have no such guard, so the hit comes a step late, by up to 0.25 units | nothing needed |
| Mines | Missiles ignore minefields here, and in native's normal rules (`Allegiance/src/Igc/missileigc.cpp:444-447`; its experimental branch has an exception for special mines, `:434-442`) | nothing needed |
| Shielded stations | same fault, same repair | repaired |
| Gun rounds at stations | constant speed, but lost near the muzzle through the same guard | repaired |
| Ships from rest at full throttle at stations and rocks | 400 of 400 turned back in each of five cases, 0.00 past the surface | nothing needed |
| **Rounds fired point-blank at small targets** | Lightning at a probe less than one step away: 291 of 400 pass; at a scout: 254. Gun round within two steps: 53 at a probe, 36 at a scout | **not repaired** |

The last row has another cause: the first stretch after launch is not swept. Native does sweep it, with a delayed start
(`Allegiance/src/_Utility/HitTest.cpp:47-55`). Repairing it would make close fights deadlier, so I stopped at stations, as the brief says.

## The real window

The real client on a real server in one process, software GL, the Garrison's shape switched off so that it is a ball.

| Build | Window | HUD | Client drew the missile last | Blast | Server |
| --- | --- | --- | --- | --- | --- |
| old | 1920x1080 | Classic | 103.86 m past the surface, still flying | none | still flying |
| new | 1920x1080 | Classic, Modern | 2.94 m before the surface | shown | hit, 0.01 m past the surface |
| new | 800x480 | Classic, Modern | 2.94 m before the surface | shown | hit, 0.01 m past the surface |

Picture: `docs/reports/OS3_assets/old_above_new_below.jpg` (old above, new below; on its way, at the touch, a second later). I looked at the captures.
The Modern 1920x1080 one missed the short blast; there only the log shows it. No client code changed.

## Cost

200 missiles in one sector, best of 25 runs, repeated in turn on a busy machine: about 57 µs a step before and 34 to 60 µs after in the open;
56 to 72 before and 55 to 92 after with all of them inside a ball. The spread is the machine's noise; I see no clear difference, but a small cost in
the second case cannot be ruled out. Memory per step is the same, 4,596 and 19,060 bytes: the repair allocates nothing.

## Gate

| Check | Result |
| --- | --- |
| Build of `AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 283 tool projects built, 42 min on a crowded machine |
| New tests (17 cases), 3 times alone | 3 of 3. On the old code 11 of the 17 fail |
| `SideEliminationLiveTests` (5 cases), 20 times alone | old code: 4 runs failed. New: 20 of 20 pass |
| Recorded values: `P1189ModeOffPinTests`, `P1168bReturnPinTests`, `MA042RecordedTrafficTests`, 3 times | 3 of 3. No recorded value changed, none taken again |
| Flight goldens and P928, 3 times | 3 of 3 |
| One fast suite, 21,037 cases, 23 min | **6 failed**, 9 not run, 72 over the time limit of 17.6 s; none of these are OS3's |
| Parity table, glossary links | clean |
| `scripts/publish-guard.sh` | **not run**: it checks commits and there is none. I searched the new text for home paths and the e-mail address: none |

The six failures, three times alone each; the tests were all listed before in `docs/TEST_FLAKES.md`:

| Test | Alone |
| --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows…`, 1920, Classic and Modern | fail 3 of 3; the picture mismatch known since before OS1, same two sums |
| `MissileTrackWarningLiveTests.EnemyMissileHomingOnLocalShip…` | pass 3 of 3 |
| `P1051ResumeAuthenticationTests.Valid_WS_resume…` | pass 3 of 3 |
| `P909TrainingBindingsTests.Key_gate_commander…` Classic | pass 3 of 3 |
| `P1100RenderSnapshotTests.Receive_transitions…` | pass 3 of 3; listed until now only as slow, this time it was cancelled after 41 s |

## What still needs a person

1. **Say yes or no to the repair**, and to the P125 exemption itself. Native has no such exemption; it is recorded in `docs/PORT_ADDITIONS.md` as not yet approved in this form.
2. **Decide about point-blank shots at ships and probes** (table above). A repair changes close fights and needs its own task.
3. **Decide about the quarantine mark** on `SideEliminationLiveTests.Eliminating_side2_sends_side_only_gameover_to_it_alone`. It passed 20 of 20, but I left the mark: it is a test gate.
4. **Look at the picture before committing it**: it shows original artwork, like the captures of earlier reports. The publish guard will stop at it until `ALLOW_MEDIA=1` is set.

Also seen, not touched: a missile's launch jump can put it inside a ball-shaped station from outside; it then counts as launched inside and passes, as before.

**The plan** (`docs/plans/MODERN_ALLEGIANCE_PLAN.md`) has no task for this. The nearest pillar is P6, Damage; I found nothing there that the code contradicts here.
The Rust server is frozen; a search found no such guard in it. The ledger row is marked outstanding.

**Tools:** `tools/os3-missile-lab` (`trace`, `shots`, `shapes`, `inside`, `ships`, `cost`), `tools/os3-window-proof`.
**Tests:** `tests/Allegiance.Core.Tests/OS3MissileThroughStationTests.cs`.
