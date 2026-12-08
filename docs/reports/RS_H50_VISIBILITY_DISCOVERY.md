# RS-H50 — Rust server port: visibility and discovery (side/ally visibility, occlusion, signatures, seen-before)

Started **2026-12-08T11:21:18Z**; finished **2026-12-08T13:02:00Z** (UTC `date` readings; per-item clocks below).
Base `c6664b9e`; hermes lane; no commits, pushes or stash — changes remain in the working tree.
Production C# and clients are unchanged; no Rust process backend is enabled; no new dependency was
needed (the brief's stop-condition never triggered). `#![forbid(unsafe_code)]` stays (the allocation
meter's `unsafe` forwarding lives only in its test binary, the established pattern).

## Brief items

| # | Item | Status | Evidence (actual run output) | Start UTC | End UTC |
|---|------|--------|------------------------------|-----------|---------|
| 1 | Visibility port in `visibility/*` | done | `src/Allegiance.Server.Rust/src/visibility/{state,math,sweep,latch}.rs` (+ the four `pub mod` lines in the reserved `src/visibility.rs`): per-side `SeenBySide`/`GetCurrentEye` with the predictable latch and the per-side last-spotter record, own-side rule, P856 allied instance + scan-sharing legs, docked/boarded-ship flag loss, aleph-pair reveal, scanner range × signature × side `c_gaSignature` divisor, asteroid occlusion (P835 pre-filter kept), the P324 cadence and the P1103 latch. `cargo test --test visibility` 12/12, `--test visibility_alloc` 1/1 (0 allocations over 1,000 steady-state sweeps of 110 objects × 3 sides) | 2026-12-08T11:21:00Z | 2026-12-08T12:22:00Z |
| 2 | Differential `tools/rs-visibility-oracle/` | done | strict `check.py --write` then strict: smoke 15 steps 339 rows `954fb72c…`, scripted 43 steps 3,539 rows `c6c25689…`, live 4,800 steps / 1,200 ticks 167,976 rows `27c845e6…`; "all C#/Rust canonical bytes and owned source/golden hashes match". Cases: cloak on/off at the range edge, warp out and in (leave/enter), destroyed object whose ID is reused in the same and the next tick, ally sharing on/off (group + pair override), a side losing its last scanner in a sector, discovery cadence boundaries (one ran + nine skipped per ten), asteroid occlusion, every static kind. Private corpus: 447 hull + 143 station = 590 classes through the port's `VisibilityMath` (497 in range), transcript `2b58a581…` | 2026-12-08T11:40:00Z | 2026-12-08T12:16:00Z |
| 3 | Live-sourced run + P1103 replay | done | the public RS-H36 1,200-tick clock/control fixture re-targeted onto its three models (+ a static net), 120 P324 sweeps, 167,976 rows bit-equal C# vs Rust, 38,376 seen-bits and 38,376 latch rows compared per tick (trace SHA `27c845e6…`). P1103: the 196-peer, three-word-boundary, slot-reuse/leave/migrate/trim/clear sequence replayed through `visibility::latch` — 21,727 membership cases, every `Add` result, `Count` and `RemovalVersion` equal to the tuple-set reference | 2026-12-08T12:06:00Z | 2026-12-08T12:24:00Z |
| 4 | Negative controls | done | compiled mutants in disposable crates (tree never patched): `skipped-occlusion` caught tick 0 / viewer side 0 / object 1 / field `seen` (expected `vis\|0\|1\|0\|0\|0\|-1\|-1`, actual `…\|1\|1\|0\|900`); `early-latch-clear` caught tick 2 / viewer side 0 / object 2 / field `seen` (expected `vis\|2\|2\|0\|1\|0\|-1\|-1`, actual `…\|0\|0…`) | 2026-12-08T12:05:00Z | 2026-12-08T12:19:00Z |
| 5 | Performance note | done | the unthrottled pass, both Release: 1 ship/side Rust 89.5 ns/pass vs C# 932.1 ns/pass (C# 3,888,040 B over 2,000 passes); 200 ships/side Rust 22,151 ns/pass vs C# 88,667 ns/pass (C# 298,912,040 B). Runs vary ±15% on the shared host. Rust steady state is allocation-free (counting-allocator test); the C# pass allocates per call (fresh dictionaries/lists, as `ResolveCrossSideVisibility` does). Report only | 2026-12-08T12:27:00Z | 2026-12-08T12:52:00Z |
| 6 | C# goldens | done | `P928AllocationTests` (both Live cases) + `ShipKinematicsGoldenTests` 3× alone under the tiers lock: `Passed! - Failed: 0, Passed: 6, Skipped: 0, Total: 6` on all three runs (`.scratch/rs-h50/goldens-{1,2,3}.log`) | 2026-12-08T12:43:00Z | 2026-12-08T12:47:00Z |
| 7 | Ledger and glossary | done | glossary bullet (`tools/check-glossary-links.py` OK, 1,696 paths); `docs/parity/rs-h50-visibility.csv` 9 rows, LF only, `parity-scorecard.py`: 9/9 eligible + implemented; `changes.csv` 4 new rows (3 change rows + the classifier audit row), all 11 fields (Python `csv` validated), commit `PENDING`, owner `RS-H50` incl. the audit row | 2026-12-08T12:55:00Z | 2026-12-08T13:02:00Z |

## Implementation and provenance

`src/Allegiance.Server.Rust/src/visibility/` ports the C# slice at identical float widths and
expression order — no FMA, no reassociation (`Vector` is the port's `Collision.Vector3`):

- **State** (`state.rs`; C# `Sim/SideVisibilityState.cs`, native `ThingSiteImpl::
  SideVisibility`, `FedSrv/FedSrv.CPP:11172`): the two flags per side, the predictable latch
  (`if (m_bPredictable) sv.fVisible(true)`, `:11124-11126`), the forced aleph reveal
  (`:10795-10799`), the per-side last spotter (`:10944` set / `:11119-11120` clear) and the
  per-model discovery edge (`WarpDiscoveryRevision`, `Mission.RecordWarpDiscovery`).
- **Math** (`math.rs`; C# `Sim/VisibilityMath.cs`): `DetectionRadius` =
  scanner radius + target radius + scannerRange · targetSignature (`stationIGC.h:315-320`),
  `InDetectRange` (`:321`), the full `InScannerRange` (same cluster, flag-carrier bypass,
  range, LOS; `shipIGC.h:341-369`) and the `LineOfSightExist` asteroid cone
  (`common.cpp:2324-2398`) with the P835 conservative pre-filter kept verbatim.
- **Sweep** (`sweep.rs`; C# `Sector.ResolveCrossSideVisibility`, `Sector.cs:5313`): the C#
  order exactly — participant enumeration, per-side scanner buckets, own-side rule,
  allied-instance branch, last-spotter short-circuit (allied/unconditional, `FedSrv.CPP:
  10896-10903`), scanner loop, allied scan-sharing (`:10989-11000`), write phase with the
  spotter record, detached-ship hide half (`:10711-10728`), aleph-pair reveal
  (`:10786-10800`). The target-side `c_gaSignature` divisor (`shipIGC.h:357`,
  `stationIGC.h:322`, `probeigc.h:177`) is the module's own float division; the scanner-side
  `c_gaScanRange` arrives folded into the host's `scanner_range` (Ship/Station/Probe
  `EffectiveScannerRange`). The `default(VisibilityParticipant)` C# quirk (the allied-instance
  leg records `(0,0)` as the last spotter) is reproduced exactly.
- **Latch** (`latch.rs`; C# `Server/DiscoveryLatch.cs`, P1103): bit-packed
  (kind, object id) rows over recycled recipient slots; ids outlive destruction; only a leave
  or a rotation reset clears bits.

**Port policy, not native**: the P324 sweep cadence (native throttles `clusterIGC.cpp:
347-357` by `c_nPassesPerUpdate = 10`, `clusterIGC.h:22`; the C# port keeps the same every-10
counter and this module exposes it as `Sweep::due`) and the P1103 discovery latch are port
designs; the native rule the latch encodes is `ShowObject`'s once-per-(side, object) export
(`FedSrv.CPP:10766-10775`). The C# `FirstSightEffects` tail (high-value target spot,
`HandleNewEnemyCluster`, `SpotWarp`/`SpotSpecialAsteroid`, `FedSrv.CPP:10952-11111`) is a host
score/territory effect, not visibility state; the module exposes the same rise edges and the
differential compares the edges and the warp revision.

The C# driver links the **unchanged** production Core, calls the private sweep by reflection,
constructs real models through their public placement seams (`Mission.PlaceShip/PlaceStation/
PlaceAsteroid/AddWarp`, `Sector.Add/Remove`) and compiles the unchanged
`src/Allegiance.Server/DiscoveryLatch.cs` into the oracle. No C# visibility rule is
re-implemented in the driver; the only mirrored lines are the cadence byte and the discovery
sweep's one-line latch feed.

## Exact transcripts

Canonical LF rows: `step|N|mode|outcome`, `obj|N|index|kind|id|side|predictable`,
`vis|N|index|viewerSide|seen|currentEye|spotterType|spotterId`,
`disc|N|viewerSide|kind|objectId|fresh|latchCount`, `warpdisc|N|viewerSide|revision`.
No tolerance, quantization or NaN normalization anywhere.

| Tape | Steps/rows | SHA-256 (trace) |
|------|-----------:|-----------------|
| smoke | 15 / 339 | `954fb72c2f9af0562ce5eb32e204dc06933713037b09edf04133346368e9b4b7` |
| scripted | 43 / 3,539 | `c6c2568916b8f2cdb03bf027f8aa34bbacc5eec961f621d6d366fb2cda27956b` |
| live | 4,800 / 167,976 (1,200 ticks, 120 sweeps) | `27c845e6c2c5f765dfead6f425f7a46e9c012030cfea468fcda040a1ff4a8ac1` |
| private classes | 590 rows | `2b58a581fee57b867114ac7c367012d89f2276344658f4e7474a4204509dc1c3` |

## Verification

- `cargo fmt --check` clean; `cargo clippy --workspace --all-targets --locked -- -D warnings` clean;
  `TMPDIR=/tmp cargo test --workspace --locked` 3× — 384 passing test results, 0 failures each run;
  `cargo deny` is not installed on this host (not run).
- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`: 0 Warning(s), 0 Error(s).
- C# goldens: `P928AllocationTests` (both Live cases) + `ShipKinematicsGoldenTests` 3× alone,
  6/6 passed each run.
- Existing oracle checks: see the sweep below.
- Public repo hygiene: no secrets, no personal emails, no absolute home paths (evidence under
  `.scratch/...`), no private game data; the private class table stays in scratch and only
  counts/hashes are published.

### Existing-oracle sweep

Every oracle the brief names, run from this worktree (`.scratch/rs-h50/oracles/summary.txt`):

| Group | Result |
|-------|--------|
| strict `check.py`: rs-equipment, rs-fire, rs-economy, rs-contacts, rs-stage, rs-motion, rs-broadphase, rs-narrowphase, rs-tcp, rs-ingress, rs-output, rs-udp, rs-ws, rs-directory, rs-crypto-vectors, rs-expendable, rs-treasure | all OK |
| `check.py --write` once then strict: rs-team, rs-identity, rs-logon, rs-join (missing goldens on a fresh worktree; the writes added only the missing goldens) | all WRITE-OK + STRICT-OK |
| rs-igc `check_h24.py`, rs-cvh, rs-oracle/bundles, rs-oracle/schema | all OK |
| rs-igc `check.py` | **one case fails, environment ordering, not this change**: `test_public_catalog_oracle_drift` compares `fixtures/catalog/cases.json`; the only difference is the order of the two collation-equal plan names in `plans-collation-directory` (`"é"` U+00E9 vs `"e\u0301"`), i.e. the directory-enumeration tie order of those two files (both entries are present in both arms; the fixture was captured on a filesystem that orders them differently). The oracle reads no file this diff touches (it is a pure C# export from unchanged `tools/rs-igc-oracle/` sources); the fixture is left untouched. Log: `.scratch/rs-h50/oracles/igc.log` |
| rs-udp-oracle/schedule | OK |
| `live.py`: rs-directory, rs-join, rs-team, rs-identity, rs-logon | all OK |

No existing oracle's pin of a C# source was stale on this base; no pin was refreshed. The new
`tools/rs-visibility-oracle/` is green under `--write`, strict, `--negative-controls`, `--core`
and `--bench`.

## Scope limits and notes

- The training mission's two-slot `ThingSite` visibility (`Sector.TrainingVisibility.cs`;
  the `SideVisibilityState` training-slot paths) is a separate training slice and is not
  ported here (no training tape).
- `RefreshTreasureVisibility` (the instant creation path, P1031) is a host convenience that
  reuses the same per-target scan; the sweep's own treasure leg is what is ported and compared.
- The score/territory tails of a first sight (`FedSrv.CPP:10952-11111`) and the Steam
  achievement leg stay host-side (P851/era); the module emits the same rise edges.
- The live tape integrates the fixture's initial velocity analytically (the visibility slice
  has no motion of its own — RS-H35 owns motion) and sweeps on the P324 cadence; it is a
  controlled synthetic world on the public clock/control stream, not a replay of a private one.
- The C# pass allocates per call; the perf numbers are the whole pass, not a like-for-like
  allocation claim (the Rust zero is proved separately by the counting-allocator test).
- No oracle manifest pins a shared file: `owned_sources()` covers only
  `tools/rs-visibility-oracle/*`, the `visibility/` module and this lane's two test targets.
