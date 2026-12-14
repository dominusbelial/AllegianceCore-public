# P1141 — Drone order parity: accepted command slot in multiplayer, miners, defend, carriers, towers

Base: `base/p1141` = **70835e325** (Merge P1138: ship lifecycle parity (ripcord clear, carrier launch copy, probe goal,
cloak swap, launch slot, collision hull, damage track)).

Start: **Sun Dec 13 19:38:41 -05 2026** (`date`)
End: **Sun Dec 13 23:12:16 -05 2026** (`date`); total 3 h 36 m of the 5 h cap.

Worktree `wt-p1141`, branch `hermes/p1141`; changes left in the working tree — no commits, no pushes, no stash.

Native source read for every rule: `/srv/corpus/Allegiance/src/` (the brief's `/srv/corpus/Allegiance/src`, reached
through `local.env`). Artwork: `/srv/corpus/Artwork`.

## Root cause (done first)

Native `CommandToDrone` writes the accepted slot for **every** accepted order, and that write cascades
current+plan (`FedSrv/FedSrv.CPP:3281-3283`; `Igc/shipIGC.h:766-773`), whose `c_cmdPlan` case runs the plan
translation `ResetWaypoint` (`Igc/shipIGC.h:750-763`). Every native drone is created with `SetAutopilot(true)`
(`Igc/common.cpp:2484`), so native's `m_bAutopilot && m_pilotType < c_ptPlayer` cascade gate is true for all AI ships.

The port had two training-only guards (the P918 scope choice; `docs/reports/P918_REPORT.md`, § "Multiplayer behavior
and local cost"): the server wrote `SetCommand(CmdAccepted, …)` only when `Mission.IsTraining`, and `Ship.SetCommand`
applied the cascade and the `c_cmdPlan` translation only in training. Consequence: in multiplayer a drone's accepted
slot never changed, its plan was never re-translated (so a replaced execution goal survived — D-02), and the
carrier-landing retask never saw its Goto order (D-10).

Fixes:
- `src/Allegiance.Server/Server.ShipCommands.cs` `CommandToDrone`: the accepted write is unconditional. The order
  target is resolved to a port `Model` (`ResolveOrderModel`: the ship/probe/model itself, else
  `EquipmentTarget.Resolve` for a station/asteroid/warp — native's `GetModel` returns an `ImodelIGC` for every kind,
  `FedSrv.CPP:3198`). The decoy branch keeps its travel objective (native sets the accepted slot to the buoy it
  creates; the port's decoy arms a targetless goto — unchanged, documented).
- `src/Allegiance.Core/Sim/Ship.cs` `SetCommand`: the accepted cascade gate is `IsNpc && PilotType < PilotTypePlayer`
  (native's autopilot + `pilotType < c_ptPlayer`; a real player's ship — `IsNpc == false` — never cascades), and the
  `c_cmdPlan` branch runs for every pilot.
- `src/Allegiance.Core/Sim/Ship.CommandSlots.cs`: `ResetTrainingExecutionPlan` → **`ResetExecutionPlan`** and
  `_updatingTrainingPlan` → `_updatingPlanWrite` (it is native `ResetWaypoint`, not a training path).

Training is unchanged in effect (the training host already wrote the same slots). `P918CommandSlotsTests`'s
"multiplayer keeps two slots" pin encoded the old scope choice and is replaced by the native contract (see below).

## Brief items

| Item | Status | One-line native classification | Evidence (actual runs) |
|---|---|---|---|
| Root cause: MP drone orders fill the accepted slot | done | native design | `P1141DroneOrderServerTests.Multiplayer_mine_order_fills_the_accepted_slot_and_drops_the_old_goto` PASS; RED: FAILs with the old training-only write restored |
| D-01 full miner nulls MiningAsteroidTarget before the decision | done | native design ("c_cmdAccepted unchanged - will come back") | `P1141DroneOrderSimTests.Full_miner_runs_the_sell_decision_from_the_tick_and_keeps_the_mine_order` PASS, RED: FAIL; `Tapped_out_rock_replaces_the_mine_order_with_the_sell` PASS; `P753SimUpdateTests.Miner_prefers_cowardly_unload_station` now drives `Sector.Update` |
| D-02 new mine/defend order leaves old GotoWaypoint | done | native design | `Multiplayer_mine_order_fills_the_accepted_slot_and_drops_the_old_goto`, `Multiplayer_defend_order_drops_the_old_goto` PASS; RED: FAIL |
| D-03 rock lost clears only command slots | done | native design | `Newly_hostile_cluster_clears_the_mining_target` PASS |
| D-04 drone attack order on station/probe dropped | done | native design | `Multiplayer_attack_order_on_an_enemy_station_arms_the_plan` PASS; RED: FAIL |
| D-05 cross-sector wingman target dropped without CanSee | done | native design | `Side_visible_cross_sector_attack_survives_the_travel_leg` (+ `Unseen_cross_sector_attack_is_still_unset` as the control) PASS; RED: FAIL |
| D-06 repair-capable ship search uses hull 0x40 | done | native design (ability interpretation, common.cpp:541-557) | `Retreat_repair_destination_finds_a_carrier_by_its_hull_bit` PASS |
| D-07 group order queued without per-recipient LegalCommand | done | native design (client-side per-recipient gate) | `Group_mine_order_is_not_queued_on_a_player_recipient` PASS |
| D-08 tower/probe placement offset missing | done | native design (random scatter); port keeps its P591b backward-side clearance | `Layer_build_at_a_warp_offsets_a_probe_by_the_native_rMajor` PASS (lay point 3606 u from the warp, transit clearance 106 u) |
| D-09 commanded goto to refinery never teleport-unloads | done | native design | `Commanded_goto_to_a_refinery_teleport_unloads` PASS |
| D-10 carrier goto landing needs the accepted slot in MP | done | native design | `Carrier_goto_order_is_in_the_accepted_slot_and_retasks_to_defend` PASS; RED: FAIL |
| D-11 wingman visibility spherical vs rear ×4 | done | native design (rear vision penalty) | `Wingman_scanner_sees_a_quarter_of_the_sphere_astern` PASS; RED: FAIL |
| D-12 mine capacity uses the side attribute | done | native design (base constant only) | `Minable_rock_search_uses_the_base_capacity_not_the_side_attribute` PASS |
| D-13 defend cooldown 200 written in finally overwrites reset | done | native design | `Defend_retarget_leaves_the_shared_cooldown_reset` PASS; RED: FAIL; `P708ShipUpdateTests.Defend_scan_resets…` rewritten to the native contract |
| D-14 escort afterburner absent | done | native design | `Defending_wingman_latches_the_afterburner_input` PASS |
| D-15 chat-path decoy resolves ot=-1 | done | native design (Imago fog-of-war); the `-1` was a port representation bug | `Chat_build_order_at_a_replaced_rock_takes_the_native_decoy` PASS; RED: FAIL |

## Item notes (what changed, native citation)

**D-01** `src/Allegiance.Core/Sim/Ship.TickOrder.cs` + `Ship.DecideMiningOrSelling`: native decides the sell leg from
inside the mining tick with the asteroid still the plan target (`Igc/shipIGC.cpp:2224-2233`) — a rock holding half a
capacity or more becomes a PLAN goto and `c_cmdAccepted` stays the mine order (:2224-2227 says
"c_cmdAccepted unchanged - will come back"); only a nearly mined-out rock (`GetOre() < capacity * 0.5f`, :2226-2227)
replaces the accepted mine order. The tick no longer clears `MiningAsteroidTarget` before the decision (the P528b
departing-rock dodge exemption is still remembered), and the sell branch keeps the target when the rock has ore left.
The false `<remarks>` ("a MiningAsteroidTarget is obsolete once the bag fills; the caller clears it") is rewritten.

**D-02** comes from the root-cause cascade: the `c_cmdPlan` write re-translates the order into execution goals
(`Igc/shipIGC.h:750-763`) and clears every other NPC goal slot, so a mine/defend order drops the old
`GotoWaypoint`/plan. `ResetExecutionPlan` keeps the P591b layer lay-point (`previousLayer`) exactly as before.

**D-03** `src/Allegiance.Core/Model/Sector.cs` `HandleNewEnemyCluster`: native's miner `c_cmdPlan` IS the asteroid
(`Igc/shipIGC.cpp:1955`), so a rock in the newly hostile cluster is a bad plan; the port now counts
`MiningAsteroidTarget`, `LayerAsteroidTarget` and a P403 `GotoWaypoint` as plan representations and clears them in the
branches that clear the plan (`Igc/sideigc.cpp:370-397`).

**D-04** `Server.ShipCommands.ApplyDroneCommand`: `c_cidAttack` now arms the wingman attack goal for a Probe and for an
`EquipmentTarget` station as well as a ship (native's plan translation attacks OT_station/OT_probe models,
`Igc/shipIGC.cpp:2463-2678`; `LegalCommand` excludes only warp/treasure/friendly, `Igc/shipIGC.h:1638-1647`).

**D-05/D-11** `Ship.NpcUpdates.cs`: `CanSeeWingmanTarget` is now native `CanSee` — own side, `SeenBySide` (no cluster
requirement), then the personal scanner (`Igc/shipIGC.h:380-389`). The scanner measures the displacement in the ship's
local frame with the rear component ×4 (`Igc/shipIGC.h:358-363`, the same rule as `NativeCanSee`). `UpdateWingmanTravel`
enters its unseen-attack branch on `!CanSee(target)` instead of a bare cluster difference (`Igc/shipIGC.cpp:2706-2707`).
`internal bool CanSeeForTest(Model)` is a new InternalsVisibleTo seam.

**D-06** `Ship.FindRetreatRepairDestination`: the ship branch tests the HULL capability `c_habmCarrier` (0x400), the
native interpretation of a station ability for OT_ship targets (`Igc/common.cpp:541-557`); the wrong 0x40 (station
`c_sabmRepair`) test and its wrong comment are gone.

**D-07** `Server.ShipCommands.QueueOrdersFromRelayedChat`: each same-side real-player recipient now runs its own
`LegalCommand` (and a null target is not queued), the native client gate (`WinTrek/trekigc.cpp:4862-4864`).

**D-08** `Server.ShipCommands.ArmLayerBuild`: the probe/tower branch of native's OT_warp lay case
(`Igc/shipIGC.cpp:4076-4098`) — `rMajor = projectile lifespan × speed × 0.8` (else scanner range × 0.7) plus
`random(0, 0.1)`, in a randomly pitched/yawed direction (never both angles below π/4, random signs), using the
mission's deterministic RNG. The P591b transit clearance is kept: the standoff still starts at
`warp radius + ship radius` and the lay point stays on the port's documented backward side.

**D-09** `Ship.TryTeleportUnload`: also accepts an active `GotoWaypoint` naming a station in the current sector (the
commanded goto's plan slot in this port), so a player-issued goto to a refinery unloads
(`Igc/shipIGC.cpp:1969-1992`); the finished goto is cleared and `DecideMiningOrSelling` runs (PickDefaultOrder).

**D-10** no code change beyond the root cause: `Server.Docking.RetaskAutopilotAfterRelaunch` already implemented
`FedSrv.CPP:13020-13028`; it now finds `(carrier, cidGoto)` in the accepted slot in multiplayer.

**D-12** `Ship.FindNearestMinableAsteroidIn`: the quarter-load reservation uses `LoadedHe3Capacity()` (the mission's
`c_fcidCapacityHe3`) with no side `c_gaMiningCapacity` factor (`Igc/common.cpp:534-536,608-611`); the side factor is the
miner's own hold (`Igc/shipIGC.h:330-334`).

**D-13/D-14** `Ship.UpdateWingmanDefend`: `_wingmanCheckCooldown = 200` is written BEFORE the scan
(`Igc/shipIGC.cpp:2687`), so a plan write inside the scan leaves 0 (`Igc/shipIGC.h:763`). A new per-tick
`_wingmanUseAfterburner` latch mirrors native's local: the cooldown countdown carries the tick's afterburner input
(:2683-2686), the "charge > 1000 away with a nearby attacker" branch sets it (:2697-2702), the resupply goto sets it
(:2752-2754), and `PlotMoveCore` applies it after movement when the throttle is full (:2832-2835).

**D-15** `Server.ShipCommands.ResolveChatOrderTarget` returns the order's wire `ot`/`oid` even when the model does not
resolve — native only nulls the model pointer (`FedSrv.CPP:3198-3235`), and the decoy guard compares the wire
`otTarget == OT_asteroid` (:3213). The P1032 doc's credit to the chat path is now real.

## Tests

New: `tests/Allegiance.Core.Tests/P1141DroneOrderServerTests.cs` (7 tests: root cause/D-02 ×2, D-04, D-07, D-08, D-10,
D-15) drives the real dispatcher (`TestProcessDatagram`) with real CHATMESSAGE bytes on a seeded in-process world
(no sockets); `tests/Allegiance.Core.Tests/P1141DroneOrderSimTests.cs` (11 tests: D-01 ×2, D-03, D-05 ×2, D-06, D-09,
D-11, D-12, D-13, D-14) drives real `Mission`/`Sector.Update`/ship ticks on a synthetic mission built from the artwork
core.

Updated (existing tests that encoded the superseded port contract, each rewritten to the native rule it was testing):
- `P753SimUpdateTests.Miner_prefers_cowardly_unload_station` — D-01: the decision now runs through `Sector.Update`
  (real tick) instead of a reflected private call, and asserts the mine order survives (the brief's requirement).
- `P918CommandSlotsTests.Multiplayer_cascades_the_accepted_slot_into_current_and_plan_like_native` — the P918
  "two slots in multiplayer" pin is superseded by the root cause.
- `P708ShipUpdateTests.Defend_scan_resets_the_cooldown_on_a_plan_write_then_paces_two_hundred_passes` — native
  ordering (200 before the scan; plan writes reset it; a scan with no plan write keeps the 200-pass pace).
- `NpcWingmanDefendLiveTests`: the pursue leg now goes >420 u from the charge (the disengage is immediate under the
  native cooldown reset) and the switch test's synthetic wingman gets a scanner range that reaches the distant enemy
  (native keeps an attack plan only while `CanSee`).
- `MinerDecisionCycleLiveTests` (+ `P817…` subclass): phase 2 asserts the native "will come back" state
  (`PlanTarget` = sell station AND `MiningAsteroidTarget` kept), not the port's old mutual exclusion.
- `P767WingmanAmmoTests` / `P868DefaultOrderTests`: the synthetic hulls gained `Signature = 1` — a 0-signature hull
  collapses `DetectionRadius` to the pair's radii and makes every enemy invisible; real native hulls are never 0.
  This makes their stated premise ("an enemy visible in the sector") true under the native `CanSee`.

## Verification (actual runs)

- **Solution build** (final source, re-run after the last edit): `dotnet build AllegianceCore.slnx
  -p:NuGetAudit=false --disable-build-servers …` → **Build succeeded, 0 Warning(s), 0 Error(s)**.
- **`tools/build-tools.sh`** (final source, re-run): **build-tools: all 220 tool projects built**, no
  warning/error lines.
- **AOT publish** (final source, re-run; `dotnet publish src/Allegiance.Server … -p:PublishAot=true`): **exit 0**,
  native binary emitted, 0 matches for `IL2026|IL3050|warning|error`.
- **Glossary link check**: `python3 tools/check-glossary-links.py` → **OK (2001 distinct paths checked)**;
  `git diff --check` clean.
- **New + changed tests 3× alone** (`P1141*`, `P753SimUpdateTests`, `P918CommandSlotsTests`, `P708ShipUpdateTests`,
  `NpcWingmanDefendLiveTests`, `MinerDecisionCycleLiveTests`, `P817NativeMinerDecisionCycleLiveTests`,
  `P767WingmanAmmoTests`, `P868DefaultOrderTests`, `P865bCarrierRetaskTests`): **104 / 104 passed, 3 runs**
  (12–13 s each). `P1141*` alone: **18 / 18 passed** each time.
- **P928 Live goldens** (`P928AllocationTests.Crowded_sector_matches_pre_refactor_500_tick_golden`, both theory cases
  incl. the supplemental file): **PASS 3×** (2 cases, ~7 s each) — no golden changed by this task.
- **ONE full fast tier** (`python3 tools/test-tiers/runner.py --tier fast`, final source):
  17,835 fast cases, **17,825 passed**, 3 failed, 7 not executed (optional artwork packs), 638.5 s of execution, all
  nine infrastructure checks PASS. Per project: Browser 69, Game.Browser 567, Lobby 332, Update 55, MonoGame 7,145
  passed / 2 failed / 4 not executed, ClientCore 2,667, Core 6,990 passed / **1 failed** / 3 not executed. The three
  failures are ledgered, pre-existing families:
  - `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920/default Classic + Modern —
    the recorded software-GL hashes (`C100F69A43C7A4E8` / `1093B39B5B9BA161`), `docs/TEST_FLAKES.md` line 49.
  - `WarpTransitServerTests.ShipInsideWarp_GetsTransited_AndPeerSeesSectorChange` ("only old-sector status reached
    the peer") — **passes 3/3 alone** (0.318 / 0.319 / 0.316 s); `docs/TEST_FLAKES.md` lines 202, 284.
  A later 106-test filtered batch run (while other lanes were active) saw
  `MinerDecisionCycleLiveTests.Idle_npc_repeats_mine_sell_cycle_indefinitely_after_first_sell` fail once; it passes
  **3/3 alone** (2 cases each, three mine→sell cycles) and passed in the full sweep — load flake, ledgered in the
  P1141 section of `docs/TEST_FLAKES.md`.
  No other failure. The five passing timing offenders (P796 civ 35 18.2 s, SC2Nanite civ 25 21.8 s, P814 turret
  carrier 21.8 s, P999 civ 5 15.7 s, P1000 civ 3 15.0 s vs the calibrated 13.82 s limit) are all already-ledgered
  families — no new family.
- **Showcase never-parks 5×** (`P700ShowcaseLiveTests.Local_showcase_never_parks_with_target_for_five_seconds`):
  **4/5 passed** (6 m 35 s, 8 m 4 s FAIL, 6 m 15 s, 4 m 1 s, 5 m 39 s wall). The single failure was the slowest run
  (8 m 4 s) and the same observation then passed **3/3 alone** — 212.1 / 200.5 / 382.0 s observation windows,
  `longest speed<1 with target` 2.105 / 2.103 / 1.904 s (limit 5 s), `idleWithTarget` 0 — i.e. the load-sensitive
  live-showcase flake the lane rules describe (recorded in `docs/TEST_FLAKES.md`, P1141 section). No never-park
  assertion failed in isolation.
- **RED regressions (fails on the old code)** — two runs with the old rule forms temporarily restored in the working
  tree (files restored afterwards, verified green):
  1. training-only accepted write + training-only cascade/plan + the old tick clearing of the mining target:
     **7 failures** — `Multiplayer_mine_order_fills…`, `Multiplayer_defend_order_drops…`, `Multiplayer_attack…`,
     `Carrier_goto…`, `Chat_build_order_at_a_replaced_rock…`, `Full_miner_runs_the_sell_decision…`,
     `P753SimUpdateTests.Miner_prefers_cowardly_unload_station`.
  2. the bare cluster-difference wingman gate + the spherical scanner + the cooldown `finally`: **4 failures** —
     `Side_visible_cross_sector_attack…`, `Wingman_scanner_sees_a_quarter…`, `Defend_retarget…`,
     `P708ShipUpdateTests.Defend_scan_resets…`.
  Items whose red check is by construction rather than a revert run: D-08 (the old code left `offset = 0` for every
  non-mine expendable — the test asserts the lay point is more than 0.5 u beyond the transit clearance), D-07 (the old
  loop queued unconditionally), D-06 (0x40 on a hull), D-12 (GA-scaled capacity), D-09 (plan-only unload gate), D-03
  (station-only plan check), D-14 (no latch existed).

## Unfinished / notes

- No item is left unimplemented.
- The decoy branch still does not write the accepted slot (native sets it to the buoy it creates; this port has no sim
  buoy object for that path and keeps its targetless goto). Unchanged from P1032, stated here for completeness.
- The port's D-08 lay point stays on the documented backward side of the warp (P591b) while native scatters on the
  forward side; the native magnitude/scatter and the transit clearance are what this task added.
- Rig/live-tier runs beyond the above are Claude's (lane rules).
