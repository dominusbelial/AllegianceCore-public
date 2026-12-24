# TF17 — the missile that died 1.25 m from the launcher, and a read that now waits

Small job: no fast suite, no bot matches, no `tools/build-tools.sh`, no AOT publish. Only
`tests/Allegiance.Core.Tests` was built (0 warnings, 0 errors, before and after removing a temporary
diagnostic), and only the named tests plus the company batches below were run.

## 1. `MissileCombatTests.Cross_side_missile_against_a_mounted_shield_absorbs_then_leaks_exactly_like_a_weapon`

### Which assertion fails, and why

Reproduced first, before any change: the company batch (`MissileCombat + MissileBroadcast +
ProjectileBroadcast + MissileLifetimeQueue + GameOverPlayers`, one process, 4 copies side by side) run
**240 times** (80 + 160). **2 failures, both in this class**:

- the named shield test (`before2-run-118`): `Assert.Equal() Failure` at the old line 363 —
  `Expected: 0.733, Actual: 1`. The shield never dropped, so the wait before it
  (`PumpUntil(ShieldFraction < 0.998f, 6000)`) had returned because its **tick limit ran out, not
  because the hit came** — the test never checked.
- its sibling `Cross_side_missile_impact_deals_computed_hull_damage_and_broadcasts_destroy_to_same_side_peer`
  (`before2-run-108`): `Assert.True(enemy.Fraction < fraction0, "cross-side missile must actually hit
  the enemy")` (old line 310) — same shape: the wait ran out.

Why the missile never arrived: it **died on a drawn asteroid a few metres from the launcher**. The
server's own lines name it — run 118: missile fired at `Z = -4.66`, then `missile 5515 hit ->
MISSILE_DESTROYED(83) pos ... Z = -5.91` (1.25 m later), while the enemy sat at `Z = -45`
(gap = 0.3·speed·lifespan = 45 m); run 108: `hit` at `Z = -4.7` against a 30 m gap. In the firing
sector the only bodies a missile can strike there are the drawn rocks: the ships are at the origin
and at −gap (the launcher self-guard excludes the shooter; `Sector.cs:2465`), the stations are in the
home clusters, warps are not collidable, and the NPC miners are docked in other clusters. A missile
that flies into a rock legitimately ends there (native `Igc/missileigc.cpp:468-473,512`; port
`src/Allegiance.Core/Model/Sector.cs:2768-2852`, destroy raised at `:2852`, logged at
`src/Allegiance.Server/Server.Combat.cs:451`). **This is not a fault in `src/`.**

The other two suspects are ruled out:

- **Shield recharging between the hit and the read**: no. Regen is unconditional every tick
  (`Ship.UpdateShield`, `src/Allegiance.Core/Sim/Ship.cs:6113-6126`, called from `OnUpdate` at
  `:10190`), but the models loop that runs it (`Sector.cs:1092-1105`) **precedes**
  `ResolveCombatCollisions` (`Sector.cs:1130`) inside the tick, and the pump reads immediately after
  the tick that carried the hit; `TickSim` advances the sim clock by a fixed period
  (`Server.Lifecycle.cs:1880`), so no extra tick — and no regen — can slip in before the read.
- **The missile ending somewhere else**: that is exactly what happens — it ends on a rock, not on the
  enemy (above).

The rocks are drawn per boot: `XXV_simple.igc` authors none and every boot populates the empty sectors
(`Server.Lifecycle.cs:1592-1603`, the `map file seed=N (drawn)` line;
`MissionMapGenerator.PopulateFileMapAsteroids`, `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1241`).
Placement (`RandomAsteroidPosition`, `MissionMapGenerator.cs:1437-1474`) keeps rocks away from warps,
stations and each other — **but nothing excludes the test's origin**, where `SeatThree` places the
ships. A temporary 30-boot diagnostic (since deleted) measured the nearest rock's clearance to the
launch line at 136-976 m across boots — consistent with a ~1% hazard; the two failures are the boots
where a rock sat on the line itself.

### Fix

- `tests/Allegiance.Core.Tests/MissileCombatTests.cs:240` — `SeatThree` clears the drawn rocks
  before any test fires, with the shared `EmptySpace.ClearRocks` (review; the delegate had written the loop out). This covers **all four** live tests in the class — the sibling
  failed the same way in run 108, so fixing only the named test would have left a known failure.
- `MissileCombatTests.cs:361-365` and `:377-379` — the shield test's two waits now assert the wait
  ended because the hit came (`n < max || predicate`), so a future timeout fails with a named message
  instead of a stale fraction. The brief was right that the waits did not check.

No assertion was weakened, removed, or given a wider tolerance.

### Verification (same batch, same size, before and after)

| | Runs | This class |
| --- | --- | --- |
| Before (`before-run-*`, `before2-run-*`) | 240 | **2 fails** — the named shield test (run 118, `Expected 0.733 / Actual 1`) and its sibling (run 108) |
| After (`after-run-*`) | 240 | **0 fails** in this class (one unrelated fail, §3) |
| Alone, 3× (shield test; sibling + `BotFlightTests.Two_bots_get_distinct_ships_and_fly_independently`) | 3 | pass / pass / pass |

## 2. `BotFlightTests.PumpForShip`

`PumpForShip` (`tests/Allegiance.Core.Tests/BotFlightTests.cs:396`) read `server.Ships` straight after
the client-side `PumpUntil(ShipAssignment)` — the same read-before-state shape TF15 fixed in
`GameOverPlayersWireTests`. It now waits for the server's own table and asserts the ship arrived
(`BotFlightTests.cs:396-408`), mirroring `GameOverPlayersWireTests.ServerSeat`
(`GameOverPlayersWireTests.cs:93-98`). **The brief is stale here**: `ServerSeat` already does the wait
— TF15 added it (`FLAKY_TESTS_TF15.md` §1) — so only `PumpForShip` needed the change.

Not reproduced failing in the 480 batch runs (the window did not open here); the change removes the
dependence, and the new assertion would report it loudly if it ever does. The only caller,
`Two_bots_get_distinct_ships_and_fly_independently`, passed 3 of 3 alone.

## 3. Asteroids — other tests that fire along a drawn map's line

Scanned: every test file that fires and uses a file map. `file:line` — clears its path?

- `ProbeCombatLiveTests.cs:261, 311, 319, 362` — already cleared, by `EmptySpace.ClearRocks` in `SeatThree`. (Corrected in
  review; the first version of this report missed the call.)
- `StationCombatLiveTests.cs:253` (`AimAndFire` `:249-254`, `FireGap` ≤ 170 m at `:108-109`) — fires at
  a station. No clear needed: rock placement keeps rocks ≈1100 m+ from every station
  (`MissionMapGenerator.cs:1444-1470`), far outside the short line.
- `StationUnderAttackAlertLiveTests.cs:216` — same station shape. No clear needed (same reason).
- `SideEliminationLiveTests.cs:440` (`AimAndFire` `:433-442`; `FireGap` `:111-112`) and `:526` — fire
  at restart stations. No clear needed (same reason).
- `MissileLifetimeQueueTests.cs:67` — does not clear, but needs none: it asserts stream ordering and
  the missile's removal (`:97-99`), not its terminal event; a rock would change the end position,
  not the asserted property.
- `P1030NormalClientFireLiveTests.cs:113` — asserts the missile appeared and the magazine decremented
  (fire-time); the missile's fate is irrelevant. No clear needed.
- `SC1SkillTelemetryTests.cs:53` — asserts skill counts at fire time. No clear needed.
- `P1139CombatServerLiveTests.cs:185` — the lurker missile is motionless (`InitialSpeed = 0`, no path);
  the kill round spans 1 m. No meaningful path. No clear needed.
- `P467SideGaWeaponOutputTests.cs:223` — `Mission.Assemble` missions draw no rocks (`PopulateFileMap`
  is server-side only, `Mission.FileMap.cs:36-42`); its live E2E pins `MapSeed = 1` against exactly
  this hazard (`:466-469`). No clear needed.
- `P863bSurgeBudgetTests.cs:44` — clears every sector's rocks in setup. Already cleared.
- `AsteroidCombatLiveTests.cs` — fires at rocks by design and manages them itself. N/A.
- `WarpBombTests.cs` — plants missiles at warps; never fires along a line. N/A.
- `MissileBroadcastTests.cs:154-169` — cleared by TF15. `MissileCombatTests.cs:240` — cleared by
  TF17 (§1).

Not scanned: generated-map tests and the rest of the suite (out of scope; noted below).

## Found on the way (one line each)

- `GameOverPlayersWireTests.Rejoined_player_accumulates_time_across_stints_in_roster` failed **1 of the
  480** batch runs (`after-run-116`): TF15's `ServerSeat` wait (`:93-98`) timed out because the awaited
  ship (8098, Bee's) was removed mid-wait — the log shows `[quit] ship 8098 left mission (reason
  LinkDead)` — a separate, rare, pre-existing flake in a class this job did not touch; it passes 3 of 3
  alone; the LinkDead mechanism was not investigated.
- The destroy log (`Server.Combat.cs:451`) says `hit` but never names the body; both TF15 and this job
  had to add temporary traces to identify it. A permanent target field would make this failure class
  self-explaining.
- `P467SideGaWeaponOutputTests.cs:466-469` already pins `MapSeed = 1` for exactly this hazard —
  corroboration that the drawn-rock class is known.

## What I did not check

- No fast suite, no Live/perf tiers, no bot matches, no `tools/build-tools.sh`, no AOT publish (the
  brief replaces the gate).
- The named shield test did not fail in the first 80-run batch (0/80); both before-failures came from
  the larger 240-run set. The rates are small and machine-dependent (this box ran at load 8-17).
- Generated-map tests and the rest of `tests/Allegiance.Core.Tests` were not scanned for the hazard.
- The LinkDead mechanism behind the one after-batch `GameOverPlayersWireTests` failure.
