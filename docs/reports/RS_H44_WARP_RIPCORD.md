# RS-H44 — Warp and ripcord

Implemented in the working tree at base `91b58af1`; no commits, pushes or stash.
Session: **2026-12-08T14:03:48Z–2026-12-08T15:40:06Z**, within the five-hour cap.
All seven brief items are done. **Repository qualification remains red:** the
complete Fast run has four already-ledgered failures. No production backend is enabled.

## Brief items

All clocks below came from `date -u`; receipts contain actual output and full-log hashes.

| Item | Status | Run evidence | Start UTC | End UTC |
|---|---|---|---|---|
| 1. Transit | done | 13 unit tests + allocation test passed 3×; workspace 427 passed / 0 failed / 2 existing ignored examples, 3×; strict differential equal. [Rust output](RS_H44_assets/rust-counts.json). | 2026-12-08T14:03:59Z | 2026-12-08T15:35:22Z |
| 2. Differential | done | 38 public suites, 643 private classes and 112 maps; all ordered events/raw bits/RNG equal, pristine Core/Server control equal. [Write](RS_H44_assets/proof-write.json), [strict](RS_H44_assets/proof.json). | 2026-12-08T14:16:47Z | 2026-12-08T15:35:22Z |
| 3. Live-sourced chain | done | 1,200 ticks / 130,517 rows exact; 48 warps, 24 ripcord teleports, 240 float draws and 2,491 double draws. [Live](RS_H44_assets/live.json). | 2026-12-08T15:31:08Z | 2026-12-08T15:31:10Z |
| 4. Negative controls | done | Actual compiled guard and placement-draw mutants caught at named tick/event/field; details below. [Strict](RS_H44_assets/proof.json). | 2026-12-08T15:35:16Z | 2026-12-08T15:35:22Z |
| 5. Release performance | done | Ten paired fresh-process samples, exact final pose/RNG hashes, zero warmed Rust requests, 4,096-byte positive control. [Performance](RS_H44_assets/performance.json). | 2026-12-08T15:35:22Z | 2026-12-08T15:35:53Z |
| 6. C# goldens 3× alone | done | Both P928 Live cases: 2 passed ×3; kinematics: 4 passed ×3; no failures/skips. [Output](RS_H44_assets/managed.json), [TRX details](RS_H44_assets/test-details.json). | 2026-12-08T14:18:21Z | 2026-12-08T14:25:20Z |
| 7. Ledger / glossary / parity | done | Classifier executed; 9 additive rows, every CSV row 11 fields, new commit PENDING/owner RS-H44; 1,717 glossary paths OK; 34 LF parity rows validated. [Classifier](RS_H44_assets/classifier.json), [checks](RS_H44_assets/documentation.json). | 2026-12-08T14:25:54Z | 2026-12-08T15:40:05Z |
| Repository qualification | not done | All required strict oracle checks pass; full Fast: 17,738 passed / 4 failed / 7 skipped, plus three timing offenders. `cargo-deny` unavailable. Details below. | 2026-12-08T14:05:07Z | 2026-12-08T15:40:05Z |

## Implementation and parity

[Kernel](../../src/Allegiance.Server.Rust/src/sim/transit.rs) borrows H43's actual
ships, equipment and ordered memberships. It implements first-hop BFS/view caching,
legacy cone approach and direct H39 contact, exact moving/stationary exit draws,
accepted-update rearming, optional re-entry guards, ripcord selection/retarget/cancel,
countdown, queued teleport/revalidation/abort and recursive transfers. Reusable
scratch grows at new peaks without truncating participants; synchronous callbacks
observe live mutations. The warmed 400-ship test measures routes, two-way transit,
countdown and queued station use: zero allocations **and frees**, with sensitivity control.

The [34-rule parity matrix](../parity/rs-h44-transit.csv) cites native file:line and
classifies every C# policy. Main native anchors: `FedSrv/fsship.cpp:71-137,1185-1191`,
`Igc/shipIGC.cpp:277-294,629-636,3775-3930`,
`FedSrv/FedSrv.CPP:13319-13504`, `Igc/stationIGC.cpp:277-382`.
All rows are test-only and earn no production parity credit.
C# policies retained include hull-only mass/static exit frame, the legacy-only
re-entry guard, actual ally groups for selection versus mission-pair overrides for
continuation, wire-ID target rebinding after ID reuse, mission-order queued drains,
and suppressed same-sector cluster-change callbacks. No tolerance or quantization.

Only the owned transit kernel, tests, oracle and documentation were added, with
one `sim.rs` declaration and own Cargo targets. No dependency, production C# seam,
client, wire/network/service, other Rust owner or foreign oracle source changed.
H45 planning and H56 packet dispatch remain outside this task. Host integration
and exact clock/input boundaries are documented in the [oracle README](../../tools/rs-transit-oracle/README.md).

## Differential and live proof

The driver calls original C# entrypoints in observation-only scratch assemblies,
then cross-checks every non-observation row against pristine Core/Server. C# writes
the goldens only after Rust and pristine comparisons pass. Final **write and strict**
runs both passed, with identical public and private transcript hashes. The manifest
pins owned files only; external C# source hashes are observations. Public tapes cover
reciprocal same-tick crossings, stale targets, guards, each anchor kind, ally allow/deny,
teleport-tick cancellation, docked requests, moving/vanished/reused anchors, energy
abort, false-use retry, light masks, probe horizons and callback order.

Private execution: **53 probes + 447 hulls + 143 stations = 643 classes**;
**214 IGC files scanned, 112 warp-bearing maps, 5,352 directed warps, 2,676 pairs,
0 unresolved partners**. The 39-entry map catalog has one missing stale file;
all present files were scanned independently of that catalog. Private records,
filenames and traces stay in ignored scratch; receipts publish counts/hashes only.
Core SHA-256: `f73aa7bbce7414140f6691366f8829ea58829727660a8a86c114b29a83a55de8`.
Combined private transcript: `53017a3f1def4775479c3a30cdc296c55d609312b87699bf0457b390dea0b41e`.

The live extension retains every H36 combat clock/control across H35–H43 and
uses one shared world/equipment/mission RNG. Added contact fixtures seed poses
and readiness at the original boundaries; ripcord uses **every recorded delta**
through the complete countdown, including nonzero-velocity motion. The extra
sector has real membership but its combat/update loop is a controlled holding
slice; this is not an authoritative replay of the original private world.
The proof exposed and fixed two owned adapter handoffs: InitClock must rebase
both H40 equipment and H36 motion clocks; ripcord-active must feed motion after
H40's resource-only input helper. Two mechanically checked H42 adapter snapshots
supply those handoffs without editing H42 or production modules.
Live transcript: `1402dd38cc28e0f29d879cb3f5ff60094a1951eff4312c4ca1d7355c76495cc7`.

Compiled mutants: skipped guard diverges at **tick 4 / deny-transit / event**
(`deny-transit` → `enter-aleph`); swapped placement draws at
**tick 1 / ship / position.x** (`42ca11ed` → `42cbbfcb`). Both are real altered
kernel builds; pristine/reference output remains unchanged.

## Performance — local report only

Both arms are Release, 100 warmup + 1,000 measured ticks, five fresh pairs per
size with alternating process order. Values are µs/tick: median (min–max).

| Ships | Transits/tick | Rust µs | C# µs | Rust measured requests | C# managed bytes / 1,000 ticks |
|---|---|---|---|---|---|
| 1 | 2 | 0.165 (0.162–0.168) | 1.118 (1.072–1.160) | 0 calls / 0 bytes | 976,000 |
| 400 | 800 | 177.158 (166.867–177.971) | 474.263 (437.906–493.793) | 0 calls / 0 bytes | 395,200,000 |

All final pose/RNG hashes match; benchmark binary hashes match the final proof.
The original C# warp orchestration includes production diagnostic-string work;
construction, trace formatting, serialization and hashing are excluded. Rust uses
the external Linux/glibc request meter; managed bytes and native requests measure
different things. Positive control: **1 request / 4,096 bytes**. No rig, throughput
or production promotion claim is made. Toolchain details and raw samples are in
the performance receipt.

## Qualification and hygiene

`cargo fmt --check` and strict workspace/all-target Clippy passed. With `TMPDIR=/tmp`,
new tests passed **14/0/0 ×3** and the whole workspace **427/0/2 ×3**;
`cargo deny --locked check` could not run (`no such command: deny`).
[Commands and output](RS_H44_assets/rust.json), [complete counts](RS_H44_assets/rust-counts.json).
Solution build: **0 warnings / 0 errors** using `-p:NuGetAudit=false`;
`tools/build-tools.sh`: **all 195 projects built**, zero warnings/errors.
[Managed](RS_H44_assets/managed.json), [tool gate](RS_H44_assets/tools.json).
Managed tests and oracle builders acquired the shared lock themselves.

All **36 required existing strict checks/live checks** pass; required identity,
logon, join, team and social write passes also succeeded. The extra WS write
attempt failed on `header-limits` step 1 `physical.live`; its unchanged strict
retry passed all upgrade/peer cases. No pin refresh or foreign source change was
needed. The UDP schedule run's generated timing receipt was captured by hash,
then restored to its base bytes. [Oracle output](RS_H44_assets/oracles.json),
[receipt restoration](RS_H44_assets/generated-receipt.json).

Full Fast ran once: **17,738 passed / 4 failed / 7 skipped**, 643.562 s;
infrastructure green, unchanged calibrated limit 11.523 s. Failures: the two
already-ledgered P1091 1920/default Classic/Modern software-GL hashes,
missile-never-appeared live wire test, and warp-peer old-sector-status test.
Fresh isolation passed missile **1 case ×3**, warp **4 cases ×3**. Three passing
cases exceeded the time limit: SC2 Nanite civ 25 **14.956 s**, P814 **13.408 s**,
P796 civ 35 **14.269 s**. The full run remains red. No golden, assertion,
quarantine, tier, timeout or timing budget was changed.
[Fast output](RS_H44_assets/fast.json), [case/timing details](RS_H44_assets/fast-details.json),
[missile isolation](RS_H44_assets/isolates.json), [warp isolation](RS_H44_assets/warp-isolates.json),
[flake ledger](../TEST_FLAKES.md).

Glossary/parity validation, CSV shape/owner/commit checks, diff whitespace,
publish guard and own-tree secret/email/private-address/home-path scans pass.
Shared edits are additive; HEAD and index remain unchanged. Public evidence is
below **2,000,000 bytes**; [hygiene receipt](RS_H44_assets/hygiene.json).
Full logs/private material remain under ignored `.scratch/rs-h44/`.
