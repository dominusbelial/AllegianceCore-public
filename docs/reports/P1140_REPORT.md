# P1140 REPORT — Economy and resupply parity

Start: 2026-12-13 13:02 -05 (`date`)
End: 2026-12-13 15:18 -05 (`date`) — ≈2 h 16 m, inside the 4 h cap
Base: `base/p1140` = `c5c505895` "Merge P1143: desktop + browser autopilot parity (disengage keys, cloak bit)"
(`git log --oneline -1 base/p1140`)

Rust server frozen: `src/Allegiance.Server.Rust/` and `tools/rs-*` untouched. No commits, no
pushes, no stash — all changes in the working tree. No new dependencies, no wire-format or
config-default change. Port enhancements behind flags/presets untouched (no item needed one).

## Brief items

| Item | Status | Run evidence |
|------|--------|--------------|
| C-01 | done | `P1140StartParityLiveTests.Pre_countdown_players_are_zeroed_and_donate_to_the_leader_at_start` — passes on new code (3× alone: 13/13 ×3 runs), **fails on reverted code** (fail-first run below) |
| C-02 | done | `P1140EconomyParityTests.Bucket_invested_time_keeps_the_exact_fractional_millisecond_total` + `Fully_funded_90s_build_completes_at_the_cumulative_90s_mark` — pass new, fail old (fail-first run) |
| C-03 | done | `P1140StartParityLiveTests.Docked_npc_stays_docked_until_the_mission_is_started` — pass new, fail old (fail-first run) |
| C-04 | done | `P1140DockRestockParityTests.Dock_restock_successor_upgrades_a_CARGO_part` / `..._re_buys_a_missing_desired_launcher_into_an_empty_CARGO_slot` / `..._fills_empty_cargo_slots_with_fuel_and_ammo_packs` — pass new, fail old (fail-first run) |
| C-05 | done | `P1140EconomyParityTests.First_dock_recovers_effect_tech_from_a_CARGO_part` — pass new, fail old (fail-first run) |
| C-06 | done | `P1140DockRestockParityTests.Re_used_launcher_conserves_the_ships_owned_rounds` — pass new, fail old (fail-first run) |
| C-07 | done | `P1140DockRestockParityTests.Dock_restock_leaves_an_unbuyable_base_part_completely_untouched` — pass new, fail old (fail-first run) |
| C-08 | done | `P1140EconomyParityTests.Refill_successor_walk_stops_at_the_first_locked_successor` (API pin) + `P1140DockRestockParityTests.Dock_restock_does_not_jump_over_a_locked_intermediate_successor` (behaviour, fail-first) — pass new |
| C-09 | done | `P1140EconomyParityTests.Tick_mines_before_the_rocks_regrow` — pass new, fail old (fail-first run) |

## What changed (per item)

### C-01 (high) — start funds: donate-to-leader + SetMoney(0) for pre-countdown players
Native `CFSMission::StartCountdown` (FedSrv/fsmission.cpp:2004-2023) runs over every seated
ship at game start: the leader's autodonate target is cleared (`:2005-2006`), every wallet is
zeroed (`pfsShip->SetMoney(0)`, `:2015`), and every non-leader player is pointed at the team
leader (`SetAutoDonate(pfsLeader, 0, false)`, `:2022-2023`); the immediate `DoPayday`
(`fsmission.cpp:2278`) then pays through those relationships. The port only wired the
join-time P197 hook (gated on Started/Starting, Server.Lobby.cs:4018-4028), so players seated
during the pre-game hold kept any money they arrived with and never donated to the commander.
**Fix**: `Server.SeedStartWalletsAndDonations` (Server.Lobby.cs), called from
`CompleteStartCountdown` BEFORE `ApplyStartingMoneyAndInitialPayday` (wallets cleared before
the starting payout, matching native order). Members get `bSend:true` — native delivers the
relationship through the side flush + SendMissionInfo resync (`:2026,2031`) the port has no
start-time equivalent of; the per-member AUTODONATE(116) is the port's established convention
(same as the join path). Native's `SetTreasureObjectID(NA)` (`:2016`) and `SetJustJoined`
(`:2020`) have no port counterpart — noted, not ported.
Classification: **native design** (start-of-game economy reset).

### C-02 (low-med) — bucket per-tick truncation
Native `bucketigc.h:49` adds integer-ms clock deltas (`now.clock() - m_lastUpdate.clock()`),
which telescope: consecutive ticks share boundaries, so the sum is the exact integer-ms span
(≤1 ms total loss). The port truncated every tick's `(now - last)*1000` to long, losing up to
1 ms PER TICK (≈2% slow: 90 s → 91.6 s). **Fix**: `Bucket._msCarry` holds the sub-millisecond
fraction across ticks (Bucket.cs), reset on `SetTimeAndMoney`/`SetEmpty`; the `mim` money cap
(bucketigc.h:58-61) is kept unchanged.
Classification: **port bug** (native integer-clock semantics lost in translation).

### C-03 (low-med) — docked drone auto-launch before Started
Native's docked-drone auto-launch sits inside `CclusterIGC::Update`'s
`bool bStarted = GetMissionStage() == STAGE_STARTED; if (bStarted) {...}` block
(Igc/clusterIGC.cpp:103-104, block :103-140). The port's `RunNpcAutoLaunch` ran at every
stage, and `UndockShipState` clears `StationId` regardless of `ChangeStation`'s STAGE_STARTED
gate (its result was ignored — native's `SetStation` likewise clears the station regardless
of what `ChangeStation` returns, shipIGC.h:421-485, so the ignored result matches native; the
real divergence was the missing stage gate). **Fix**: `RunNpcAutoLaunch` skips missions whose
`Stage != MissionStage.Started` (Server.Docking.cs).
Classification: **port bug** (native bStarted gate missing).

### C-04 (medium) — cargo restock / desired-loadout cargo launchers
Native: (a) `RefillPart`'s walk runs over `GetParts()`, which INCLUDES cargo-mounted parts (a
cargo part is an ordinary `m_parts` member at a negative mount — `CmagazineIGC::SetShip` →
`AddPart`, magazineigc.cpp:65-88 + shipIGC.h:1490-1513); (b) `SaveDesiredLoadout` records the
cargo hold's free launchers (fsship.h:490-498); (c) the restock's cargo walk stuffs missing
desired launchers into empty cargo slots (FedSrv.CPP:12902-12931) and falls back to fuel/ammo
packs with the `bBuyFuel` alternation (:12864-12879, :12932-12942). The port walked only the
equipped list and never touched cargo. **Fix**: `RefillAndRestock` now walks `CargoHold` too
(new `Ship.ReplaceCargoPartType` primitive for the in-place cargo type swap), `SaveDesiredLoadout`
appends cargo launcher entries (slot order, after the three home launchers), the re-buy lands
in the first empty cargo slot when the home mount is occupied, and the pack fallback fills any
remaining empty slot. Pack resolution mirrors the loot-drop leg's core scan
(Server.Combat.cs:2289-2296): `c_packAmmo`=0/`c_packFuel`=1 (igc.h:549-550).
Classification: **native design** (cargo is part of the restock surface).

### C-05 (medium) — effect techs ignore cargo
Native ChangeStation's first-dock tech recovery walks `pship->GetParts()`
(FedSrv.CPP:13201-13205) — cargo parts included (same m_parts fact as C-04a) — so a carried
part still hands its effect techs to the side. The port walked only `ship.Parts`.
**Fix**: `ServerHost.ChangeStation` concatenates `CargoHold` into the recovery walk
(ServerHost.cs).
Classification: **native design**.

### C-06 (low) — launcher swap ammo conservation
Native's salvage branch (station can't sell the part; ship owns one) re-uses the owned part
and CONSERVES its rounds: the re-used launcher keeps its amount, topped up from the ship's
other same-type parts, capped at the requested max (Igc/shipIGC.h:1043-1091, the launcher
block :1057-1087). The port mounted the REQUESTED amount fresh. **Fix**:
`Server.ShipCommands.ApplyLoadout` tracks per-type owned rounds and, for a re-used expendable
launcher, mounts `min(requested, owned total)` (pool debited so two entries of one type split
the rounds). Native's overflow leg `ppartOther->SetAmount(maxAmmo - newAmmo)`
(shipIGC.h:1075) writes a NEGATIVE leftover — a native bug, deliberately NOT copied (the
conservation cap simply drops the excess; the test asserts no negative amounts anywhere).
Classification: **native design** (conservation) + **native bug** (negative leftover, not copied).

### C-07 (low) — RefillPart amount reset outside base-tech check
Native RefillPart's ENTIRE body — successor walk and amount reset — sits inside
`if (pptBase->GetRequiredTechs() <= ttbm)` (FedSrv.CPP:12592): an unbuyable-base part is left
completely untouched. The port reset free parts' amounts to max even when the base was
unbuyable. **Fix**: `RefillAndRestock` skips non-buyable-base parts entirely (mounted and
cargo passes), projection included.
Classification: **port bug**.

### C-08 (low) — restock successor walk must stop at first locked
Native's restock walks (RefillPart FedSrv.CPP:12596-12602; desired-loadout walks :12682-12691
and :12913-12922) advance to a successor only while it is buyable and STOP at the first locked
one. The port reused `SuccessorUpgrade.PartSuccessor`, which is the buy gate's
`Station::GetSuccessor` walk (stationIGC.h:398-433) — it passes THROUGH locked successors and
returns the furthest buyable one, so a tier-jumped side skipped a locked intermediate at
restock. **Fix**: new `SuccessorUpgrade.PartSuccessorRefill` (strict walk) used by
`RefillAndRestock`'s RefillPart pass and desired re-buys; `PartSuccessor` keeps its
buy-gate/shop semantics for every other caller.
Classification: **port bug** (wrong walk family).

### C-09 (negligible) — mine-then-regrow order
Native `Cluster::Update` runs the miners' accrual in `PlotShipMove` (shipIGC.cpp:2088-2247,
called from clusterIGC.cpp:205-213) BEFORE the models-Update loop regrows rocks
(`CasteroidIGC::Update`, asteroidigc.h:47-56, clusterIGC.cpp:233-247). The port regrew first,
letting a rock drained at tick N-1 hand tick N's miners the regrown ore. **Fix**:
`Sector.ResolveMining` mines first, regrows at the end of the pass.
Classification: **port bug** (tick-order divergence).

## Existing-test updates forced by the fixes (not optional edits)

- `P652EconomyDroneAiTests.Lone_player_mines_by_proximity_without_npc_claim` (+ its
  `P817NativeP652EconomyDroneAiTests` subclass, same method): the exact `Assert.Equal(975f,
  rock.OreRemaining)` pinned the OLD regrow-first order (full rock → zero regen headroom →
  zero gain). Native's order drains to 975 then regrows a sliver
  (0.25 × regen × 25 ≈ 0.001). Assertion now computes the post-mine regrow from the same
  `c_fcidHe3Regeneration` constant (`Core.Constants.FloatConstants[14]`, the
  `Sector.He3Regeneration` source) with 3-decimal precision.
- `InitialMinerSpawnLiveTests.Normal_mode_with_no_player_stays_notstarted_and_miner_never_decides`:
  its comment pinned "RunNpcAutoLaunch is NOT stage-gated" and expected the miner to UNDOCK
  during NotStarted. C-03 restores native's bStarted gate (clusterIGC.cpp:103-104), so the
  miner now STAYS DOCKED through the hold; the control's "production waits for players"
  purpose is unchanged (still NotStarted after 100 s, miner never decides). The debug-mode
  sibling (auto-starts at boot → Started) is unaffected and still passes.

## Fail-first evidence (reverted-code run)

All six changed source files reverted to base (`git checkout --`, copies kept in
`.scratch/p1140/`; additive-only `Ship.cs`/`SuccessorUpgrade.cs` kept so the suite still
compiles), solution rebuilt, P1140 suite run:

```
Failed P1140EconomyParityTests.Bucket_invested_time_keeps_the_exact_fractional_millisecond_total
Failed P1140EconomyParityTests.First_dock_recovers_effect_tech_from_a_CARGO_part
Failed P1140EconomyParityTests.Tick_mines_before_the_rocks_regrow
Failed P1140EconomyParityTests.Fully_funded_90s_build_completes_at_the_cumulative_90s_mark
Failed P1140StartParityLiveTests.Pre_countdown_players_are_zeroed_and_donate_to_the_leader_at_start
Failed P1140DockRestockParityTests.Dock_restock_does_not_jump_over_a_locked_intermediate_successor
Failed P1140DockRestockParityTests.Dock_restock_re_buys_a_missing_desired_launcher_into_an_empty_CARGO_slot
Failed P1140DockRestockParityTests.Re_used_launcher_conserves_the_ships_owned_rounds
Failed P1140DockRestockParityTests.Dock_restock_successor_upgrades_a_CARGO_part
Failed P1140DockRestockParityTests.Dock_restock_leaves_an_unbuyable_base_part_completely_untouched
Failed P1140DockRestockParityTests.Dock_restock_fills_empty_cargo_slots_with_fuel_and_ammo_packs
Failed P1140StartParityLiveTests.Docked_npc_stays_docked_until_the_mission_is_started   (after fixing a
  broken pump predicate in the test — first attempt proved nothing; see below)
Passed P1140EconomyParityTests.Refill_successor_walk_stops_at_the_first_locked_successor
  (new API — cannot compile against old code; its fail-first evidence is the behaviour test above)
```

The C-03 test initially "passed" on old code because its pump predicate
(`SimNow > npc.LastDockTime + 5`, LastDockTime pre-set 30 s in the past) was true before the
first tick — zero sim time elapsed. Fixed to pump real sim time (`SimNow > t0 + 2` with a
progress assertion); it then failed on old code as expected. The fail-first run above reflects
the corrected test.

New code, 3× alone (each run the full P1140 filter, 13 tests):

```
RUN 1: Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13
RUN 2: Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13
RUN 3: Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13
```

## Gates

### Solution build

```
dotnet build AllegianceCore.slnx -p:NuGetAudit=false --disable-build-servers
Build succeeded.
    0 Warning(s)
    0 Error(s)
```

### New/changed tests 3× alone

New P1140 suite (13 tests) — three consecutive locked runs, all green:

```
RUN 1: Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13, Duration: 1 s
RUN 2: Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13, Duration: 1 s
RUN 3: Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13, Duration: 1 s
```

Changed existing expectations (`Lone_player_mines_by_proximity_without_npc_claim`
×4 theory rows + `Normal_mode_with_no_player_stays_notstarted_and_miner_never_decides`,
9 cases) — three consecutive locked runs:

```
Passed!  - Failed: 0, Passed: 9, Skipped: 0, Total: 9   (×3)
```

### Fast tier (full, twice — `python3 tools/test-tiers/runner.py --tier fast`)

Run 1 (`TestResults/tiers-20261213T192031.389976Z/`, 17,808 cases, 732.9 s): RED —
the 8 `Lone_player_mines_by_proximity` rows + `InitialMinerSpawnLiveTests.Normal_mode…`
were the genuine test-expectation consequences of C-09/C-03 (updated, see above), plus
sweep flakes `P1097SectorTextureTests.Same_source_is_admitted_once…` and
`NpcWingmanDefendLiveTests.Defender_disengages…` (each pass 3× alone), plus 8 slow
executions over the calibrated limit (ledgered families).

Run 2 after the test updates (`TestResults/tiers-20261213T194028.088335Z/`, 17,808
cases, 789.6 s): RED only on two sweep-context flakes, each **pass 3× alone** under the
lock and recorded in `docs/TEST_FLAKES.md` (P1140 section):

- `P1048IngressAndLatencyTests.Loopback_WS_and_TCP_round_trip_and_actual_framing_overhead_are_measured`
  (5 vs 5.1953125 — transport measurement jitter; 3× pass ≈210 ms)
- `MinerDecisionCycleLiveTests.Accepted_return_to_base_slot_cleared_on_dock` (P652 +
  P817Native rows; absent from run 1; 3× pass both rows ≈2 s)

plus 10 slow executions over the 13.395 s calibrated limit (P729 replay-hash, P796 ×2,
P877 mine-damage, SC2 ×2, P704, P718, PayloadDecode, P817Native-miner — the same heavy
fixture families the RS-H69N entry ledgered; this host ran hot, P744 factor 1.340).
No lane-caused failure remains: every P1140 test passes, and the two run-2 failures
are unrelated-code flakes with 3× isolation evidence.

### P928 Live goldens 3×

```
=== P928 RUN 1 === Passed!  - Failed: 0, Passed: 2, Skipped: 0, Total: 2, Duration: 9 s
=== P928 RUN 2 === Passed!  - Failed: 0, Passed: 2, Skipped: 0, Total: 2, Duration: 9 s
=== P928 RUN 3 === Passed!  - Failed: 0, Passed: 2, Skipped: 0, Total: 2, Duration: 9 s
```

Both golden rows (`P928AllocationTests.Crowded_sector_matches_pre_refactor_500_tick_golden`,
normal + supplemental) pass UNCHANGED — no item altered the 500-tick allocation
simulation's hashed state, so no golden was touched.

### Showcase never-parks 5×

`P700ShowcaseLiveTests.Local_showcase_never_parks_with_target_for_five_seconds`:

```
RUN 1: Passed (3 m 26 s)   RUN 2: Passed (4 m 54 s)   RUN 3: Passed (3 m)
RUN 4: Passed (7 m 27 s)   RUN 5: Passed (3 m 1 s)
```

### Repo hygiene

- `git diff` scanned: no absolute home paths, secrets or private IPs; new test files use
  `TestArtRoot` only.
- `python3 scripts/parity-scorecard.py` exit 0 (SIM-0662/0663 rows updated for C-04).
- `python3 tools/check-glossary-links.py` exit 0 (no new system/term added — no glossary
  change needed).
- Rust server untouched (`src/Allegiance.Server.Rust/`, `tools/rs-*` unmodified); no Rust
  oracle pin/golden changed.
- No commits/pushes/stash; changes left in the working tree (13 modified + 3 new test
  files + this report). Local evidence copies under `.scratch/p1140/` (git-ignored).

## Files changed

| File | Items |
|------|-------|
| `src/Allegiance.Server/Server.Lobby.cs` | C-01 (`SeedStartWalletsAndDonations` + call site) |
| `src/Allegiance.Core/Model/Bucket.cs` | C-02 (`_msCarry`) |
| `src/Allegiance.Server/Server.Docking.cs` | C-03 (stage gate), C-04 (cargo refill/re-buy/pack fallback, SaveDesiredLoadout cargo entries), C-07 (tech-check gate), C-08 (strict walk usage) |
| `src/Allegiance.Core/Model/SuccessorUpgrade.cs` | C-08 (`PartSuccessorRefill`) |
| `src/Allegiance.Core/Sim/Ship.cs` | C-04 (`ReplaceCargoPartType`) |
| `src/Allegiance.Server/ServerHost.cs` | C-05 (cargo in tech recovery) |
| `src/Allegiance.Server/Server.ShipCommands.cs` | C-06 (round conservation) |
| `src/Allegiance.Core/Model/Sector.cs` | C-09 (mine-then-regrow order) |
| `tests/Allegiance.Core.Tests/P1140EconomyParityTests.cs` (new) | C-02 ×2, C-05, C-08 unit, C-09 |
| `tests/Allegiance.Core.Tests/P1140DockRestockParityTests.cs` (new) | C-04 ×3, C-06, C-07, C-08 behaviour |
| `tests/Allegiance.Core.Tests/P1140StartParityLiveTests.cs` (new) | C-01, C-03 |
| `tests/Allegiance.Core.Tests/P652EconomyDroneAiTests.cs` | C-09 expectation update (see above) |
| `tests/Allegiance.Core.Tests/InitialMinerSpawnLiveTests.cs` | C-03 expectation update (see above) |
| `docs/reports/P534_ECONOMY_AUDIT.md` | line 57 stale MATCH corrected (C-01) |
| `docs/parity/sim-rules-matrix.csv` | SIM-0662/0663 C-04 notes + evidence |
| `docs/TEST_FLAKES.md` | P1140 sweep-flake observations |
