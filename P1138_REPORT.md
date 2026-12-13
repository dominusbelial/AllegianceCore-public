# P1138 — Ship state lifecycle: ripcord, hull change, dock/warp, cloak, carrier launch

- Repo: `AllegianceCore`; worktree on branch `hermes/p1138` (lane worktree, git state shared with the primary tree).
- Base commit: **`e4b7c953b Merge P1137: ripcord anchor parity (nearest station, min-debt ship) + waypoint-buoy ID collisions (C# only)`**
  (`git log --oneline -1 base/p1138`).
- Started: **2026-12-13 14:06 (-05)**. Finished: **2026-12-13 16:40 (-05)**.
- Native reference: `/srv/corpus/Allegiance/src` (read-only). Artwork: `/srv/corpus/Artwork`.
- No commits, no pushes, no `git stash`; every change is left in the working tree.

## Brief items

| Item | State | Evidence (actual runs) |
| --- | --- | --- |
| 1. A-03 ripcord cleared on hull change / SetCluster (warp, dock) | done | `Ship.ChangeHull` (SetRipcordModel(NULL), shipIGC.cpp:1403), `Ship.Sector` (SetCluster, shipIGC.h:200-214), `Ship.StationId` dock (SetStation → AddShip → SetCluster(NULL), stationIGC.cpp:282-285). Tests `Hull_change_clears_an_active_ripcord`, `Cluster_move_clears_an_active_ripcord`, `Dock_clears_an_active_ripcord` — 3/3 pass on the fix, all three FAIL on base/p1138 (see "Fail-first"). |
| 2. A-06 zero-slot carrier launch aliased the carrier's Orientation | done | `Server.Docking.cs` `PerformRelaunch` zero-slot branch now copy-constructs `new Orientation(orientation)` (FedSrv.CPP:12963/12971-12976, slot branch :12984). Live test `Zero_slot_relaunch_gives_the_lander_its_own_orientation` — passes 3/3, FAILS on base with `Assert.NotSame() Failure: Values are the same instance`. |
| 3. A-07 ripcord probe tier should use current-else-accepted goal | done | `Server.FindRipcordModel` tier 1 now reads the goal model (`ship.CommandTarget ?? ship.AcceptedShipTarget`, shipIGC.cpp:3778-3791 → :3803-3814) instead of the current slot alone. Test `Probe_tier_uses_the_accepted_goal_when_the_current_slot_is_empty` — passes 3/3, FAILS on base (`Assert.NotNull() Failure: Value of type 'Nullable<RipcordTarget>' does not have a value`). |
| 4. A-08 cloak swap mid-flight kept the old cloak state | done | `Ship.DeactivateCloak` is now called from every ET_Cloak mount change (`MountPart`, `RemoveFromHome`, `TryRemovePart`, `ClearParts`, `ChangeHull`), the port of `CcloakIGC::SetMountID` → `Deactivate()` (cloakigc.cpp:151-159) / `DeletePart` → `SetMountID(c_mountNA)` (shipIGC.cpp:1483). Test `Cloak_swap_with_cargo_restores_full_visibility_immediately` — passes 3/3, FAILS on base (`a mount change must Deactivate the old cloak (cloakigc.cpp:151-159)`). |
| 5. A-09 NextLaunchSlot not reset on hull change | done | `Ship.ChangeHull` sets `NextLaunchSlot = 0` (m_nextLaunchSlot = 0, shipIGC.cpp:1432). Test `Hull_change_resets_the_launch_slot_counter` — passes 3/3, FAILS on base (`Expected: 0 / Actual: 1`). |
| 6. B-01 collision hull cached once (stale hull on a reused Ship) | done | `Ship.ChangeHull` clears `Model.Hull` (native re-`Load`s the hit-test body, shipIGC.cpp:1411-1417); `Sector.EnsureShipHull` re-resolves the new model name. Test `Hull_change_re_resolves_the_collision_body_for_the_new_hull` (real dminr → drgtow `.cvh` geometry) — passes 3/3, FAILS on base (`Assert.Null() Failure: Value is not null` on the stale CvhFile). |
| 7. B-03 damage track not reset on dock / hull change (pod kill credit) | done | `Ship.ResetDamageTrack()` (native ResetDamageTrack, shipIGC.h:1990-1995) called from `ChangeHull` (shipIGC.cpp:1357) and from the dock path of `StationId` for a non-boarded ship (shipIGC.h:453). Tests `Hull_change_resets_the_damage_track_so_the_pod_kill_credits_its_own_killer`, `Dock_resets_the_damage_track_so_the_next_sortie_credits_its_own_attacker` — pass 3/3, FAIL on base (stale `DamageTrack` with the fighter's top dealer). |

## What changed

Core (`src/Allegiance.Core/`):

- `Sim/Ship.cs`
  - `ChangeHull` now performs the rest of native `SetBaseHullType`'s lifecycle reset:
    `ResetDamageTrack()` (shipIGC.cpp:1357), `SetRipcordModel(null)` (:1403),
    `NextLaunchSlot = 0` (:1432), `Hull = null` (the fresh hit-test `Load(...)`, :1411-1417),
    and `DeactivateCloak()` (the part-termination path, :1369/1483 + cloakigc.cpp:151-159).
    The BUY_LOADOUT hull swap runs it on the reused Ship object
    (`Server.ShipCommands.cs` `ApplyLoadout`, FedSrv.CPP:6189), as does the lifepod
    respawn/eject (`Server.Combat.cs`).
  - `ResetDamageTrack()` (new, private): the port of `CshipIGC::ResetDamageTrack`
    (shipIGC.h:1990-1995) — drops the track so the next hit lazily builds a fresh one.
  - `Sector` setter (the port's `SetCluster`): clears an active ripcord (shipIGC.h:200-214).
    Covers the ServerHost aleph/warp relocation, `MoveShipToSector` (dock/respawn/rescue
    relocations) and every other cluster move.
  - `StationId` setter (the port's `SetStation`): on a dock, clears the ripcord
    (AddShip → SetCluster(NULL), stationIGC.cpp:282-285) and resets the damage track for a
    non-boarded ship (shipIGC.h:453).
  - Cloak mount-change hooks: `MountPart` (cloak type), `RemoveFromHome` (equipped cloak),
    `TryRemovePart` (dropped cloak) and `ClearParts` all call `DeactivateCloak()`, so a swap
    / drop / clear restores full visibility instantly, as native's per-part `SetMountID`
    does. `DeactivateCloak`'s doc comment carries the citation.
- `Model/Sector.cs`: `EnsureShipHull`'s doc comment now states the per-hull cache contract
  and points at the `ChangeHull` invalidation (B-01).

Server (`src/Allegiance.Server/`):

- `Server.cs` (`FindRipcordModel`): tier 1 (command-target probe) reads `goalModel`
  (current slot, else the accepted slot) — native's `pmodelGoal`
  (shipIGC.cpp:3778-3791, used at :3803-3814). Doc list updated.
- `Server.Docking.cs` (`PerformRelaunch`): the zero-launch-slot fallback now
  copy-constructs the lander's orientation (`new Orientation(orientation)`) instead of
  aliasing the carrier's instance (FedSrv.CPP:12963 copy + :12971-12976 fallback).

Tests (`tests/Allegiance.Core.Tests/`):

- `P1138ShipStateLifecycleTests.cs` — 9 cases (A-03 ×3, A-07, A-08, A-09, B-01, B-03 ×2),
  each with its native citation in the doc comment; all fail on base/p1138 and pass on the fix.
- `P1138CarrierLaunchOrientationTests.cs` — the live loopback A-06 case on the real
  `faohshcar` zero-slot bay (the `LiveRelaunchTests` rig).

## Native rules and citations

1. **Hull swap** — `CshipIGC::SetBaseHullType` (`Igc/shipIGC.cpp:1352-1455`):
   `SetStateM(0)` (:1356), `ResetDamageTrack()` (:1357), the parts are already all gone
   (`assert (m_parts.n() == 0)`, :1369), hull swap (:1401), `SetRipcordModel(NULL)` (:1403),
   `m_ripcordCost = newVal->GetRipcordCost()` (:1404), a fresh hit-test body
   `Load(0, newModelName, ...)` (:1411-1417), `m_nextLaunchSlot = 0` (:1432),
   `m_fraction = 1.0f` (:1435).
2. **Cluster move** — `CshipIGC::SetCluster` (`Igc/shipIGC.h:200-214`): for any move into or
   out of a cluster, `SetRipcordModel(NULL)` (:207) plus the `droneRipMaskIGC` indicator
   reset (:213).
3. **Dock** — `CshipIGC::SetStation` (`Igc/shipIGC.h:423-498`): non-boarded ships:
   afterburner off, ore payday, `ResetDamageTrack()` (:453); then `s->AddShip(this)` (:457),
   which is `pship->SetCluster(NULL)` (`Igc/stationIGC.cpp:282-285`).
4. **Cloak mount change** — `CcloakIGC::SetMountID` (`Igc/cloakigc.cpp:151-159`): when the
   mount differs → `Deactivate()` (`cloakigc.h:87-95`: `ChangeSignature(−signature)`,
   `m_fActive = false`, `SetCloaking(1.0f)`). `CshipIGC::DeletePart` dismounts with
   `part->SetMountID(c_mountNA)` (`Igc/shipIGC.cpp:1483`).
5. **Ripcord probe tier** — `CshipIGC::FindRipcordModel` (`Igc/shipIGC.cpp:3718-3973`):
   `pmodelGoal = m_commandTargets[c_cmdCurrent]; if (!pmodelGoal) pmodelGoal =
   m_commandTargets[c_cmdAccepted]` (:3778-3791); the probe tier tests `pmodelGoal`
   (:3803-3814).
6. **Carrier relaunch pose** — `FedSrvSiteBase::LandOnCarrierEvent`
   (`FedSrv/FedSrv.CPP:12959-13000`): `orientationBfr = pshipCarrier->GetOrientation()`
   (:12963 — a value copy), fallback branch keeps `orientationBfr` (:12971-12976), slot
   branch re-seeds it with `orientationBfr = orientation` (:12984).

## Classification of the differences found

| Difference | Class | Decision |
| --- | --- | --- |
| A-03 — port kept the ripcord across a hull swap, cluster move and dock | **port bug** (missing native reset) | fixed at the three native call sites |
| A-06 — zero-slot fallback aliased the carrier's `Orientation` object | **port bug** (reference-vs-value semantics; native copy-constructs) | fixed with an explicit copy |
| A-07 — probe tier read the current slot only | **port bug** (missed the accepted-slot fallback in native's `pmodelGoal`) | fixed |
| A-08 — cloak emitter survived a mount change | **port bug** (the port folds per-part state onto the ship and had no mount-change hook) | fixed: `Deactivate` on every cloak mount change |
| A-09 — launch-slot counter survived a hull swap | **port bug** | fixed |
| B-01 — collision body cached once per Ship object | **port bug** (native re-loads the hit-test on every hull swap) | fixed by invalidating on `ChangeHull` |
| B-03 — damage track survived dock / hull swap | **port bug** (native `ResetDamageTrack` at both sites) | fixed |

No config flag, preset, showcase/skirmish/bots/visuals/sim experimental path or test
harness behaviour was changed: every edit is on the default native path. The Rust server
(`src/Allegiance.Server.Rust/`, `tools/rs-*`) was not touched.

## Verification

Raw logs, the two Fast-tier `summary.json` files and the showcase retry outputs are kept
outside the repo in `~/allegiance-evidence/P1138/` (`build-sln.log`, `build-sln2.log`,
`build-tools.log`, `aot-publish.log`, `fast-tier.log`, `fast-tier2.log`, `fast-1-summary.json`,
`fast-2-summary.json`, `base-build.log`, `base-tests.log`, `showcase-5x.log`,
`showcase-retry-{1,2,3}.log`). Nothing from the task scratch dir is committed.

### Fail-first (base/p1138 vs the fix)

The same two test files were copied into a throw-away `git worktree add --detach` checkout of
`base/p1138`, with `local.env` copied in; that tree was built and run.

- base: `dotnet test --filter FullyQualifiedName~P1138` → **10/10 FAILED** (one per item):

| Test | Base failure |
| --- | --- |
| `Hull_change_clears_an_active_ripcord` | `the hull swap must clear the ripcord (shipIGC.cpp:1403)` — ripcord still active |
| `Cluster_move_clears_an_active_ripcord` | `SetCluster must clear the ripcord (shipIGC.h:207-210)` |
| `Dock_clears_an_active_ripcord` | `docking must clear the ripcord (SetStation → AddShip → SetCluster(NULL))` |
| `Probe_tier_uses_the_accepted_goal_when_the_current_slot_is_empty` | `Assert.NotNull() Failure: Value of type 'Nullable<RipcordTarget>' does not have a value` (the accepted probe was never consulted) |
| `Cloak_swap_with_cargo_restores_full_visibility_immediately` | `a mount change must Deactivate the old cloak (cloakigc.cpp:151-159)` |
| `Hull_change_resets_the_launch_slot_counter` | `Assert.Equal() Failure: Expected 0, Actual 1` |
| `Hull_change_re_resolves_the_collision_body_for_the_new_hull` | `Assert.Null() Failure: Value is not null` — the stale `CvhFile` (dminr) stayed on the ship |
| `Hull_change_resets_the_damage_track_so_the_pod_kill_credits_its_own_killer` | `Assert.Null() Failure` — the fighter's `DamageTrack` (bucket 90, top dealer = the fighter's attacker) survived the hull swap |
| `Dock_resets_the_damage_track_so_the_next_sortie_credits_its_own_attacker` | `Assert.Null() Failure` — the track survived the dock |
| `Zero_slot_relaunch_gives_the_lander_its_own_orientation` (live) | `Assert.NotSame() Failure: Values are the same instance` — lander and carrier shared one `Orientation` |

- fix (this worktree): the same filter → **10/10 passed, 3/3 isolated runs** (see below).

### Build gates

- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false --disable-build-servers -nodeReuse:false
  -p:UseSharedCompilation=false` → **Build succeeded, 0 Warning(s), 0 Error(s)** (2026-12-13 15:00,
  final tree after every edit; an earlier identical run at 14:27 too).
- `tools/build-tools.sh` → **`build-tools: all 220 tool projects built`**, exit 0, every project
  0 warnings (log in the evidence dir).
- AOT publish (`dotnet publish src/Allegiance.Server/Allegiance.Server.csproj -c Release
  -r linux-x64 --self-contained -p:PublishAot=true -o <scratch>/aot-publish`) → **exit 0**,
  0 warnings, **0 IL2026 / 0 IL3050**, native binary `Allegiance.Server`
  (27,296,240 bytes, 2026-12-13 14:44).

### Full Fast tier (two sweeps, the last on the final tree)

1. `python3 tools/test-tiers/runner.py --tier fast` (14:31, after the source edits) →
   `TestResults/tiers-20261213T193111.315672Z/summary.json`, **656.0 s**, factor 1.3088:
   **17,817 tests, 17,808 passed / 3 failed / 7 not executed** — failures: the two P1091
   software-GL goldens and `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity`
   (both ledgered; 3× isolation below).
2. The same command on the FINAL tree (16:00, after the last test refactor and doc edits) →
   `TestResults/tiers-20261213T210000.304545Z/summary.json`, **651.8 s**, calibration factor
   1.2449 (Fast limit 12.449 s), all Fast infrastructure checks PASS:

| Project | Tests | Outcome |
| --- | --- | --- |
| Allegiance.ClientCore.Browser.Tests | 69 | 69 passed |
| Allegiance.ClientCore.Game.Browser.Tests | 567 | 567 passed |
| Allegiance.Lobby.Tests | 332 | 332 passed |
| Allegiance.Update.Tests | 55 | 55 passed |
| Allegiance.ClientCore.MonoGame.Tests | 7,151 | 7,145 passed / **2 failed** (P1091 software-GL goldens) / 4 not executed |
| Allegiance.ClientCore.Tests | 2,667 | 2,665 passed / **2 failed** (ledgered logon/chat ordering) |
| Allegiance.Core.Tests | 6,976 | 6,972 passed / **1 failed** (ledgered NPC-miner flake) / 3 not executed |
| **Total** | **17,817** | **17,804 passed, 5 failed, 7 not executed** |

Every failure is a ledgered, pre-existing family, re-checked 3× alone:

| Sweep failure | Sweep observation | 3× isolation |
| --- | --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920 default, Classic **and** Modern) | this host's software-GL goldens `C100F69A43C7A4E8…` / `1093B39B5B9BA161…` instead of the checked-in `DEAF3D5912741439…` / `28FB84F3BD41A188…` (the exact signature recorded for P1091/P1096/P1098/P1099/P1137) | **19 passed / same 2 failed in each of 3 runs** (5 s each) — host rasterisation, not this change |
| `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` (sweep 1) | "expected 1, actual 2" mining receipts — the ledgered receipt-timing family | **1/1 passed ×3** (1 s each) — load flake |
| `WorldPopulationLiveTests.PeersLearnSameSideTeammateShip_AndWorldPopulation_FromRealServer` (sweep 2) | `Assert.Equal` expected 0, actual −2 (teammate's lobby side before side 0, line 167) — TEST_FLAKES has this exact signature | **2/2 passed ×3** (2 s each) |
| `FullSessionIntegrationTests.FullSession_Join_Ready_Loadout_Launch_Movement_Chat_Compose` (sweep 2) | `Assert.Equal` expected −2, actual 0 (line 229, chat-receipt ordering) — the ledgered intermittent signature | **2/2 passed ×3** (2 s each) |
| `NpcPilotTypeGateLiveTests.Miner_idle_npc_still_picks_the_rock` (sweep 2) | "miner must travel toward the rock: travelled 0.5" — the ledgered idle-NPC movement family (P887/P947) | **1/1 passed ×3** (0.55 s each) |

Seven assertion-passing cases exceeded the unchanged calibrated limit in each sweep
(P800 19.1 s, P796 21.6/14.2 s, P814b 23.4/17.1 s, SC2Nanite 23.5/16.9 s, SC3Cloak 13.2 s,
P999 18.0/23.5 s, P1000 14.6 s) — the existing slow-family entries, no failure.

### Every new test 3× alone (final tree)

| Test set | Runs | Result |
| --- | --- | --- |
| `P1138ShipStateLifecycleTests` (9 cases) + `P1138CarrierLaunchOrientationTests` (1 live case), filter `~P1138` | 3 | **10/10 passed each run** (470 / 491 / 497 ms) |

### P928 Live goldens 3×

`dotnet test tests/Allegiance.Core.Tests --filter "FullyQualifiedName~P928"` → **10/10 passed
3× in a row** (7 s each). No P928 golden changed: none of the seven items touches a rule those
goldens pin (no golden file was edited).

### Showcase never-parks 5×

`dotnet test tests/Allegiance.ClientCore.Tests --filter "…Local_showcase_never_parks_with_target_for_five_seconds|…P924_swapped_showcase_never_parks_with_target_for_five_seconds"`,
five serial invocations (both never-parks cases per invocation):

| Run | Start (-05) | Duration | Outcome |
| --- | --- | --- | --- |
| 1 | 15:00:27 | 11 m 10 s | **2/2 passed** |
| 2 | 15:11:38 | 12 m 2 s | **2/2 passed** |
| 3 | 15:23:42 | 16 m 7 s | **2/2 failed** (both ran the full 480 s window) |
| 4 | 15:39:50 | 8 m 19 s | **2/2 passed** |
| 5 | 15:48:11 | 11 m 35 s | **2/2 passed** |

Cohort: **8/10 case-passes in 4/5 invocations**, matching the longstanding
P700/P924 arrival-count family recorded in `docs/TEST_FLAKES.md` (P985 4/5 initial with a
19/30 arrival miss at the 480 s deadline; P967 the same; 3/3 isolated retries passing). No
`Parked >5s` assertion line appeared in any run (the parking bound never fired — that assertion's
message would have been captured by the run's output filter), and the failing invocation ran both
cases past the early-exit condition to the 480 s arrival deadline, the family's exact signature.

Isolated retries of the failing invocation (same filter, full console output kept):

| Retry | Start (-05) | Duration | Outcome |
| --- | --- | --- | --- |
| 1 | 16:11:56 | 7.59 min | **2/2 passed** |
| 2 | 16:19:32 | 6.57 min | **2/2 passed** |
| 3 | 16:26 | 11.02 min | **2/2 passed** |

→ **3/3 retries passed**, so the run-3 double miss is the documented load/arrival flake, not a
behaviour change (the parking bound was never violated in any of the 10 case-runs).

## Follow-ups (not done here, by design)

- `docs/parity/sim-rules-matrix.csv` has no row for the cloak mount-change
  `Deactivate` (cloakigc.cpp:151-159) or for `SetBaseHullType`'s state resets
  (damage track / ripcord / launch slot / hit-test reload). The brief's edit list does not
  include `docs/parity/`, so those rows are Claude's to add at merge.
- `Ship.ChangeHull` deliberately still leaves `m_fraction`, the energy/ammo pools and the part
  list to its callers (`Server.ShipCommands.cs` `ApplyLoadout` re-seeds them; `Server.Combat.cs`
  and `Server.SideDeparture.cs` restore the pod) — a documented port deviation retained here so
  the shared primitive keeps its pinned contract.
- The client cluster-goto buoy placeholder id and other P1137 follow-ups are untouched.

