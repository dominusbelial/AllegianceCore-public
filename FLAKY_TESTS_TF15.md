# TF15 — two tests that fail now and then

Small job: no fast suite, no bot matches, no `tools/build-tools.sh`, no AOT publish. Only
`tests/Allegiance.Core.Tests` was built (0 warnings, 0 errors), and only the named tests (plus the
company batches below) were run. Evidence: `~/allegiance-evidence/TF15/`.

## 1. `GameOverPlayersWireTests` read the live-ship table before the server had filled it

### What changed

The test file read `server.Ships` at ten places straight after a client-side `PumpUntil` (a bot's
`ShipAssignment`), which says nothing about the server's own table. All of them now wait for the
server's state first, through one helper:

- `tests/Allegiance.Core.Tests/GameOverPlayersWireTests.cs:93` — `ServerSeat(server, shipId, max)`
  pumps until `server.Ships` holds that ship id, asserts it arrived, and returns the seat.
- `:101` — `PlayerScoreOf` uses it (covers every score call: `:210-219`, `:288-292` and the
  seat-time call inside the `Seat` harness).
- `:250` — the elimination test's `aceSide` read.
- `:410-416` — the multi-mission test now waits for all three seats before `peersA`/`Single`.
- `:417-420` — the mission-A capturer.
- `:494-499` and `:537-542` — the six reads of the rejoin test (before firing, after the rejoin),
  including the two `firstSeat`/`secondSeat` captures.

No assertion was weakened or removed; the reads now name the same quantities and one assertion was
added (the server must hold the seat, or the test fails with that message instead of
`InvalidOperationException`/`First`).

### Why

`server.Ships` is `_peerShips.Values` (`src/Allegiance.Server/Server.cs:1019`), filled by
`CompleteJoinAndLaunch` (`src/Allegiance.Server/Server.Lobby.cs:5122`) and registered before the
join burst is sent (`:5003-5006`). So the client-side assignment normally arrives after the table
entry, and the wait costs nothing when it does.

### Verification

- The class alone, 3 of 3: 6 tests pass each time (`final-gop-GameOverPlayersWireTests-{1,2,3}.log`).
- In the company batch (below), 80 of 80 runs held the class green — before and after the change.
- I could not reproduce TF14's failure here either. With a temporary counter on the wait, the seat
  was always present on the first check (0 ticks) over 80 company runs x 6 tests (~480 reads), so
  the window TF14 describes did not open on this machine. The change removes the dependence
  anyway, and the new assertion would report it loudly if it ever does.

## 2. `MissileBroadcastTests.Directly_fired_missile_broadcasts_create_to_teammate_and_destroy_to_whole_mission`

### What ends the missile: a hit on a generated asteroid

Not its lifetime, not a clock, and not a wrong message. The server's own destroy line
(`src/Allegiance.Server/Server.Combat.cs:451`) printed **`hit`**, never `expired`, for the early
ends; the id always matched a missile the test had launched. A temporary trace in
`Sector.ResolveCombatCollision` named the body each time — always an asteroid:

| Failing run | Destroyed at | Body hit |
| --- | --- | --- |
| `trace3-run-57` | 1,664 m of 1,848 m | asteroid 54, r 367 |
| `trace3-run-61` | 1,155 m | asteroid 68, r 334 |
| `trace3-run-69` | 1,294 m | asteroid 57, r 313 |
| `before80-run-63` | 1,386 m | `hit` (no trace in that build) |
| first sample | 832 m | `hit` |

The rocks are real, native behaviour: the map file authors none (mapview reads `XXV_simple.igc` as
0 asteroids, while the boot line reports 321 asteroids), and mission generation draws the rocks per
boot — native populates every empty cluster
(`Igc/missionigc.cpp:4048` -> `PopulateCluster` -> `CreateAsteroid`, placement `Igc/common.cpp:2803-2893`);
the port does the same in `Mission.PopulateFileMap` (`src/Allegiance.Core/Model/Mission.FileMap.cs:42`,
`src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1241-1264`) with a seed drawn at boot
(`src/Allegiance.Server/Server.Lifecycle.cs:1592-1603`, the `map file seed=N (drawn)` line). A
missile that flies into one dies there (native `Igc/missileigc.cpp:468-473,512`; port
`src/Allegiance.Core/Model/Sector.cs:2778-2806`, destroy raised at `:2851-2852`). The launch line
out of the station is fixed by the undock kick, so whether a rock sits on it is pure luck of the
boot and of the dispersion draw. **This is not a fault in `src/`**: nothing in the game's rules is wrong.

### Fix

`tests/Allegiance.Core.Tests/MissileBroadcastTests.cs:154-169` — the fixture clears the shooter's
sector of its drawn rocks before firing, with the rule cited above. The test measures the expiry
broadcast, not a collision; every assertion stays exactly as it was.

### Verification (same batch, same size, before and after)

Batch = `MissileBroadcast + ProjectileBroadcast + MissileLifetimeQueue + MissileCombat +
GameOverPlayers`, one process, 4 copies side by side, 16 cores, load average 3.9-5.7.

| | Runs | This test |
| --- | --- | --- |
| Before (`before80-run-*.log`) | 80 | **1 fail** (run 63: "got 1386.3522 m", `hit`) |
| Before, trace builds (`trace3-*`) | 80 | **3 fails**, each body named |
| After (`after-run-*.log`) | 80 | **0 fails**, and 0 asteroid contacts by its missiles |
| Alone, 3x (`final-msl-*`) | 3 | pass / pass / pass |

### Found on the way (one line each)

- `MissileCombatTests.Cross_side_missile_against_a_mounted_shield_absorbs_then_leaks_exactly_like_a_weapon`
  failed 2 of 80 before and 1 of 80 after the change (10-13 s runs, `Assert.Equal` on a fraction):
  an unrelated ledgered-class flake, not touched.
- `BotFlightTests.cs:396-401` (`PumpForShip`) has the same read-before-state shape; other file, not changed.

## What I did not check

- No fast suite, no Live/perf tiers, no bot matches, no AOT publish (the brief replaces the gate).
- Issue 1 was not reproduced failing, before or after (nor was it by TF14); its fix is the wait, and
  the wait's cost was measured, not its repair of an observed failure.
- Only the classes above were run. Other suites that use `XXV_simple.igc` and fire along a free line
  could in principle meet the same rock, but I did not scan the suite for them.
