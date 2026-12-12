# P1135 — C# server: spectator broadcast race, TCP worker wake-up, profiler boundary, missile-warning gather, hot-path counters

Base: `e9d974792 Merge RS-F07: dispatch parity (process write/strict, rotation barrier, migration own-pair rule)`
(`git log --oneline -1 base/p1135`).

Start: 2026-12-12 11:21:36 -05 — End: 2026-12-12 13:35 -05 (2 h 13 m; cap 4 h)

## Brief items

| Item | Status (done / not done) | Actual run evidence |
|---|---|---|
| 1. Admin-spectator partition race | done | New byte-identity test **fails 5/5 on the old partitioning** (`AggregateException : Collection was modified; enumeration operation may not execute` — the real race) and passes 3/3 on the fix; 24 ticks, 24 peers, admin of sector B seated in A. |
| 2. TCP worker-pool missed wake-up | done | New pool test fails **3/3 on the old `Wake`** at 50.62 / 50.59 / 50.52 ms (the full idle `Monitor.Wait(50)`) and passes 3/3 on the pending flag at 0.19–0.33 ms. |
| 3. Profiler boundary | done | New profiler test fails **3/3 on the old order** (the `step:updateAgeWindow` bucket is absent from that tick's histogram) and passes 3/3 on the fix; the tick wall reconciles with the caller's Stopwatch (±5 ms). |
| 4. Missile-warning gather | done | Byte-identity over 3 ticks (tracked / clear / zero-lock / carrier / non-ship / cross-cluster cases) passes 3× (2 tests each); tick-profiler stage, 114 peers in one sector, 1000 timed passes in both orders: legacy **0.169–0.471 ms/pass**, gather **0.070–0.145 ms/pass**. |
| 5. Deferred-optimisation counters + parsers | done | `[counters]` fires from the real passes (`broadphase.candidatePairs=4, broadphase.pairVisits=1740, station.broadPairVisits=4, station.narrowTests=4, teammate.pairs=48, teammate.statusPackets=12, vis.losTests=48, vis.scannerMisses=3232, vis.scannerTests=3280` over 4 ticks), `pose.rank`/`pose.cadence` buckets present; CSV header/rows unchanged and `tools/rs-perf-oracle/parse.py` + `scripts/allegiance-index.py` still parse the real report. |

## Changes

### 1. Partition by the resolved broadcast sector (`src/Allegiance.Server/Server.Broadcast.cs:3060-3085`)

`BroadcastShipsUpdate` grouped peers by `kv.Value.Sector`, but each peer's body runs
`BroadcastSectorFor(peer, ownSector)` — the VIEWED sector for an admin spectator. An admin
seated in A viewing B therefore landed on a different `Parallel.ForEach` worker than B's
own peers while both mutated B's `_shipRankings` Heavy/Light/Candidates lists and every B
ship's `Deviation` (order-dependent shared state the per-sector parallelism assumes is
single-worker). The partition now resolves the sector each body actually serves
(`BroadcastSectorFor`), preserving `_peerShips` order within a group; the per-peer body is
unchanged, so serial bytes are untouched.

Test (`tests/Allegiance.Core.Tests/ParallelBroadcastByteIdentityTests.cs`):
`Admin_spectator_of_another_sector_is_byte_identical_serial_vs_parallel_over_many_ticks`
builds 22 peers over three sectors, seats the admin (conn 900) in sector A, records
`_spectateSector[admin] = B` and adds it to `_adminAuthenticated`, then replays 24 ticks in
both build modes from identical pristine state (broadcast state reset + identical ship
poses) with the snapshot open, capturing every published frame per recipient. It also
asserts the fixture really exercised the spectator path (the admin's HEAVY update names
ships that exist only in the viewed sector and none of its own sector). Old partition:
5/5 runs fail — `Collection was modified; enumeration operation may not execute` raised
inside the parallel build (the admin's `heavy.Add` racing B's `foreach (var ship in
heavy)`), i.e. the real data race, not a byte diff.

### 2. TCP send-pool wake (`src/Allegiance.Core/Transport/TcpTransport.cs:2780-2900`)

`Worker.Wake` was a bare `Monitor.PulseAll`; a pulse that arrived while the worker was in
its unlocked scan found no waiter and was lost, so the worker then slept its full 50 ms
idle interval with work already queued. `Wake` now sets a `_wakePending` flag under the
same lock as the pulse, the scan clears it under the lock that publishes the peer snapshot,
and the idle path sleeps only when the flag is clear
(`lock (_sync) { if (_wakePending == 0) Monitor.Wait(_sync, 50); }`). The empty-peer branch
clears it too. Transport only — no wire change.

Test (`tests/Allegiance.Core.Tests/Transport/TcpTransportSendWorkerPoolTests.cs`):
`A_wake_raised_during_the_unlocked_scan_is_not_lost` arms `TestSetPoolScanHook` (a per-worker
hook that fires on the worker's own thread at the top of the unlocked scan), has the hook
call the worker's own `Wake`, and measures the gap to the next scan. Old code: 50.62 /
50.59 / 50.52 ms (lost wake → full idle sleep). New code: 0.33 / 0.19 / 0.26 ms.

### 3. Profiler boundary (`src/Allegiance.Server/Server.Broadcast.cs:644-656`)

`TickWork`'s Stopwatch always covered the tail of `SimPass`, but `TickProfiler.EndTick`
(→ `FinishTick` → `_tickSw.Stop`) ran BEFORE the conditional `EmitUpdateAgeWindow()`, so the
profiler's tick total was short by that window-boundary work (the 400 × 808-long
`PoseAgeWindow` merges plus the report formatting). The emit now runs first inside an
explicit `step:updateAgeWindow` scope and `EndTick` closes the tick after it, so the
profiler's per-tick wall and totals reconcile with `TickWork`/`TickSim` measurements.
Instrumentation only; both calls are no-ops when profiling is off.

Test (`tests/Allegiance.Core.Tests/TickProfilerTests.cs`):
`Update_age_window_work_is_inside_the_profiler_tick` requests the update-age window, runs
exactly one measured tick, and asserts (a) the `step:updateAgeWindow` bucket is in that
tick's window histogram, and (b) the `[tickprof]` tick-wall mean matches the caller's own
Stopwatch around the same pass within 5 ms. Old order: 3/3 fail — the bucket is absent from
the tick (it lands in the next tick's accumulator); every other bucket is present.

### 4. Missile-warning gather (`src/Allegiance.Server/Server.Broadcast.cs:3595-3720`)

`BroadcastMissileTrackWarning` walked every sector model once PER PEER. It now builds each
sector's incoming-missile list once per pass (`MissileWarningTargetsFor`: target →
best lock, lists reused between passes, sector list reset at pass start and end so no
retired world's ships stay reachable) and looks it up per peer. Rules kept exactly:
presence tracked separately from the lock fraction (a zero-lock missile still tracks), strict
`>` from 0 for the best lock, `ParentShip ?? ship` as the subject, the clear packet every
tick, `_peerShips` order for sends, and per-sector (cluster) scoping so a missile in another
cluster never counts. The old per-peer walk is kept behind `TestLegacyMissileTrackScan` as
the byte-identity oracle (inert in production).

Test (`tests/Allegiance.Core.Tests/MissileTrackWarningGatherTests.cs`, new):
`Sector_gather_is_byte_identical_to_the_legacy_per_peer_scan` — 14 peers (10 in the home
sector, 3 elsewhere, a gunner child), missiles with lock 0 / two missiles on one target /
carrier-targeted / a non-ship (missile) target / a cross-cluster missile, 3 ticks; both
paths captured and compared byte-for-byte per peer, one clear packet per peer per tick, and
both tracked and untracked payloads present. `Sector_gather_stage_time_versus_the_legacy_scan`
measures the `missileTrack.stage` bucket with the tick profiler (100 extra peers crowded
into the home sector, 300 warm-up + 1000 timed passes, both orders to rule out drift).
The pass is reachable from a test through the existing internal test-seam partial
(`src/Allegiance.Server/Server.BroadcastTestSeams.cs`, one added `"missileTrack"` step case
in `TestCollectBroadcast`) — the only non-named file touched, required because
`BroadcastMissileTrackWarning` is private.

### 5. Counters for the deferred optimisations

All of them are behind the existing profiler switch (`TickProfiler.Count` is one null check
when off; hot call sites are guarded so the disabled path adds no work beyond a branch).

- `src/Allegiance.Core/Profiling/TickProfiler.cs`: `Count(name, delta)` accumulates a
  per-tick counter that `FinishTick` folds into the window and `Report` prints as ONE
  `[counters] window … ticks=… name=value…` line after the anchored `[tickprof]`,
  `[gcprof]` and bucket lines. The CSV schema is untouched (counters are log-only).
- `src/Allegiance.Server/Server.RankedPose.cs`: `pose.cadence` (cadence `Begin` +
  `MarkPose`/`SelectFloor`) and `pose.rank` (native ranked selection and `Deviation`
  budget) profiler scopes inside the ranked pose build.
- `src/Allegiance.Server/Server.Broadcast.cs:1550-1638`: `teammate.pairs` per
  (recipient, mate) visited and `teammate.statusPackets` per teammate status packet built
  in the same-side status builder.
- `src/Allegiance.Core/Model/Sector.cs:5554-5633`: `VisibilityScan` wraps the two scanner
  tests and counts `vis.scannerTests`, `vis.scannerMisses` and `vis.losTests` (the range
  gate that makes the exact predicate run its asteroid-cone line-of-sight test; flag
  carriers excluded). The predicate itself is unchanged.
- `src/Allegiance.Core/Model/Sector.cs:3477-3520`: the station pass keeps its category
  filter as a cached delegate (`StationPairCandidate`) whose candidate visits are
  `station.broadPairVisits`, next to `station.narrowTests` (the detector's
  `GeometricPairTests` for that call).
- `src/Allegiance.Core/Collision/BroadPhase.cs`: `broadphase.pairVisits` (box tests in
  either path, including the crowded fallback at 72-85) and `broadphase.candidatePairs`
  (pairs emitted), counted once per pass, no per-pair profiler call.

Parser check: `tools/rs-perf-oracle/parse.py` anchors `[tickprof]`/`[gcprof]` and matches
bucket rows with a `(?!\[)` negative lookahead, so the appended `[counters]` line is
ignored and the CSV header/rows are unchanged; `tools/rs-metrics-oracle/parsers.py` reads
the same rows. Both were run over a real profiler log+CSV produced by the built
`Allegiance.Core` (see Verification).

`GLOSSARY.md`'s Tick-profiler entry now names the P1135 `[counters]` line and scopes
(`tools/check-glossary-links.py`: "OK (1967 distinct paths checked)").

## Oracle pin list (not repinned)

No `tools/rs-*-oracle/manifest.json` hashes a C# source, so nothing needed repinning. The
oracle checkers that RECORD the changed C# files in their receipts / cite their contracts:

- `tools/rs-broadphase-oracle` — `Sector.cs`, `BroadPhase.cs` in `observedCsharpSources`.
- `tools/rs-contacts-oracle`, `rs-dock-oracle`, `rs-expendable-oracle`, `rs-fire-oracle`,
  `rs-jobs-econ-oracle`, `rs-orders-oracle`, `rs-stage-oracle`, `rs-transit-oracle`,
  `rs-treasure-oracle`, `rs-visibility-oracle` — `src/Allegiance.Core/Model/Sector.cs`.
- `tools/rs-ingress-oracle`, `rs-output-oracle`, `rs-tcp-oracle`, `rs-udp-oracle` —
  `src/Allegiance.Core/Transport/TcpTransport.cs`.
- `tools/rs-metrics-oracle/prepare.py` and `tools/rs-perf-oracle/parse.py` — the profiler
  report/CSV formats produced by `TickProfiler.cs` / `Server.Broadcast.cs`.
- `tools/rs-integration-oracle/contract.py` — cites `Server.Broadcast.cs` / `TcpTransport.cs`
  line contracts.

## Verification

All commands run from the worktree with `--disable-build-servers -nodeReuse:false
-p:UseSharedCompilation=false`, .NET tests under `flock /tmp/allegiance-test-tiers.lock`.
Times are the real `date` output of each run.

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | **Build succeeded, 0 Warning(s) 0 Error(s)** (12:18:05). |
| Fast tier (`tools/run-tests.sh --tier fast --no-build`) | **17,769 tests, 714.9 s** — see breakdown below. |
| New/changed tests 3× alone | **18/18 invocations green**: spectator byte identity 1/1 ×3, pool wake 1/1 ×3, update-age boundary 1/1 ×3, counters-line/CSV 1/1 ×3, real-pass counters 1/1 ×3, missile gather 2/2 ×3. |
| Affected existing tests 3× alone | `UpdateCadenceTests` 12/12 ×3, `P1088RankedVisibilityTests` 4/4 ×3, `TcpTransportSendWorkerPoolTests` 10/10 ×3, `MissileBroadcastTests.Directly_fired…` 1/1 ×3, `P994GunfireBatchTests.Record_build_has_no_steady_path_allocations` 1/1 ×3, `MissionRotationLiveTests.Finished_mission_rotates…` 1/1 ×3. |
| P928 Live goldens 3× alone | `P928AllocationTests` **2/2 ×3** (ordinary + supplemental). |
| Showcase never-parks 5× | `P700ShowcaseLiveTests.Local_showcase_never_parks_with_target_for_five_seconds` **5/5**. |
| `tools/build-tools.sh` | 219 tool projects attempted; 215 built. The 4 "failed" entries (`p1065/p1066/p1067/p1069-*-proof`) are NuGet **NU1903** warnings-as-errors from the `Microsoft.Extensions.Validation 10.0.10` advisory (environment/registry, not this change); each builds **0 warnings / 0 errors** with `-p:NuGetAudit=false`. The same loop over **every** `tools/*/*.csproj` with `-p:NuGetAudit=false` built **219/219 with 0 failures** (13:19:35 → 13:30:16). |
| AOT publish (`linux-x64`, self-contained, `PublishAot=true`) | **Success** — `Allegiance.Server` native binary 27,267,024 bytes generated; no IL2026/IL3050 (or any) warning/error in the publish log; the binary starts (arg parse reported `--version needs a value`). |
| Profiler report/CSV parsers | `tools/rs-perf-oracle/parse.py` (`parse_log`: 1 window, 2 bucket rows; `read_profile_csv`: exact 8-column header, 2 rows) and `scripts/allegiance-index.py`'s `TICK` regex both parse a real profiler log/CSV containing the new `[counters]` line (the `[counters]` line is skipped by the bucket regex, as intended). Evidence: [profiler-parser-check.json](docs/reports/P1135_assets/profiler-parser-check.json), [profiler-window.log](docs/reports/P1135_assets/profiler-window.log), [profiler-window.csv](docs/reports/P1135_assets/profiler-window.csv). |
| Gate logs | [gate-new-final.log](docs/reports/P1135_assets/gate-new-final.log), [gate-affected.log](docs/reports/P1135_assets/gate-affected.log), [gate-missile-p928.log](docs/reports/P1135_assets/gate-missile-p928.log), [gate-showcase.log](docs/reports/P1135_assets/gate-showcase.log), [fast-tier-summary.json](docs/reports/P1135_assets/fast-tier-summary.json). Raw logs + full tier output: `~/allegiance-evidence/P1135/`. |

### Fast tier summary (17,769 tests, 714.9 s — runner exit FAIL)

| Project | Outcome |
|---|---|
| ClientCore.Browser.Tests | 69 passed |
| ClientCore.Game.Browser.Tests | 567 passed |
| Lobby.Tests | 332 passed |
| Update.Tests | 55 passed |
| ClientCore.MonoGame.Tests | 7,119 passed / 4 not executed / **2 failed** |
| ClientCore.Tests | 2,661 passed |
| Core.Tests | 6,955 passed / 3 not executed / **2 failed** |
| quarantine runs | 19 passed (2 + 17) |

Non-task failures, all three-times isolated:

1. `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920 default,
   Classic **and** Modern) — **3/3 fail** with exactly the host-renderer hashes already recorded
   at the top of `docs/TEST_FLAKES.md` (`C100F69A43C7A4E8` / `1093B39B5B9BA161` against
   `DEAF3D5912741439` / `28FB84F3BD41A188`, 19 passed / same 2 failed each run). Client HUD
   software-GL rasterisation on this host; no server/Core code in that path.
2. `P994GunfireBatchTests.Record_build_has_no_steady_path_allocations` — sweep saw 3,168 bytes
   against zero; **pass/pass/pass alone** (0.9 s each). Ledgered allocation-observation family
   (`docs/TEST_FLAKES.md:1652,2021,10791`).
3. `MissionRotationLiveTests.Finished_mission_rotates_to_fresh_notstarted_and_new_joiner_starts`
   — empty decoded `MISSION_STAGE` receipt at `MissionRotationLiveTests.cs:181`;
   **pass/pass/pass alone** (1.9 s each). Ledgered intermittent
   (`docs/TEST_FLAKES.md:2234,3187,4159`).
4. `MissileBroadcastTests.Directly_fired_missile_broadcasts_create_to_teammate_and_destroy_to_whole_mission`
   failed once inside the `MissileBroadcastTests` class batch (terminal travel 1,386 m against the
   full-lifespan 1,848 m); the method alone then passed **3/3** (the ledgered earlier-destruction
   signature, `docs/TEST_FLAKES.md:1865,3435,8809,9484,9606,10190`).

The tier's 11 "SLOW FAST" offenders are the existing calibrated families (P800 hull GPU,
P942, SC2Nanite, P704, P796, P814b, P877, P832b, P999), all present in
`docs/TEST_FLAKES.md`; the runner's own build step also needs `-p:NuGetAudit=false` on this
host (NU1903 advisory), which is why the tier ran with `--no-build` after the gate build.

