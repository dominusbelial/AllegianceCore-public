# P1139 — Combat parity: blasts, gunners, missiles, warp bombs, pods, loot, kill credit

Lane: `hermes/p1139` worktree. Base: **`base/p1139`** =
`134b28a1d Merge P1141: drone order parity (accepted slot cascade in multiplayer, D-01..D-15)`.

Start: 2026-12-14T06:35:39-05:00
End: 2026-12-14T10:31:00-05:00

Native source: `/srv/corpus/Allegiance/src` (read-only), artwork `/srv/corpus/Artwork`
(`local.env`), as the brief directs. No commits, no pushes, no stash; changes left in the
working tree.

## Brief items

| Item | Status | Evidence (actual runs) |
|---|---|---|
| B-02 projectile expiry blast + same-tick impact = double blast | done | `P1139CombatParityTests.Round_expiring_and_impacting_in_one_tick_blasts_once` — new code: `P1139-B02: bystander took 1 blast(s) … fraction 0.995`; pre-fix the same test fails (impact blast **+** burnout blast). 3× alone green. |
| B-04 turret gunner not launcher; parent not excluded from hits | done | `P1139CombatParityTests.Turret_round_is_launched_by_the_gunner_and_never_hits_the_carrier` (`launcher = gunner`, `no-hit = carrier`, carrier takes no damage); pre-fix the launcher was the carrier → fails. 3× alone green. |
| B-05 missile launch dispersion and forward offset | done | `P1139CombatParityTests.Missile_launch_scatters_inside_the_cone_and_starts_ahead_of_the_ship` + `Zero_dispersion_missile_flies_exactly_along_the_ship_forward`; live `MissileBroadcastTests` spawn assertion. Pre-fix: `Assert.InRange(9.5–20.5)` fails (spawn distance 0, no scatter). 3× alone green. |
| B-06 warp bomb damages probes/stations/asteroids | done | `P1139CombatParityTests.Warp_bomb_missile_deals_no_damage_to_a_non_warp_body(probe/asteroid/station)`. Pre-fix: probe/asteroid fraction `1.0→0.0`, station `2.0→1.56`. 3× alone green. |
| B-07 round created at now but positioned at _nextFire | done | `P1139CombatParityTests.Round_clock_and_expiry_start_at_the_fire_instant`; pre-fix `round must be clocked at its fire instant (4 vs 5)`. 3× alone green; `CombatWeaponFiringTests` + `TurretGunnerFiringTests` updated to the native clock (rounds are clocked at `CreateObject(m_nextFire)`). |
| B-08 pod spawns at impact point, native at victim position | done | Core seam: `P1139CombatParityTests.Kill_event_p1_is_the_victim_point_not_the_round_impact_point` (pre-fix p1 = the round's point `(0,0,-2.89)`). End-to-end: `P1139CombatServerLiveTests.Kill_by_a_real_round_ejects_at_the_victim_and_clears_hunting_missiles` — `pod at (0,0,0) vs victim (0,0,0) Δ 0.00 m`; pre-fix `off by 14.63 m` (= hull radius). 3× alone green. |
| B-09 loot roll excludes cargo | done | `KillShipLootDropTests.Kill_loot_rolls_cargo_hold_parts_too` — `cargo part 24 (amount 400) dropped 11/40 kills (~1-in-5)`; pre-fix 0 drops in 40 (fails). 3× alone green. |
| B-10 legacy mine pass hits allies | done | `P1139CombatParityTests.Legacy_mine_pass_ignores_an_allied_ship` (pre-fix the allied ship took damage). 3× alone green. |
| B-12 missile retarget should reset lock to 1 | done | `P1139CombatParityTests.Chaff_spoof_retarget_resets_the_missile_lock_to_one` (`0.25 -> 1.0`); pre-fix stays 0.25. 3× alone green. |
| B-13 kill credit chosen in ReceiveDamage; out-of-bounds kill awards no killer | done | `P1139CombatServerLiveTests.Null_launcher_death_still_credits_the_top_damage_dealer` — `NULL-launcher death credited ship 8097 (top damage dealer), score kills 1`; pre-fix `BKillCredit=false`, no killer. `P1108EnvironmentalDamageTypeTests` bounds/priorAttacker row re-derived (was asserting the pre-fix "bounds pass NULL" rule). 3× alone green. |
| Extra X ejection clears missiles targeting the ejected ship | done | Same live test: `Assert.Null(lurker.Target)` after the eject; pre-fix the missile still hunted the podded ship. 3× alone green. |
| B-11 ruling documented | done (behaviour unchanged) | Ruling comment at `Sim/Missile.cs` activation + expiry (`_timeReady = now + ReadyTime` note and the `OnUpdate` branch) citing FedSrv.CPP:5499, missionigc.cpp:3369, missileigc.cpp:95-104,354-369, appmsg.cpp:1584-1595; parity records updated in `docs/parity/sim-rules-matrix.csv` (SIM-0075 `notes`) and `docs/parity/p867-onappmessage.csv` (SIM-0594 `classification_or_difference`), both marked "documented deviation, ruling 2026-12-13". |

### Native classification (one line each)

- B-02 — **native design**: one explosion object per projectile (`m_pExplosionData`), re-timed/
  re-positioned by `HandleCollision`, applied once at the end of the cluster update.
- B-04 — **native design**: `SetGunner` makes the gunner the round's launcher and excludes the
  gunner's parent from its hit test.
- B-05 — **native design** (client-authoritative launch pose): cone dispersion plus the
  `InitialSpeed·random(0.1,0.2)` forward offset in `clintlib.cpp`.
- B-06 — **native design**: a warp bomb only ever detonates a warp; any other contact still kills
  the missile without damage.
- B-07 — **native design**: `CreateObject(m_nextFire, ...)` — the round's clock is its fire instant.
- B-08 — **native design** (argument frame): `ReceiveDamage(position2, position1)` makes
  KillShipEvent's `p1` the victim's point, which is where the pod is placed.
- B-09 — **native design**: `GetParts()` includes cargo-hold parts.
- B-10 — **native design** (`#ALLY` fix): `!AlliedSides(side, mineSide)`.
- B-12 — **native design**: `SetTarget` resets `m_lock = 1.0`.
- B-13 — **native design** (server re-derivation): KillShipEvent re-reads the damage-track leader,
  so NULL-launcher deaths still credit the top dealer.
- Extra X — **native design**: `FedSrv.CPP:11925-11932` clears every missile hunting the ejected ship.
- B-11 — **native bug** (the server counts readiness twice); the port follows the native client
  (ruling: keep one R).

## What changed

Source (native `file:line` cited in every comment):

- `Sim/Projectile.cs` — B-02: the burnout blast is queued (`_expiryBlast`, native
  `m_pExplosionData`, `projectileIGC.h:97`) and resolved by the sector at the end of the tick;
  `PendingExpiryBlast` / `ClearPendingExpiryBlast`; B-04 `LaunchNoHit` (the `SetNoHit(parent)` body).
- `Model/Sector.cs` — B-02 `_pendingExpiryBlasts` + `ResolvePendingExpiryBlasts` after the
  collision/mine passes (`clusterIGC.cpp:361-480`), `ConsumeExpiryBlast` on every impact,
  `ResolveExpiryBlastsIfIdle` for a model ticked outside the sector loop; B-04 the `LaunchNoHit`
  self-guard; B-06 `TryConsumeWarpBomb` shared by the ship/probe/station/asteroid branches (after
  the P125 spawned-inside guard and the probe's own-round pass-through); B-08 the
  `ReceiveDamage(position2, position1)` frame; B-10 `Mission.AreSidesFriendly` in the legacy mine pass.
- `Sim/Weapon.cs` — B-04 launcher = `_gunner ?? _ship`, `LaunchNoHit = _gunner?.ParentShip`;
  B-07 `CreateObject` time = `_nextFire`.
- `Sim/Ship.cs` — B-05 launch dispersion (right/up draws, renormalized) and the
  `InitialSpeed·random(0.1,0.2)` forward placement in `FireMissile`.
- `Sim/Missile.cs` — B-12 `Target` setter resets `LockFraction` to 1 (the lost-target clear writes
  the backing field, as native's raw `m_target = NULL`); B-11 ruling comments.
- `Server/ServerHost.cs` — B-13: the native kill-credit re-derivation at the site seam
  (`FedSrv.CPP:11644-11654`), before the hook.
- `Server/Server.Combat.cs` — Extra X clears every missile targeting the ejecting ship before the
  hull swap; B-09 cargo-hold parts roll in the kill loot.

Docs: `docs/IN_SPACE_EJECT_P107.md` (withdraws the "structural no-op" note and records B-08's p1
frame), `docs/parity/sim-rules-matrix.csv` (SIM-0075), `docs/parity/p867-onappmessage.csv`
(SIM-0594) — B-11 ruling; LF endings verified (`grep -c $'\r'` = 0).

Tests:
- new `tests/Allegiance.Core.Tests/P1139CombatParityTests.cs` (11 domain tests),
  `tests/Allegiance.Core.Tests/P1139CombatServerLiveTests.cs` (2, `[Trait("Tier","Live")]`),
  `KillShipLootDropTests.Kill_loot_rolls_cargo_hold_parts_too`.
- updated where they encoded the pre-fix behaviour: `CombatWeaponFiringTests`
  (B-07 clock), `TurretGunnerFiringTests.Blast_weapon…` (B-07 clock),
  `MissileBroadcastTests.Directly_fired…` (B-05 spawn allowance),
  `MissileLockTests.FireMissile_lockFraction…` (Dispersion zeroed so only the lock varies),
  `StationCombatLiveTests` and `SideEliminationLiveTests` (Combo excludes warp-bomb missiles —
  B-06 makes them damage nothing), `P1108EnvironmentalDamageTypeTests` (B-13 bounds credit),
  `P906TickOrderTests.Burnout_blast…` (B-02 the blast now observes the executed velocity),
  `P993FlagOffWirePinTests` (re-pinned for B-07 only, see verification).
- P928 goldens re-generated because of B-02/B-04/B-07 (see verification).

No config default, wire format, dependency, Rust source or `tools/rs-*` was touched.

## Verification

**Gate build.** `dotnet build AllegianceCore.slnx -p:NuGetAudit=false --disable-build-servers
-nodeReuse:false -p:UseSharedCompilation=false` → `Build succeeded. 0 Warning(s) 0 Error(s)`.

**Old-code proof (fails before, passes after).** With the behavioural hunks temporarily reverted
(copies kept outside git, restored afterwards) the new tests fail: `Failed: 14` — the 11
`P1139CombatParityTests`, both `P1139CombatServerLiveTests` and `Kill_loot_rolls_cargo_hold_parts_too`
— with the messages quoted in the table above; restored code → `Passed: 14`.
Focused reverts: B-05/B-08-only revert reproduces `Assert.InRange(9.5–20.5)` and
`off by 14.63 m`; B-02-only revert gives 2 bystander blasts; B-06-only revert gives probe/asteroid
`1.0→0.0`, station `2.0→1.56`.

**New/changed tests 3× alone** (`docs/reports/P1139_assets/threex.txt`):
`P1139CombatParityTests` 3/3 pass (11/11 each), `P1139CombatServerLiveTests` 3/3 (2/2 each),
`Kill_loot_rolls_cargo_hold_parts_too` 3/3, `CombatWeaponFiringTests.Projectile_lives…` 3/3,
`P681.Projectile_crossing_blast…` 3/3, `MissileLockTests.FireMissile_lockFraction…` 3/3,
`TurretGunnerFiringTests.Blast_weapon…` 3/3, `StationCombatLiveTests` 3/3 (4/4 each),
`MissileBroadcastTests.Directly_fired…` 3/3. After the later edits: `P1108…`,
`P906TickOrderTests`, `P993FlagOffWirePinTests`, `SideEliminationLiveTests` and the P1139 suites
re-run 3× alone — see the final run log lines below.

**ONE fast tier** (`python3 tools/test-tiers/runner.py --tier fast`):
`fast: 17860 tests, 627.1s, FAIL` —
`Allegiance.Core.Tests {'Passed': 6997, 'NotExecuted': 3, 'Failed': 2}`,
`Allegiance.ClientCore.MonoGame.Tests {'Passed': 7145, 'NotExecuted': 4, 'Failed': 2}`,
all other projects green (Lobby 332, ClientCore.Tests 2665, Game.Browser 567, Update 55,
Browser 69), quarantine 17+2 passed. The 4 failures are ledgered, non-task families:
`P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920/default Classic +
Modern (this host's software-GL rasterisation, `docs/TEST_FLAKES.md`, failed identically 3/3 in
earlier sweeps), `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` and
`MissionRotationLiveTests.Finished_mission_rotates_to_fresh_notstarted_and_new_joiner_starts` —
both **pass 3/3 alone** (1.8 s / 3 s) and are ledgered intermittent/load families. The runner also
flagged 5 calibrated-limit offenders (all **passed**, load: SC2NaniteSupportTests ×2, P796,
P814b, P750); load average measured at 12.9 during the sweep.

**P928 Live goldens 3×** — first run: both fail at tick 21 (`state-discrete 29B705… → B6A6BB…`).
Isolated cause: reverting **B-02 + B-04 + B-07 together** restores `29B705…` and both goldens pass
(B-04 alone shifts the final tick's events; B-02+B-07 shift tick 21), so the goldens are re-generated
from the current trace (`P928Trace` tool, plain + `--supplemental`) and now pass 3/3
(`Passed: 2` each run, ~6 s). Frame/byte totals are unchanged by the re-pin and no wire field moved.

**P993 flag-off wire pin** — re-pinned exactly once, for B-07 only (`9FE660AE…`): verified by
reverting B-07 alone, which restores the previous `A56DEAF7…`. Frame count (2463) and byte total
(147081) are unchanged; only payload values inside the same frames differ.

**build-tools.** `tools/build-tools.sh` → `build-tools: all 220 tool projects built` (exit 0).

**AOT publish** (Server + Core changed):
`dotnet publish src/Allegiance.Server/Allegiance.Server.csproj -c Release -r linux-x64
--self-contained -p:PublishAot=true -o <lane scratch>/aot` → exit 0, native binary
`<lane scratch>/aot/Allegiance.Server` (27,329,232 B), no IL2026/IL3050 (log:
`docs/reports/P1139_assets/aot-publish.log`).

**Showcase never-parks** (`P700ShowcaseLiveTests`, 3 tests per run — the two never-parks
target tests plus the seeded batched showcase), 5 runs
(`docs/reports/P1139_assets/showcase5.log`):
1 `Passed: 3` 10 m 36 s; 2 `Passed: 3` 13 m 33 s; 3 `Passed: 3` 15 m 11 s; 4
`Failed: 1, Passed: 2` 20 m 3 s — `P924_swapped_showcase_never_parks_with_target_for_five_seconds`;
5 `Passed: 3` 12 m 4 s. 4/5 green; the one failure is the slowest run under the sweep's
host load (load average 12.9–13.0, five other lanes building/testing) and belongs to the
ledgered load-sensitive never-parks family in `docs/TEST_FLAKES.md` (the same test failed
once at an 8 m wall in the ledger and passed pass/pass/pass when isolated); the failing
run's wall time is 20 m against 10–15 m for the passing runs.

**Final 3× alone of every test edited after the first isolation sweep**
(`docs/reports/P1139_assets/final3x.log`): `Passed: 56` ×3 — `P1108…`, `P906TickOrderTests`,
`P993FlagOffWirePinTests`, `SideEliminationLiveTests`, `P1139CombatParityTests`,
`P1139CombatServerLiveTests`, `Kill_loot_rolls_cargo_hold_parts_too`.

**Domain sweep** (combat / missile / mine / chaff / turret / projectile / warp / station-combat
filters over `Allegiance.Core.Tests`): `904 passed, 1 failed` — the sole failure is
`AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity`, the ledgered load family that
passes 3/3 alone (1.8 s each).

**Repo hygiene.** `tools/check-glossary-links.py` → OK (2001 paths);
`scripts/parity-scorecard.py` → exit 0, `validated 723 rows`; no home/corpus paths in the
changed source or tests (`grep` clean); the parity CSVs are LF (`grep -c $'\r'` = 0).

## Notes / unfinished

- The P928 goldens and the P993 flag-off pin are the only goldens re-pinned; both are explained
  item-by-item above.
- B-11 deliberately keeps one activation delay (`ReadyTime`) — no behaviour change, documentation
  only, per Domingo's ruling 2026-12-13.
- Missile emission-point offset is still absent (no mounted launcher part exists in the port); the
  brief's B-05 item (dispersion + forward offset) is implemented — this is the residual structural
  gap, stated in the code comment.
- Showcase never-parks: 4/5 runs fully green (see verification); the single failure is the ledgered
  load-sensitive family, not a task regression.

## Merge note (Claude)

- Raw logs under `docs/reports/P1139_assets/` had the lane worktree's home path; replaced with `<worktree>`.
- Merged on top of P1142 (7f4460ecd). `SideEliminationLiveTests.Side_with_two_restart_stations_survives_losing_one`
  then failed 2/2 inside a 140-test batch while passing alone: B-05 scatters each launch from the
  mission RNG, which defaults to the unseeded `Random.Shared`, so the single aimed missile sometimes
  missed the station. Test-only fix: the `Combo` missile in `SideEliminationLiveTests` and
  `StationCombatLiveTests` flies with `Dispersion = 0` (same approach as `MissileLockTests`). Batch 2/2 green after.
