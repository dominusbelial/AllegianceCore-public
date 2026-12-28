# P1144 — Player autopilot auto-ripcord (A-02, native parity)

Task: `P1144_BRIEF.md`. Lane: hermes lane rules, own worktree on branch `hermes/p1144`.
Base: **`base/p1144` = `0dc144852`** — "Merge P1139: combat parity (blasts, gunners, missile dispersion/retarget, warp
bombs, pod position, loot, kill credit, eject clears missiles; B-11 ruling doc)".
Started: **Mon Dec 14 12:19:46 -05 2026**. Finished: **Mon Dec 14 14:38 -05 2026** (2 h 18 m).
Ruling applied: **MATCH NATIVE for A-02** (Domingo 2026-12-13).

No commit, no push, no stash: every change is left in the working tree.

---

## 1. The native conditions (read at `/srv/corpus/Allegiance/src`, cited in code)

A-02 lives in `CshipIGC::ResetWaypoint` (`Igc/shipIGC.cpp:4151-4172`). When the plan command's target is set/changed
and `m_bAutopilot` is on (`:4153`), native:

1. **Resolves the destination cluster through the visible-model gate** — `pigc->GetCluster(this, target)`
   (`:4156`), which is `pship->CanSee(pmodel) ? pmodel->GetCluster() : NULL` (`Igc/igc.h:4909-4913`). A target the
   ship cannot see has no navigable cluster: nothing happens.
2. **`bShouldUseRipcord(pclusterTarget)`** (`:4231-4390`):
   - the ripper's hull must exist and **not** carry `c_habmNoRipcord` (`:4232-4233`);
   - the target cluster must differ from the ship's cluster (`:4234`);
   - `dShip = GetDistance(this, target, shipCluster)` — warp-hop distance (`Igc/common.cpp:2720-2775`, `:4236`);
   - **player tier** (`m_pilotType >= c_ptPlayer`, `:4238-4286`): every same-side/allied ship whose hull is a
     ripcord target (`c_habmIsRipcordTarget`, or `| c_habmIsLtRipcordTarget` when the ripper has
     `c_habmCanLtRipcord`) makes that ship's cluster (`GetRipcordCluster`, client `clintlib/clintlib.h:1050-1072`)
     a ripcord destination — target cluster included;
   - then a **bracket walk** from the target cluster (`:4300-4388`): per cluster, `FindTarget(this,
     c_ttFriendly|c_ttStation, …, c_sabmRipcord)` (`:4307-4311`), then (players) the friendly-ship list and
     `pcluster->GetProbes()` with `GetCanRipcord(ripcordSpeed)` (`:4316-4333`); expansion is over visible warps
     (`CanSee(w)`, `:4339-4356`) and stops when the frontier empties (`:4372`) or when `dShip-- <= 1`
     (`:4373`) — i.e. the target cluster plus `dShip-1` warp hops around it are searched.
3. **`IsSafeToRipcord()`** (`:4200-4229`): stopped (`speed² < 1`) is safe; otherwise the ship may not be on a
   collision course with anything in its drift envelope: `tRipcord = GetRipcordSpeed()`,
   `k = thrust/(vMax·mass)`, drift `s = v0(1-e^{-k·t})/k`, horizon `tMax = 1 + s/v0` ("a bit of a fudge",
   `:4220`), then `Dodge(this, NULL, &state, false, tMax)` and `state == 0` ⇒ safe (`:4221-4228`).
4. **Request** — safe: `pigc->RequestRipcord(this, pclusterTarget)` (`:4161`), plus `droneRipMaskIGC` set and the
   mining mask cleared (`:4162-4165`). Unsafe: latch `m_pclusterRequestRipcord = pclusterTarget` and
   `m_timeRequestRipcord = now + 5.0f` (`:4166-4170`); `PlotShipMove` re-tests each tick inside that window and
   re-arms it every 5 s while still unsafe (`:2059-2080`), clearing the latch once the jump starts or the ship is
   already in the target cluster.
5. **Refused/interrupted** — the request is a `FM_C_RIPCORD_REQUEST` from the *client's* IGC site
   (`CClientIgcSite::RequestRipcord`, `clintlib/clintlib.h:1089-1113`); the server answers
   `RIPCORD_ACTIVATE(185)` or `RIPCORD_DENIED(186)` (`FedSrv/FedSrv.CPP:13319-13378`) and re-validates the anchor
   every tick (`ContinueRipcord`, `:13379-13437`, which also aborts on a flag pickup). A denial or abort changes
   nothing in the client autopilot — it keeps flying the plan, so the aleph route is the de-facto fallback.
6. **Re-check cadence** — the intent is evaluated per waypoint (`ResetWaypoint`: order change, dock/undock,
   waypoint advance, `Igc/shipIGC.h:750-753`), and the *unsafe* latch is retried at 5 s in `PlotShipMove`.
7. **Not while carrying a flag** — the server refuses the whole request for a flag/artifact carrier
   (`FedSrv/FedSrv.CPP:7720`) and aborts an active countdown the moment a flag is taken (`ContinueRipcord`,
   `:13385`); a client request would be silently dropped, so the port's client never sends one.

Native classification: **native design** (a deliberate player-quality-of-life rule of the shipped autopilot; no era
constraint, no bug — the only oddity is the reversed future-deadline comparison at `:2066`, already documented as a
native bug in SIM-0104, and the port keeps the intended 5 s pacing).

---

## 2. What changed (default path only; no wire, config or dependency change)

- `src/Allegiance.Core/Sim/RipcordSafety.cs` **(new)** — the pure `IsSafeToRipcord` formula + drift-path scan, now
  shared by the server sim and the client.
- `src/Allegiance.Core/Sim/RipcordAnchor.cs` **(new)** — the pure `bShouldUseRipcord` bracket walk
  (station/ship/probe tiers, native bound), now shared.
- `src/Allegiance.Core/Sim/Ship.cs` — `IsSafeToRipcord` / `AnyHazardWithin` feed the shared safety core;
  `FindRipcordAnchorCluster` walks through the shared anchor core. **NPC behaviour is byte-identical**: the NPC
  adapter answers `false` for the player-only ship/probe tiers and passes the pre-P1144 reach bound (`dShip - 1`,
  see the comment at the call site), so nothing an NPC could ripcord to before changed.
- `src/Allegiance.ClientCore/Flight/AutopilotRipcord.cs` **(new)** — the player decision (`RipcordFacts` +
  `ShouldRequest`, `Observe` over the live `ClientWorld`), the client anchor view (all three native tiers, warp-hop
  distance, probe `CanRipcord`), the client safety feed, and the `AutopilotRipcordLatch` (one request per
  (ship cluster, target cluster); 5 s re-test while unsafe; re-armed on a new order or a warp).
- `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs` — desktop autopilot hook `MaybeRequestAutopilotRipcord`
  called from `TryGetAutopilotControls` for a cross-sector target, before the aleph goal; it sends the *existing*
  `_session.SendRipcordRequest(targetSector)` (`FM_C_RIPCORD_REQUEST(184)`), the same call the manual L-key makes.
- `src/Allegiance.ClientCore.Game/Game1.AutopilotEngage.cs` — a new engage resets the latch.
- `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs` — the browser head's twin hook + latch reset (the two
  heads share `Allegiance.ClientCore/Flight/AutopilotRipcord.cs`; they do **not** share the per-frame autopilot
  partial, so both call sites are needed).
- Tests: `tests/Allegiance.Core.Tests/P1144RipcordAnchorTests.cs` (13),
  `tests/Allegiance.ClientCore.Tests/P1144AutopilotRipcordTests.cs` (25),
  `tests/Allegiance.ClientCore.MonoGame.Tests/P1144AutoRipcordLiveTests.cs` (2, Live tier + Artwork).
- Docs: `docs/parity/sim-rules-matrix.csv` (new **SIM-0861**; one-line note on **SIM-0104**),
  `docs/NPC_RIPCORD_TRAVEL_P172.md` §7 (one line: players now share it per native), `GLOSSARY.md` (autopilot entry).

**Flagged / preset behaviour untouched.** Nothing here is behind a flag, and no flag was changed: the new path is
the default native path only (an engaged autopilot with a cross-sector target). Showcase/skirmish/bots.*/visuals.*/
`sim.*` experiment flags, the test harness and admin cheats are untouched. The server's ripcord state machine,
`Server.Docking.RequestRipcord` / `ContinueRipcord`, remains the sole authority; no wire-format change (message 184
already existed and is already used by the manual ripcord key and the starmap ripcord click).

HUD: no HUD element was added or changed (the existing ripcord countdown indicator/voice already covers the
player's ripcord), so both Classic and Modern show the same thing by construction.

---

## Brief items

| Item | Status | Evidence (actual run) |
| --- | --- | --- |
| 1. A-02 — player autopilot auto-ripcords to a friendly station in another sector on the native conditions; manual ripcord and the aleph route stay the fallback; both client heads | done | Native conditions written out in §1; implementation above; client hook log from the Live run: `[monogame] autopilot ripcord → sector 1053 for P1144 RIPANCH (Station#8814): eligible: anchor reachable and safe (shipIGC.cpp:4154-4170); RIPCORD_REQUEST(184) sent` → `[ripcord] ship 8096 FIRST activation anchor (ot=1 oid=8814) -> sector 1053 RIPCORD_ACTIVATE(185)` → `[ripcord] peer 1 ship 8096 -> SET_CLUSTER sector 1053 (new cookie; native UseRipcord SetCluster)`, journey `sectors=[1051 -> 1053] stationDistance=89.3` (§4) |
| 2a. Unit tests of the eligibility decision, one per native condition | done | `P1144AutopilotRipcordTests`: 25/25 pass ×3 (§4), including eligible→request, flag carrier, unsafe, same sector, no-ripcord hull, unseen destination, no anchor, plus anchor/safety/latch cases; `P1144RipcordAnchorTests`: 13/13 pass ×3 |
| 2b. Live-tier in-process server test: eligible player ship reaches the cross-sector station by ripcord (not by flying the alephs); an ineligible one does not ripcord | done | `P1144AutoRipcordLiveTests`: 2/2 pass ×3 (§4); eligible leg prints `ripcordArmed=True clientSawRipcord=True reached=True stationDistance=89.3`, ineligible leg `ripcordArmed=False clientSawRipcord=False reached=False`. Proven to fail on the old code: with the hook disabled the eligible leg reports `ripcordArmed=False reached=False` and fails (§4); the ship then flies the alephs instead (sectors `[1051 -> 1052]`, never the target) |
| 3. Docs: parity SIM entries + one line in `NPC_RIPCORD_TRAVEL_P172.md` | done | SIM-0861 added + SIM-0104 note (`scripts/parity-scorecard.py` validates, 861 rows); P172 §7 line; GLOSSARY updated (`tools/check-glossary-links.py`: OK, 2003 paths) |
| Native classification per item | done | native design (§1) |

---

## 4. Verification (real runs)

Environment: `dotnet` 10.0.x (lane-local SDK), server artwork `/srv/corpus/Artwork` (`local.env`), native source
`/srv/corpus/Allegiance/src`. Every .NET test run used
`flock /tmp/allegiance-test-tiers.lock dotnet test … --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`.

```
core-run1: Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13, Duration: 28 ms - Allegiance.Core.Tests.dll
core-run2: Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13, Duration: 27 ms
core-run3: Passed!  - Failed: 0, Passed: 13, Skipped: 0, Total: 13, Duration: 27 ms
client-run1: Passed!  - Failed: 0, Passed: 25, Skipped: 0, Total: 25, Duration: 46 ms - Allegiance.ClientCore.Tests.dll
client-run2: Passed!  - Failed: 0, Passed: 25, Skipped: 0, Total: 25, Duration: 44 ms
client-run3: Passed!  - Failed: 0, Passed: 25, Skipped: 0, Total: 25, Duration: 46 ms
live-run1: Passed!  - Failed: 0, Passed: 2, Skipped: 0, Total: 2, Duration: 6 s - Allegiance.ClientCore.MonoGame.Tests.dll
live-run2: Passed!  - Failed: 0, Passed: 2, Skipped: 0, Total: 2, Duration: 6 s
live-run3: Passed!  - Failed: 0, Passed: 2, Skipped: 0, Total: 2, Duration: 6 s
```

P928 Live goldens (live-sim rules; both cases, 3× alone):

```
p928-run1: Passed!  - Failed: 0, Passed: 2, Skipped: 0, Total: 2, Duration: 7 s - Allegiance.Core.Tests.dll
p928-run2: Passed!  - Failed: 0, Passed: 2, Skipped: 0, Total: 2, Duration: 7 s
p928-run3: Passed!  - Failed: 0, Passed: 2, Skipped: 0, Total: 2, Duration: 7 s
```

No golden changed: the P1144 change touches no P928 sim rule (it only re-expresses the existing
`IsSafeToRipcord`/anchor decision through shared helpers, whose behaviour is unchanged for the sim) — so the
goldens were **not** updated.

Showcase never-parks (5×; live, load-sensitive, base rate ~8–9 min/run per `docs/TEST_FLAKES.md`):

```
showcase-run1: Passed!  - Failed: 0, Passed: 3, Skipped: 0, Total: 3, Duration: 8 m 53 s  - Allegiance.ClientCore.Tests.dll
showcase-run2: Passed!  - Failed: 0, Passed: 3, Skipped: 0, Total: 3, Duration: 15 m 2 s
showcase-run3: Passed!  - Failed: 0, Passed: 3, Skipped: 0, Total: 3, Duration: 11 m 36 s
showcase-run4: Passed!  - Failed: 0, Passed: 3, Skipped: 0, Total: 3, Duration: 12 m 53 s
showcase-run5: Passed!  - Failed: 0, Passed: 3, Skipped: 0, Total: 3, Duration: 9 m 22 s
```

5/5 clean; the wall-time spread (8 m 53 s … 15 m 2 s) is the shared host's other-lane load, exactly the base-rate
behaviour the ledger records for this test (`docs/TEST_FLAKES.md` line 20) — no never-park assertion failed.

**Builds (light gate)**

```
dotnet build AllegianceCore.slnx … -p:NuGetAudit=false        (final tree, after the last edit)
Build succeeded.
    0 Warning(s)
    0 Error(s)

tools/build-tools.sh
build-tools: all 220 tool projects built
EXIT=0

dotnet publish src/Allegiance.Server/Allegiance.Server.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=true -o <tmp>
  Allegiance.Server -> <tmp>/   (native binary produced)
EXIT=0   (grep -cE "IL2026|IL3050|warning" on the publish log = 0)
```

Raw logs for every gate run: the lane's evidence folder for P1144 (`fast-tier.log`, `fast-tier2.log`, `showcase.log`,
`build-tools.log`, `aot.log`).

(No `docker-compose.yml`/`docker/` change: no new service, store, port or env var, so no compose revalidation is
part of this task.)

**Full fast tier** (`python3 tools/test-tiers/runner.py --tier fast`, one run as the brief requires; it takes the
runner lock itself). Run 1 (14:05, host load 9–20 behind other lanes):

```
P744 factor=1.425; Fast limit=14.247s
fast/main Allegiance.ClientCore.Browser.Tests: {'Passed': 69} (1.2s)
fast/main Allegiance.Update.Tests: {'Passed': 55} (2.6s)
fast/main Allegiance.ClientCore.Game.Browser.Tests: {'Passed': 567} (16.1s)
fast/main Allegiance.Lobby.Tests: {'Passed': 332} (19.8s)
fast/main Allegiance.ClientCore.MonoGame.Tests: {'Passed': 7145, 'NotExecuted': 4, 'Failed': 2} (230.7s)
fast/main Allegiance.ClientCore.Tests: {'Passed': 2691, 'Failed': 1} (313.6s)
fast/main Allegiance.Core.Tests: {'Passed': 7049, 'NotExecuted': 3, 'Failed': 1}
tier seconds 695.3 — EXIT=1
```

Four failures, **none a P1144 test**; each isolated 3× alone as the lane rules require:

| Failing test | 3× alone | Verdict |
| --- | --- | --- |
| `BS1BenchmarkSharingTests.Timeout_retains_payload_and_retries_without_waiting_forever` (window 1.5–5 s, actual 5.52 s) | pass / pass / pass (2 s each) | load flake, ledgered (`docs/TEST_FLAKES.md:883`) |
| `NpcWingmanDefendLiveTests.Defender_switches_to_closer_threat_near_charge_while_chasing_distant_one` | pass / pass / pass (0.85 / 0.78 / 0.87 s) | load flake, ledgered (`:1957`) |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920 default, Classic + Modern | **fail 3/3** with the ledgered signature `RGBA 1920 Classic C100F69A43C7A4E8…` / `RGBA 1920 Modern 1093B39B5B9BA161…` | the host's software-GL rasterisation, ledgered (`:182`, `:253`); HUD untouched by this task |
| (plus the runner's own "10 Fast test executions exceeded the calibrated 10 s limit" report) | — | timing only, from other-lane load; every offender `Passed` |

**"Fails on the old code" demonstration (item 2b).** With the two hook call sites temporarily commented out (the
pre-P1144 behaviour: autopilot routes through alephs only), the eligible Live leg fails on its first assertion and
the ineligible leg still passes (nothing to do). Actual output:

```
P1144 LIVE eligible: hull 241 ripcordSpeed=7 sectors=[1051 -> 1052] ticks=2400 ripcordArmed=False
                     clientSawRipcord=False reached=False stationDistance=0.0
[FAIL] Ripcord_capable_player_autopilot_reaches_a_cross_sector_station_by_ripcord
   the server must arm a ripcord countdown for the autopilot's request (FM_C_RIPCORD_REQUEST)
Failed!  - Failed: 1, Passed: 1, Total: 2
```

The hook was then restored byte-identically (`git diff` for the file back to 67 insertions, no deletions) and the
same filter rerun green: `Passed! - Failed: 0, Passed: 2, Total: 2`.

(The unit tests exercise the new `AutopilotRipcord`/`RipcordAnchor`/`RipcordSafety` API, which the old tree does not
contain, so they cannot *run* against the old code; the behavioural fail-on-old evidence is the Live leg above, on
the real server + real client head.)

**Fast tier run 2** (14:20, final tree, host load lower) — the P1144 tests and run 1's BS1 flake are green; only the
ledgered host/load families failed:

```
P744 factor=1.276; Fast limit=12.757s
fast/main Allegiance.ClientCore.Browser.Tests: {'Passed': 69} (1.0s)
fast/main Allegiance.Update.Tests: {'Passed': 55} (2.3s)
fast/main Allegiance.ClientCore.Game.Browser.Tests: {'Passed': 567} (12.8s)
fast/main Allegiance.Lobby.Tests: {'Passed': 332} (14.8s)
fast/main Allegiance.ClientCore.MonoGame.Tests: {'Passed': 7145, 'NotExecuted': 4, 'Failed': 2} (195.0s)  <- ledgered P1091 HUD/GL pair
fast/main Allegiance.ClientCore.Tests: {'Passed': 2690} (291.3s)
fast/main Allegiance.Core.Tests: {'Passed': 7049, 'NotExecuted': 3, 'Failed': 2}                        <- ledgered wingman/asteroid live flakes
EXIT=1
```

Run-2 failures isolated 3× alone:
`NpcWingmanDefendLiveTests.Defender_disengages_when_chased_enemy_flees_and_returns_to_charge` pass/pass/pass (1 s each,
ledgered `docs/TEST_FLAKES.md:1085`);
`AsteroidCombatLiveTests.Lethal_hit_kills_asteroid_removes_from_mineable_and_broadcasts_destroy_to_whole_mission`
pass/pass/pass (0.48 / 0.48 / 0.45 s, ledgered `:1259`); the P1091 GL pair as above.

**Final-state re-runs (after the last source edit, all green):**

```
core-final-1..3:   Passed! - Failed: 0, Passed: 13, Total: 13
client-final-1..3: Passed! - Failed: 0, Passed: 25, Total: 25
live-final-1..3:   Passed! - Failed: 0, Passed: 2,  Total: 2   (6 s each)
p928-final-1..3:   Passed! - Failed: 0, Passed: 2,  Total: 2   (7 s each)
```

---

## 5. Anything unfinished / notes

- The client-side `CanSee` stand-in for native's visibility gate is "the model is known to this client" (the port
  has no per-side visibility flag on the client's stations/ships). Documented at the call site.
- The client's mission params do not include `bAllowAlliedRip`, so the client accepts same-side **or** allied
  anchors (native's allied branch). If a mission disables allied rip, the server simply denies the request
  (`RIPCORD_DENIED`) and the autopilot falls back to the alephs — the server stays authoritative.
- `bShouldUseRipcord`'s client probe tier uses `ProbeEntity` deploy time/lifespan against
  `ClientWorld.SimulationTimeSeconds`; a client whose sim clock is not yet seeded sees no probe anchors (the
  station/ship tiers are unaffected).
- Native also ignores *mines* in the safety scan; the client world has no mine model (same limitation the shared
  client dodge feed documents), so mines are the one candidate class the client-side safety test cannot see.

## Merge note (Claude)

- Report hygiene: lane home paths removed; the brief-items heading renamed to `## Brief items` for the hub check.
- Re-run on the merge tree: Core P1144 + ripcord + P859 + P928 (113/113), ClientCore P1144 + ripcord + autopilot
  (62/62), MonoGame `P1144AutoRipcordLiveTests` 2/2 (eligible leg reached the station by ripcord at 87.1 u;
  ineligible leg never armed).
