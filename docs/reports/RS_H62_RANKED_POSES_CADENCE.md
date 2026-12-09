# RS-H62 — Ranked poses and update cadence

Base `ba9ffc9b`; Codex lane. Started **2026-12-09T11:51:45Z** (UTC, `date`).
Completed **2026-12-09T13:33:35Z**, within the 5-hour cap.
No commits, pushes or stashes. No production backend, dependency, service,
configuration surface, client change or C# production seam was added.

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
|---|---|---|---|---|
| 1. Ranked poses and cadence | done | `broadcast/pose.rs` + `pose/cadence.rs`, `pose/encode.rs`; 10 focused behavior cases pass; moving native/port × tiers allocation proof passes with zero allocations. Final-source workspace repeats 4/5/6 all exit 0; focused 10 + allocation case each pass 3× alone. | 11:51:45 | 13:08:04 |
| 2. Differential | done | `check.py --write`, then strict `check.py --negative-controls`: **17 tapes**; production C# == Rust == persistent golden. Every ordered pose byte/CRC, key, guarantee, owner/mate latch, deviation/stamp bit and distance/tier age band compared. | 13:30:29 | 13:30:47 |
| 3. Real session | done | `live.py`: **8 frames**, 4 ordered pose messages per client; opposite-side joins; all four actual socket SHIP_UPDATE inputs match the C# script field for field; received pose bytes equal C#. | 13:31:31 | 13:31:39 |
| 4. Negative controls | done | Compiled `age-floor-ignored`: tick 2 / recipient 701 / ship 110 / `heavy.ship-order/count`; `quota-off-by-one`: tick 0 / recipient 700 / ship 106 / `light.ship-order/count`. | 13:30:29 | 13:30:47 |
| 5. Performance | done | Three alternating Release pairs at 200 moving ships / 200 recipients on 2 and 4 sides; zero Rust allocation requests; 4,096-byte positive control caught. Final-source measurement after local verification completed. | 13:27:42 | 13:28:48 |
| 6. C# goldens | done | Five classes **3× alone**: P1089 **5/5**, P1087 **1/1**, P1088 **4/4**, InterestTier **18/18**, P928 **2/2** including both Live cases, each run. Shared test lock acquired; artwork available. | 11:58:13 | 11:59:03 |
| 7. Ledger and glossary | done | Classifier `--from ba9ffc9b --to WORKTREE --audit-clean`; **9** new `PENDING` / `RS-H62` rows including audit; all **535** ledger rows have 11 fields. **15** LF parity rows validated; glossary resolves **1,768** paths. | 12:27:22 | 12:56:25 |

All table clocks are from `date` on 2026-12-09. Full local command output is
under `.scratch/rs-h62/`; report evidence below summarizes actual runs.

## Implementation and provenance

The owner supplies frozen scalar views with generation-qualified identities,
sector registration ordinals and H50 visibility. Projection preserves sequential
per-recipient deviation changes, target-first selection, native/port heavy/light
quotas, viewer/source origin, P891 parent telemetry, the fair age floor, tier
phase/catch-up deadlines and prediction-error promotion. Owner/mate builds read
frozen previous poses; invalid membership can be corrected and retried with the
same open publisher builder before any latch/offer. Peer retirement clears both
recipient and departing-subject mate latches. H56 relay marks are taken once
before all viewers; H60 owns detached packet leases through completion.

Native rules cite `FedSrv/FedSrv.CPP:3774-3796,3923-3950,4044-4196`,
`FedSrv/fsship.cpp:542,807`, `Igc/shipIGC.cpp:3113-3115` and
`Inc/Messages.h:583-588,890-905`. The **15** rows in
`docs/parity/rs-h62-poses.csv` distinguish native rules from C# policies:
P219/P604/P632 quotas/modes, P317/P332/P391/P603/P608/P884/P1089 scratch and dirty
streams, P659 floor/ages, P677/P813a tiers/promotion and P1087 stable ties.
C#'s compiled mining mask is **0x4000** (`ShipControlState.cs:17,67`), while native
uses **0x2000** (`Igc/igc.h:822`); the port preserves the C# oracle despite its
stale numeric comment. P1102's ripcord byte rides motion and never independently
triggers a pose send.

The served prefix uses allocation-free selection plus a bounded sort. Exact
scalar tier classification preserves the C# cached classifier's decisions; configuration defaults match the C# server
(native mode and a 200-unit promotion threshold). H66 can drain/merge the raw
age histograms without changing pose stamps or the fair cursor.
Population-sized lease buckets avoid age-floor packet-size churn without adding
wire padding. New population peaks may grow storage; the warmed paths allocate
nothing. Only test allocation instrumentation uses unsafe; production
`#![forbid(unsafe_code)]` remains unchanged.

The oracle calls unchanged C# production methods through existing seams and
reflection. Its four native/port × status-gate tapes include failed build/retry,
actual C# graceful peer release and replacement. Other tapes exercise starvation,
quota ties/density, moving parent/turret and age edges, sector departure/re-entry,
cloaking, 2/4 sides, alliances, weapon reach, rich motion/resource fields and both
shared/legacy encoders. Exports/status events remain H61/H63; the status gate
itself does not alter pose emission. H63 uses `project_phase` for pre/post mission subsets, preserving off-phase
viewer state; formatting/capture stays H66.

The opt-in additive `join_serve` feed waits for both joined clients' flight
inputs and transports actual Rust projector frames through H60/H27. The clients
use unchanged shipped TcpTransport and wire codecs; the proof audits all four
actual socket input messages against the independent C# own-pose fields,
including compact fields and the scripted millisecond clocks. This is a frozen-flight
projection/TCP proof, not a claim of an integrated production simulation.

## Verification

Final solution build: `dotnet build AllegianceCore.slnx -p:NuGetAudit=false
--disable-build-servers -v:minimal` passed **0 warnings / 0 errors**, **12:38:45–12:40:46 UTC**.
`NuGetAudit=false` was used. The first tools pass failed only restoring the shader
tool into the read-only default package cache; that exact project then passed
with a writable scratch cache plus existing fallback packages. The full tools retry passed **all 204 projects** at **12:57:43 UTC**.
Final-source Rust repeats passed. **All 54 existing oracle commands exited 0**
(checks, required write→strict pairs, H24, bundles/schema, UDP schedule, crypto
vectors and all ten live scripts), **12:05:05–13:27:38 UTC**. Shared-lock waits
were honored; independent checks progressed while other checkers waited. A concurrent
shared-target rebuild removed a Cargo test executable before launch; the final
repeat sequence uses a separate task target directory to eliminate that race.
`cargo deny` is unavailable (`error: no such command: deny`). No C# seam was added;
no training, window, rig, VPS or extra tier suite was run.

| Final-source Rust command | Actual result / UTC |
|---|---|
| `cargo fmt --check` | exit 0; final isolated repeat and TCP input-audit refresh |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | exit 0; final isolated repeat and TCP input-audit refresh |
| `cargo test --locked --test pose`, 3× alone | 10 passed each; no failures/skips |
| `cargo test --locked --test pose_alloc`, 3× alone | 1 passed each; zero measured allocations in all four modes |
| `cargo test --workspace --locked`, 3× | repeats 4/5/6 each exit 0; 94 result blocks per run; 12:59:11–13:08:04 |
| P1089 / P1087 / P1088 / InterestTier / P928 classes, 3× alone | all 15 processes exit 0; both P928 Live cases passed |
| New oracle write → strict with controls → TCP | all exit 0; 17 tapes / 25,772 rows; final strict 13:30:29–13:30:47; input-audited TCP 13:31:31–13:31:39 |
| Existing oracle sweep | 54/54 commands exit 0; `.scratch/rs-h62/sweep/results.json` |
| Schema direction coverage | `wire-coverage.csv clean (157 rows)` |

An early no-build .NET attempt preceded the solution build and could not load
the test binary; all five requested classes were subsequently rerun successfully
three times. The richer oracle caught and corrected the target shield-absence
sentinel and compiled mining-bit value. Strict fixture refresh is explicit;
strict mode never writes goldens or manifests. Persistent fixtures and the
owned-source manifest are under `tools/rs-pose-oracle/`, ready for the integrator
to commit; they do not depend on scratch files. No shared file is pinned.

C# oracle source aggregate SHA-256 (10 named broadcast/config sources):
`6819e6685d42179849a97a766fdb969647c2bf250d5a09cbcea0d02d57f580df`.
Owned source/fixture hashes: `tools/rs-pose-oracle/manifest.json`; production-source
hash detail: `.scratch/rs-h62/oracle-source-hashes.json`.

## Performance (report only)

Three alternating fresh-process Release pairs; 1,000 warmup + 1,000 measured
ticks, 200 moving ships and 200 recipients. Empty sinks in both arms. C# includes
its production ship-state/status wrapper and reflective entrypoints; Rust
includes projection, H60 CRC/publication/flush and scalar clock advancement.
The final paired run followed this lane's completed verification sweep. These
local numbers are report-only, not a capacity or rig acceptance result.

| Sides | Rust median ms/tick | C# median ms/tick | Rust allocated B/tick | C# allocated B/tick |
|---|---:|---:|---:|---:|
| 2 | 1.054 | 3.784 | 0 | 103,190.61 |
| 4 | 1.080 | 2.936 | 0 | 103,559.34 |

Rust's external glibc meter observed zero allocation requests in all six runs;
each deliberate allocation control observed exactly one request / 4,096 bytes.
The independent test allocator also reports zero warm allocations for all four
native/port × tier combinations. Raw samples: `.scratch/rs-h62/performance.json`.

The H46A checker regenerated its timing receipt; that generated side effect was
restored. No existing oracle source pin required refreshing. The source/content
scan found **0** secrets, personal emails, absolute home paths or private IPs;
`git diff --check` is clean. The publish guard reports **no new commits**.
New deliverables total **1,862,538 bytes** (plus small additive shared edits),
below 2 MB. The supplied internal brief remains untouched and excluded from
public evidence. Final scope validation permits only the H62 homes, own targets,
the opt-in harness addition and additive glossary/ledger edits.
