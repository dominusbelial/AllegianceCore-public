# P1151 — constructors accept a build order at a rock in another sector and travel there

Native `CshipIGC::LegalCommand`'s `c_cidBuild` case (`Igc/shipIGC.h:1695-1707`) tests only the pilot type,
`OT_asteroid` and `HasCapability(m_abmOrders)` — **there is no cluster test**. A native builder drone therefore
accepts ("Affirmative.", `FedSrv/FedSrv.CPP:3252-3257`) a rock in another sector, travels there through its command
plan and only drills on arrival (`Igc/shipIGC.cpp:2795-2822`). The port refused that order in
`src/Allegiance.Server/Server.ShipCommands.cs` `StartBuildIfLegal` ("Same-sector rock guard",
`!sector.Mineable.Contains(rock)`), the P422/P425 simplification recorded as a named gap by P1032. This task removes
it for NPC constructors, keeps the P1032 rules, answers H-18 from the rock's sector, proves the travel live on one
aleph and on a two-hop route, and leaves player-flown Builder hulls exactly as they were.

Squash-merged by Claude after review (2026-12-16).

## Brief items

| # | Brief item | Status | Evidence |
|---|---|---|---|
| 1 | NPC constructors accept a legal rock in any sector, travel through alephs with the port's existing navigation, and drill on arrival exactly as the same-sector path does | **done** | `Server.ShipCommands.cs:2641-2671` (guard now NPC-exempt), `Ship.SetBuilderBuild` → the existing `Ship.ApplyNpcAutopilot` → `CrossClusterWarpGoal` → `Sector.FindPathToward` leg (`Ship.cs:6857-6861`) and `Ship.NativeGotoPlan` (`Ship.NativeGotoPlan.cs:181-192`, `:106-111`) for the default `sim.nativeGotoPlan`. No new pathfinder. Live: `P1151CrossSectorConstructorBuildTests.Npc_constructor_ordered_at_a_seen_rock_one_aleph_away_travels_and_builds` (crossed at tick 299, drilling at 522, `Garrison (Str)` built in the remote sector) and `..._chat_ordered_...`; two-hop `..._two_sectors_away_crosses_both_alephs_and_builds` (Plato → Alderan → Omega at ticks 1743+1720, station built in Omega) |
| 2 | Keep every P1032 rule (seen-rock fog gate, silent refusals, replaced-rock decoy, any teammate may command, "Affirmative.") | **kept** | `P1032BuildOrderOracleTests` 11/11 green in the same file (`Seen_rock_in_another_sector_is_refused_silently` was the one row that pinned the removed simplification — renamed `..._is_accepted_with_a_travel_target`); `P1032` suite 22/22 ×3 alone |
| 2b | H-18 must read the ROCK's sector and decide the travelling-rival case from native | **done** | `Server.ShipCommands.cs:2673` (`RockSector`) / `:2699` (`CommitmentOf`) / `Ship.cs:9474` (`HasBuildAt`). Native has **no** commitment rule in `LegalCommand`; the gate is the arrival collision `GetBuildingEffect() == NULL` (`Igc/shipIGC.cpp:881`), so a rival merely travelling is **allowed** (test `Committed_rock_in_another_sector_is_refused_but_a_rival_in_transit_is_allowed`) |
| 3 | Player-flown Builder hulls keep the immediate `StartBuildingEffect` path and their same-sector rule | **unchanged** | `Server.ShipCommands.cs:2657` refuses a cross-sector rock only when `!target.IsNpc`; test `Player_flown_builder_hull_at_a_rock_in_another_sector_is_refused` (cross-sector rock silent no-op, same-sector rock starts construction at once) |
| 4 | Check `tools/allegiance-mcp` / `src/Allegiance.Bot` for reliance on the old refusal; no bot regression | **checked, no strategy change** | `ResearchCommander.ConstructorOrderKind` only ever *moved the constructor first* (a goto leg, then BUILD on arrival) — a legal native order either way, so it keeps working unchanged; the stale "the port's build gate requires the constructor to be in the rock's cluster" comment was corrected (`tools/allegiance-mcp/ResearchCommander.cs:313`). No bot path orders a far rock expecting a silent no-op. Showcase 5× and P928 Live goldens 3× below |
| 5 | Parity row → done; P1032 report's named gap updated with port + native cites and tests | **done** | `docs/parity/p1032-build-order-oracle.csv` row `cross-sector constructor order` → `implemented` (scorecard: 6 rows validated, `P1032/P1151 100.00% (3/3)`); `docs/reports/R1B_BUILD_ORDER_ORACLE_P1032.md` §1/§3/§4/§8 |

## 2. Native sources read (verbatim)

`Igc/shipIGC.h:1695-1707` — the legality body, no cluster test:

```
1695:                     case c_cidBuild:
1696:                     {
1697:                         if (m_pilotType == c_ptLayer)
1698:                             bLegal = (type == OT_buoy) || (type == OT_warp);
1699:                         else if (m_pilotType == c_ptBuilder)
1700:                         {
1701:                             bLegal = (type == OT_asteroid) &&
1702:                                      ((IasteroidIGC*)pmodel)->HasCapability(m_abmOrders);
1703:                         }
1704:                         else
1705:                             bLegal = false;
1706:                     }
1707:                     break;
```

`FedSrv/FedSrv.CPP:3190-3196, 3252-3257` — the order gate and the reply:

```
3190:     if ((pcd->commandID != c_cidNone) &&
3191:         (pfsSender->GetIGCShip()->GetSide() == pside))
3196:         char pcReply[100] = "Affirmative.";
3252:         if (pshipTo->LegalCommand(pcd->commandID, *ppmodelTarget) || bBarelyLegal)
3254:             pshipTo->SetStayDocked(false);
3255:             bAccepted = true;
3256:             pfsMission->GetSite()->SendChat(pshipTo, CHAT_INDIVIDUAL, pfsSender->GetIGCShip()->GetObjectID(),
3257:                                             voAffirmativeSound, pcReply);
```

`FedSrv/FedSrv.CPP:3281-3292` — the accepted slot (and the commented-out refusal):

```
3281:                 pshipTo->SetCommand(c_cmdAccepted, //sets c_cmdCurrent as well
3282:                                     *ppmodelTarget,
3283:                                     pcd->commandID);
3286:         else
3287:         {
3288:             /*
3289:             pfsMission->GetSite()->SendChat(pshipTo, CHAT_INDIVIDUAL, pfsSender->GetIGCShip()->GetObjectID(),
3290:                                             voNegativeSound, "Negative.");
3291:                                             */
3292:         }
```

`Igc/shipIGC.h:768-776` — an accepted order cascades into the plan for an autopiloted drone:

```
768:                     case c_cmdAccepted:
769:                     {
770:                         if (m_bAutopilot && (m_pilotType < c_ptPlayer))
771:                         {
772:                             SetCommand(c_cmdCurrent, target, cid);
773:                             SetCommand(c_cmdPlan, target, cid);
774:                         }
775:                     }
776:                     break;
```

`Igc/shipIGC.cpp:4012-4017` — the build plan's waypoint objective is `c_oEnter` (fly onto the rock):

```
4012:                 case OT_asteroid:
4013:                 {
4014:                     o = (m_commandIDs[c_cmdPlan] == c_cidBuild) && (m_pilotType == c_ptBuilder)
4015:                         ? Waypoint::c_oEnter
4016:                         : Waypoint::c_oGoto;
4017:                 }
```

`Igc/common.cpp:1844-1922` — `GotoPlan::SetControls` re-paths across clusters; `FindPath` only uses alephs the
ship can see; an unknown route keeps the target and never completes:

```
1844:         if (pcluster != m_pvOldCluster)
1846:             //The ship's cluster changed ... recalculate goals from the original goal
1890:             if (pcluster != pclusterTarget)
1895:                     //The target is in a different cluster from the ship ...
1905:                     IwarpIGC*   pwarp = FindPath(m_pship, pclusterTarget, bCoward);
1906:                     if (bCoward && (pwarp == NULL))
1907:                         pwarp = FindPath(m_pship, pclusterTarget, false);
1909:                     if (pwarp)
1911:                         m_wpWarp.Set(Waypoint::c_oEnter, pwarp);
1912:                         m_maskWaypoints = c_wpTarget | c_wpWarp;
1914:                     else
1916:                         //Do not know of a warp to the intended target ... keep the original target around & clear the warp waypoint
1917:                         m_maskWaypoints = c_wpTarget;
```

`Igc/common.cpp:920` (visibility inside `FindPath`) and `:1925-1933` (target with no cluster → do nothing), `:2319-2322`
(`bDone` only when there is no plan):

```
 920:             if (pship->CanSee(pwarp))
1925:             else if (m_wpTarget.m_pmodelTarget->GetCluster() == NULL)
1927:                 //We are in the target cluster but the target is not here ... wait and do nothing
2319:     else
2320:         bDone = true;
```

`Igc/shipIGC.cpp:2795-2822` — arrival: the build plan completes, the drilling mask latches:

```
2795:             if (m_gotoplan.Execute(timeStart, dT, true))
2810:                 else if (m_commandIDs[c_cmdPlan] == c_cidBuild)
2812:                     if (m_pilotType == c_ptBuilder)
2814:                         assert (m_commandTargets[c_cmdPlan]->GetObjectType() == OT_asteroid);
2815:                         assert (((IasteroidIGC*)((ImodelIGC*)m_commandTargets[c_cmdPlan]))->HasCapability(m_abmOrders));
2817:                         SetStateM(drillingMaskIGC);
2819:                         this->m_controls.jsValues[c_axisYaw] = 0.0f;
2822:                         this->m_controls.jsValues[c_axisThrottle] = 0.0f;   //50% throttle
```

`Igc/shipIGC.cpp:874-890` — only the drilling collision creates the effect, and only when the rock has none:

```
 874:             if (((m_stateM & drillingMaskIGC) != 0) && (type != OT_station))
 878:                 if (type == OT_asteroid)
 881:                     if (m_bAutopilot && (((IasteroidIGC*)pModel)->GetBuildingEffect() == NULL))
884:                         GetMyMission()->GetIgcSite()->CreateBuildingEffect(timeCollision, (IasteroidIGC*)pModel, this);
```

Model lifetime: `Igc/modelIGC.cpp:47-64` (`Terminate` → `SetCluster(NULL)`), `FedSrv/FedSrv.CPP:11630-11632`
(`TerminateModelEvent` is empty — the dead command is never cleared), `Igc/shipIGC.h:380-389` (`CanSee`) and
`Igc/igc.h:4909-4913` (`GetCluster(pship, model)` is null when the ship cannot see the model).

## 3. What changed (port)

- `src/Allegiance.Server/Server.ShipCommands.cs`
  - `StartBuildIfLegal` (`:2560`): the same-sector guard (`:2641-2671`) now fires **only for a non-NPC target**
    (player-flown Builder hull, whose immediate `StartBuildingEffect` path needs the rock in their sector). An NPC
    constructor accepts a rock in any sector: gate 1 (Builder pilot), gate 2 (`OT_asteroid`), the P1032 `SeenBySide`
    fog gate, the capability match and the missing-station-type refusal are unchanged and all run first.
  - H-18 (`:2673`): the commitment answer is read from the **rock's** sector (`RockSector`, `:2715`) through the
    port's effect registry (native's `GetBuildingEffect()`, `shipIGC.cpp:881`). A rock another constructor is only
    *travelling* to is accepted (native has no such rule); a registered effect refuses silently.
  - `CommitmentOf` (`:2699`): the re-order short-circuit ("repeat the same rock is harmless") now finds this
    constructor's effect wherever it is, instead of only in its own sector.
  - The accepted branch (`:2687`) is unchanged in shape: an NPC gets `SetBuilderBuild(rock)` (travel), a player hull
    gets the immediate effect.
- `src/Allegiance.Core/Sim/Ship.cs`
  - `HasBuildAt` (`:9474`) is keyed on the rock's sector (the autonomous builder pick and the parked-reservation
    fallback were still reading the builder's sector).
  - `ValidateBuilderTarget` (`:9418`, called from `Ship.TickOrder.cs:47`): drops an NPC constructor's accepted target
    when the rock is no longer a live asteroid (`IsLiveBuildRock`, `:9493`) — native's terminated-model stall
    (`common.cpp:1873-1922`) with the stale plan released, the same cleanup the H-18 merge fixup applies
    (`Ship.cs:9341-9345`).
- `src/Allegiance.ClientCore.Game/CommanderBuildOrders.cs` (`:29-43`): a **drone** commandee now receives the single
  native `c_cidBuild` (`shipIGC.h:1695-1707`; the drone plans its own travel) instead of the port's goto-first
  workaround; a **human** Builder hull keeps the goto-then-build intention (item 3). Discriminator is native
  `IsHuman()` (`dtidDrone == NA`, `clintlib.h:343`), the one `LeaderBotCommandResolver` already uses.
- `tools/allegiance-mcp/ResearchCommander.cs`: the two stale "the port's build gate requires the constructor to be in
  the rock's cluster" comments are corrected; bot strategy is unchanged.

No flag, preset, wire field or `server.json` setting was added; the rule is unconditional, so there is nothing for the
rig to A/B.

## 4. Native intent

Native's constructor order is a command on a drone, not a player action: `CommandToDrone` accepts `c_cidBuild` at any
asteroid model on the map (`LegalCommand`, `shipIGC.h:1695-1707`, has no cluster test), replies "Affirmative."
(`FedSrv.CPP:3256-3257`) and writes the accepted slot, which for an autopiloted builder cascades into `c_cmdPlan`
(`shipIGC.h:768-776`). The drone's `GotoPlan` then does the navigation work: it re-paths at every cluster change,
picks the nearest aleph it can SEE (`FindPath`, `common.cpp:920`), flies through it and re-paths on the far side;
with no known warp it keeps the target and dodges in place rather than inventing a route (`common.cpp:1914-1922`).
On plan completion in the rock's cluster the build plan latches `drillingMaskIGC` (`shipIGC.cpp:2810-2822`) and the
drilling collision creates the single building effect, only if the asteroid has none (`shipIGC.cpp:881`). A rock an
enemy station consumed or a ship destroyed has no cluster any more (`modelIGC.cpp:47-64`), so the plan can neither
route nor complete and nothing is ever built; native does not even clear the dead command (`FedSrv.CPP:11630-11632`).

Classification: **native design**, not an era constraint. The cluster-less legality test is deliberate — the drone,
not the commander, owns travel; the commitment answer is deliberately left to the collision (so the commander may
order the same rock twice) — and the two warts are `LegalCommand`'s missing commitment check (a wasted second
constructor) and the permanently stalled drone on a terminated target. Everything else (fog secrecy, silent refusal,
decoy, authority, wing echo) is P1032's native parity, preserved here.

## 5. Modern approach

- The port keeps native's visible behaviour for NPCs: accept at any seen, capable rock, "Affirmative." on the
  drone-chat path, no reply on the `ORDER_CHANGE` path, travel then drill.
- Travel reuses the port's **one** cross-cluster resolver (`Ship.ApplyNpcAutopilot` → `CrossClusterWarpGoal` →
  `Sector.FindPathToward`, or the native `GotoPlan` port when `sim.nativeGotoPlan` is on, which gates its edges on
  `CanSee` exactly as `common.cpp:920`). No second pathfinder, no new steering.
- Two port rules remain, both pre-existing and both documented: the P1032 fog-of-war gate (`SeenBySide` before any
  answer — native resolves the whole map, `FedSrv.CPP:3211`), and H-18's silent refusal of a rock that already has a
  registered effect (native accepts the order, then the second constructor drills nothing forever — the port refuses
  the order instead of wasting the drone). A rival *travelling* to the rock is allowed, as native.
- One new divergence, deliberate and narrow: `ValidateBuilderTarget` releases a build target whose rock stopped being
  a live asteroid, so the constructor is not locked forever (native leaves the dead command; the visible outcome —
  no effect, no station — is identical).
- The client's goto-first build intention survives only for the player-flown Builder hull it exists for (a player
  builds where they are); a drone commandee now gets the native single order.

## 6. Tests

### New — `tests/Allegiance.Core.Tests/P1151CrossSectorConstructorBuildTests.cs` (7, Live tier)

1. `Npc_constructor_ordered_at_a_seen_rock_one_aleph_away_travels_and_builds` — ORDER_CHANGE path: accepted
   (`BuilderAsteroidTarget`), no reply, crosses the aleph (Arrokoth → Haumea, tick 299), drilling starts (tick 522),
   `Garrison (Str)` is built in the rock's sector, nothing registered in the builder's sector.
2. `Npc_constructor_chat_ordered_at_a_seen_rock_one_aleph_away_travels_and_builds` — the native drone-chat path:
   "Affirmative.", then the same travel/drill/build arc.
3. `Npc_constructor_ordered_two_sectors_away_crosses_both_alephs_and_builds` — Organia/Plato → Gaia/Alderan → Omega,
   two hops (ticks 1743+1720), effect and station in the target sector.
4. `Unseen_rock_in_another_sector_is_still_refused_silently` — P1032 fog gate: no chat, no travel target, no effect,
   the constructor stays home.
5. `Committed_rock_in_another_sector_is_refused_but_a_rival_in_transit_is_allowed` — H-18 read from the rock's sector.
6. `Rock_consumed_by_an_enemy_station_while_en_route_never_builds` — the enemy station consumes the rock before
   arrival: no building effect, no order-side station, the dead target released.
7. `Player_flown_builder_hull_at_a_rock_in_another_sector_is_refused` — item 3: silent no-op across the aleph, and
   the same-sector rock still registers the immediate effect.

### Red demonstration (before the fix, same file)

`~/allegiance-evidence/P1151/p1151-red-1.log` — five of the seven failed on the unfixed code; the two that passed are
the guards that pinned unchanged behaviour (4 and 7):

```
Failed Npc_constructor_chat_ordered_at_a_seen_rock_one_aleph_away_travels_and_builds [494 ms]
   Assert.Same() Failure: Values are not the same instance
Expected: Asteroid { ... AsteroidId = 7101, ... ClusterId = 1057 ... }
Actual:   null
Failed Npc_constructor_ordered_two_sectors_away_crosses_both_alephs_and_builds [9 s]
Failed Rock_consumed_by_an_enemy_station_while_en_route_never_builds [129 ms]
Failed Npc_constructor_ordered_at_a_seen_rock_one_aleph_away_travels_and_builds [101 ms]
Failed Committed_rock_in_another_sector_is_refused_but_a_rival_in_transit_is_allowed [109 ms]
Failed!  - Failed: 5, Passed: 2, Skipped: 0, Total: 7, Duration: 10 s
```

(`null` is the refused order: the old same-sector guard never armed the travel target.)

### Updated tests that encoded the old simplification

- `P1032BuildOrderOracleTests.Seen_rock_in_another_sector_is_refused_silently` →
  `Seen_rock_in_another_sector_is_accepted_with_a_travel_target`.
- `tests/_shared/P1131CommandViewTests.Build_pick_sends_goto_then_build_after_the_constructor_arrives` →
  `Build_pick_sends_a_drone_the_single_native_order_and_a_human_builder_the_goto_then_build` (Asserted the
  goto-first workaround for a drone commandee; now asserts the native single order for the drone and keeps the
  goto-then-build leg for a human PLAYERINFO ship).
- `tests/Allegiance.ClientCore.MonoGame.Tests/P728CommanderTests.Npc_constructor_gets_the_single_native_build_order_across_sectors`
  (new).

### Suites re-run for regressions

`P1032`/`P1048` build-order oracle (**22**), the build/drone/order classes `DirectNpcBuildOrderLiveTests`,
`PlayerBuildCommandLiveTests`, `P653EconomyLoadoutIntegrityTests`, `P652ConstructorBuildTests`,
`P769BuilderCollisionBuildTests`, `P817NativeP769BuilderCollisionBuildTests`, `NpcBuilderDefaultOrderLiveTests`,
`StationBucketSpawnsConstructorLiveTests` (**61**), MonoGame `P728CommanderTests`/`P1131CommandViewTests`/
`P1130CommandsTests`/`CommandOrderResolverTests`/`CommandedDroneBuildKeyLiveTests` (**65**), browser
`P1131CommandViewTests`/`P1130CommandsTests` (**35**) — all green 3× alone, and P928's two Live goldens 2/2 ×3.

## 7. Gate (light gate, per the lane rules)

All logs are under `~/allegiance-evidence/P1151/`; builds ran with
`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false -p:NuGetAudit=false`.

1. **Whole-solution build** — `dotnet build AllegianceCore.slnx`: **0 warnings, 0 errors**.
2. **Tools** — `tools/build-tools.sh`: **220 tool projects built**, every project `0 Warning(s)` / `0 Error(s)`
   (`build-tools.log`, last line `build-tools: all 220 tool projects built`).
3. **AOT publish** (`src/Allegiance.Server` and `src/Allegiance.Core` changed) —
   `dotnet publish src/Allegiance.Server -c Release -r linux-x64 --self-contained -p:PublishAot=true`:
   **succeeded**, native `Allegiance.Server` binary 27,354,320 bytes, **no IL2026/IL3050** and no warnings
   (`aot-publish.log`).
4. **Targeted/new tests 3× alone** under the tier lock (`iso-summary.log`; loads 5.8-15.1):

   | Set | Runs | Result |
   |---|---|---|
   | `P1151CrossSectorConstructorBuildTests` (new, 7) | 3× | **7/7, 7/7, 7/7** (14 s / 13 s / 14 s) |
   | `P1032BuildOrderOracleTests` + `P1048` (22) | 3× | **22/22, 22/22, 22/22** |
   | Build/drone/order classes (61: `DirectNpcBuildOrderLiveTests`, `PlayerBuildCommandLiveTests`, `P653EconomyLoadoutIntegrityTests`, `P652ConstructorBuildTests`, `P769BuilderCollisionBuildTests`, `P817NativeP769BuilderCollisionBuildTests`, `NpcBuilderDefaultOrderLiveTests`, `StationBucketSpawnsConstructorLiveTests`) | 3× | **61/61, 61/61, 61/61** (26 s each) |
   | MonoGame `P728`/`P1131`/`P1130`/`CommandOrderResolverTests`/`CommandedDroneBuildKeyLiveTests` (65) | 3× | **65/65, 65/65, 65/65** |
   | Browser `P1131`/`P1130` (35) | 3× | **35/35, 35/35, 35/35** |
   | P928 Live goldens (`P928AllocationTests`, 2) | 3× | **2/2, 2/2, 2/2** (7 s / 6 s / 7 s, `p928-1..3.log`) |
5. **ONE Fast suite** — `tools/run-tests.sh --tier fast --no-build`: **18,003 tests, 649.4 s, FAIL** (exit 1;
   5 assertion failures + 7 over the 12.406 s calibrated limit, all previously ledgered). Triage of every red
   3× alone (`triage-summary.log`): `P1075PackSchedulingTests` **pass 3/3**, `P994GunfireBatchTests.Record_build_
   has_no_steady_path_allocations` **pass 3/3**, `P467E2eGunDamageDevLiveTests.Completing_dev_143` **pass 3/3**,
   and `P1091HudOverlapTests.Painted_mount_rows_...` **fail 3/3** with the exact ledgered software-GL hashes
   (`C100F69A43C7A4E8` / `1093B39B5B9BA161` vs `DEAF3D5912741439` / `28FB84F3BD41A188`) — the recorded host
   renderer characterization. No task test failed and no threshold, filter, tier or quarantine changed.
   Ledger: `docs/TEST_FLAKES.md` §"P1151 Fast sweep observations".
6. **Showcase never-parks 5×** (bots/constructors/sim touched) — **3 batches green, 2 red**
   (`showcase-1..5.log`): the failures are the separate arrival-window objective (`reached=23/30` + `19/30`;
   `reached=20/30`) with the 5-second never-park predicate holding in every sample (`longest speed<1 with a
   target` 2.007 s / 1.411 s). Isolated 3×: run 3 pass/pass, runs 1-2 had one of the pair fall short at the
   480 s wall-clock cap (18/30, 21/30) while the other reached 24/30 in <190 s; never-park ≤ 1.904 s throughout.
   The showcase boots with `bots.civStrategy = false (observation only)` and issues **no constructor order**
   (zero `[commander]`/`[build]` log lines), so this offline build-order rule cannot reach its arrival metric;
   the shape matches the ledgered P1141-P1150 arrival-window family (3 green + 2 red per 5-run arm).
7. **Docs checks** — `python3 tools/check-glossary-links.py` OK; `python3 scripts/parity-scorecard.py
   docs/parity/p1032-build-order-oracle.csv` → `validated 6 rows`, `P1032 100.00% (20/20)`,
   `P1032/P1151 100.00% (3/3)`, `TOTAL 100.00% (23/23)`; the CSV is LF-only (`grep -c $'\r'` → 0) with 9 columns
   on every row.

## 8. Unfinished / notes

- Nothing in the brief is left open. Two divergences are deliberate and documented above: H-18 refuses an order at
  a rock that already has a registered effect (native accepts it and wastes the drone), and the port releases a
  build target whose rock stopped being live (native keeps the dead command forever). Both keep native's visible
  outcome (one station per rock; no build at a vanished rock).
- The client goto-first build intention now exists only for a human Builder hull; the bot research commander keeps
  its goto-then-build step unchanged (a legal native order either way), so no bot strategy or golden was re-pinned.
- No flag, preset, `server.json` key or environment variable was added — the rule is a correctness rule and is
  unconditional, so there is nothing for the rig to A/B.
- The showcase arrival-window reds are recorded in `docs/TEST_FLAKES.md`; they are the ledgered host-throughput
  family and cannot be produced by this diff (the showcase performs no constructor order).

## 9. Files changed

- `src/Allegiance.Server/Server.ShipCommands.cs` — NPC cross-sector acceptance; H-18 from the rock's sector;
  `CommitmentOf` / `RockSector`; docs.
- `src/Allegiance.Core/Sim/Ship.cs` — `HasBuildAt(rock)`, `IsLiveBuildRock`, `ValidateBuilderTarget`.
- `src/Allegiance.Core/Sim/Ship.TickOrder.cs` — `ValidateBuilderTarget()` in the pre-plot.
- `src/Allegiance.ClientCore.Game/CommanderBuildOrders.cs` — native single order for drone commandees.
- `tools/allegiance-mcp/ResearchCommander.cs` — comments only (strategy unchanged).
- `tests/Allegiance.Core.Tests/P1151CrossSectorConstructorBuildTests.cs` (new, 7 Live tests).
- `tests/Allegiance.Core.Tests/P1032BuildOrderOracleTests.cs`, `tests/_shared/P1131CommandViewTests.cs`,
  `tests/Allegiance.ClientCore.MonoGame.Tests/P728CommanderTests.cs` — updated/added as described in §6.
- `docs/parity/p1032-build-order-oracle.csv`, `docs/reports/R1B_BUILD_ORDER_ORACLE_P1032.md`, `docs/TEST_FLAKES.md`,
  `GLOSSARY.md`.
