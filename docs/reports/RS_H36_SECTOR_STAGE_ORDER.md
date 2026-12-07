# RS-H36 — sector stage order

Started **2026-12-07T13:58:48Z**; finished **2026-12-07T15:13:22Z** (UTC, actual `date -u`
readings in the linked receipts). Codex lane; base/HEAD `26a34ab11a1ddc69fd6302e2e68e7b6fe5e2eff5`.
No commits, pushes or stash. Changes remain in the working tree. The five-hour cap is respected.

The stage slice and its differential proof are complete. The Fast gate remains
**red**; exact outcomes appear below. Cargo-deny is unavailable.
Production C# and clients are unchanged; no Rust process backend or operator setting is enabled.

## Brief items

| Item | Status | Actual run output / evidence | Start UTC | End UTC |
| --- | --- | --- | --- | --- |
| 1. Stages | done | [Rust receipt](RS_H36_assets/rust.json): 6 new tests passed per isolated run ×3; full workspace 264 passed / 2 existing ignored ×3 | 2026-12-07T13:58:48Z | 2026-12-07T15:07:47Z |
| 2. Differential transcript | done | [Strict output](RS_H36_assets/proof-output.txt): 24 public scripts; exact C#/Rust stage, callback, clock and pose bytes; owned hashes match | 2026-12-07T14:09:23Z | 2026-12-07T15:01:16Z |
| 3. Live-sourced run | done | [Recording receipt](RS_H36_assets/live.json): `RECORDED 1200 7440599`; 2,685 selected FM24 frames / 3 peers; every recorded SimDt used | 2026-12-07T14:09:57Z | 2026-12-07T15:01:16Z |
| 4. Motion integration | done | Four flag variants ×1,200 ticks; 3,600 raw ship-state rows each; pristine production Core state control equal | 2026-12-07T14:10:47Z | 2026-12-07T15:01:16Z |
| 5. Negative controls | done | Compiled mutants: tick 0 / sector 0 / combat; tick 0 / sector 0 / model expected object 3 but mutant visited removed object 2 | 2026-12-07T14:11:19Z | 2026-12-07T15:01:16Z |
| 6. Performance | done | Five fresh processes per cell, 1/40 sectors and 400 ships; [dispatch overhead](RS_H36_assets/overhead.json), [stages + motion](RS_H36_assets/performance.json); Rust 0 allocations; positive control 1 call / 4,096 B | 2026-12-07T14:15:51Z | 2026-12-07T15:01:25Z |
| 7. Ledger/glossary | done | Additive glossary; 26 LF parity rows; PENDING RS-H36 ledger rows including classifier audit; every ledger row has 11 fields | 2026-12-07T14:17:03Z | 2026-12-07T15:13:22Z |

## Implementation and provenance

`src/Allegiance.Server.Rust/src/sim/stages.rs` exposes the serial mission/sector
call graph with synchronous stage hooks, stable ordered memberships and H24
generation-checked arena handles. Every phase captures fresh membership; each
visit rechecks live membership. A callback can spawn, remove, transfer, stop a
plot, enqueue a due timer or nest a sector pass. Detached scratch buffers survive
nested callbacks and return on unwinding. Slot reuse requires the outer owner's
quiescent boundary; stale generations cannot alias new models.

H35 `execute_move` runs in the native execute walk, or inside a legacy model
update. Position integration uses the C# f32 vector operations at the original
legacy/deferred point. Model clocks are read after callbacks, and committed only
after a successful update. A self-transfer changes later ship-stage context
immediately; plot decisions and movement-start clocks remain attached to their
sectors through nested callbacks. Oxygen uses strict expiry and its fire-once clock;
countdown timeout suppresses payday strictly after its f32 duration, preserving
payday at equality. Stable deadline insertion/draining removes the current entry
before callbacks can insert another due entry. `stages/tidi.rs` retains the
original f64 EMA, hysteresis, deadband, slew limit, interval reset and manual
state. The caller owns the host clock and pause, as the existing H24 owner does.

Native anchors are `Igc/missionigc.cpp:3127-3185`,
`Igc/clusterIGC.cpp:97-357`, `Igc/shipIGC.cpp:271,295-363,1704-1720,2852-3054`,
`Igc/warpIGC.h:58-89` and `FedSrv/fsmission.cpp:2339-2342,2508-2552`.
[The 26-row parity sheet](../parity/rs-h36-sector-stages.csv) explicitly separates
native order from C# policies: legacy per-model movement, separate contact
resolvers, snapshot/recheck semantics, early sector clock stamp, f64 chunk math,
observer/callback placement and TiDi. These are **test-only** rows and earn no
production/headline parity credit.

The independent C# driver compiles original Core sources with asserted
instrumentation in scratch. Mission/Sector loops, snapshots, guards, motion,
timers and TiDi remain original; out-of-scope sector resolver bodies become
recorded callbacks. Synthetic player ships have no equipment or autonomous plans,
so their equipment/AI calls are inactive. A separate driver links pristine Core
through its existing friend assembly and must reproduce all live pose/clock/sector
state bytes. No production seam was needed. Only owned files are manifest pins;
production C# hashes are observations in the run receipt. Cargo manifests/lockfiles,
module registries, ledger and glossary are excluded.

The kernel takes authoritative time supplied by its owner. It is independently
callable alongside H24's frozen empty-world proof. H37+ attach collision, damage,
weapons and AI bodies through hooks; this session enables no server backend.

## Exact transcripts and live input

Canonical LF rows begin `tick|stage|sector|object|time|delta`. Times are raw f64
hexadecimal bits. Pose rows carry position, velocity, right/up/backward basis and
turn rates as raw f32 bits. Mutation callbacks have explicit ordered rows, and
both drivers reject a script if a requested callback never executes. Gzip goldens
use `mtime=0`; Rust independently checks the uncompressed SHA-256 and row counts.
There is no tolerance, float quantization or NaN normalization.

[Strict run details](RS_H36_assets/proof.json):

| Script | Ticks | Transcript rows | SHA-256 prefix |
| --- | ---: | ---: | --- |
| order-0-0 | 32 | 2,383 | `13d8bea47d2e4a21` |
| order-0-1 | 32 | 1,743 | `8edcffeef9add67d` |
| order-1-0 | 32 | 2,917 | `9f971151853c05db` |
| order-1-1 | 32 | 2,277 | `90fc830f877903e4` |
| clock-pause-tidi-toggle | 160 | 12,166 | `fff45f1660822fea` |
| chunks | 4 | 431 | `ca09dd6529944826` |
| empty-mission | 8 | 40 | `077d86087e6667e1` |
| empty-sectors | 12 | 10,780 | `53d3af588c411451` |
| many-sectors | 6 | 46,190 | `7aec968371804e6a` |
| callback-stage-change | 6 | 538 | `57abfc12c378f4ea` |
| duplicate-reuse-nested | 8 | 454 | `34cc2d46c06841df` |
| clock-refusals | 4 | 119 | `a9c8f9656eb2178c` |
| payday | 4 | 15,377 | `5d9d56742cc714d9` |
| ship-gates-oxygen-0 | 8 | 1,172 | `de140f6e157bb44c` |
| ship-gates-oxygen-1 | 8 | 924 | `ce60fe60d1ba9265` |
| countdown-payday-deadline | 4 | 18 | `35f2826639e47f09` |
| callback-clock-recheck | 3 | 272 | `f4f72e2b3172a8a8` |
| self-transfer-0-0 | 3 | 273 | `e57d044827415a89` |
| self-transfer-0-1 | 3 | 213 | `0ae00220564963bb` |
| self-transfer-1-0 | 3 | 270 | `0162a14d36ee48ec` |
| self-transfer-1-1 | 3 | 210 | `56ae75ed2f1a88f7` |
| native-stop-latched | 3 | 193 | `50c5c3f292dff45f` |
| native-nan-movement-start | 2 | 138 | `155b80d5c59fd9f5` |
| live | 1200 | 100,086 | `c8113f4fa44e9a73` |

Coverage includes all four independent flag combinations, spawn/remove/transfer
mid-loop, equal-time callbacks with callback insertion, duplicate memberships,
reused IDs, nested passes, empty missions/sectors, 40 sectors / 400 ships,
non-increasing/refused clocks, callback clock changes, a NaN marker clock,
self-transfer at all four flags, latched native plot decisions, raw NaN movement
starts, docked/parent/dead/equal-time ship gates, oxygen equality/expiry, countdown/payday
precedence, pause and TiDi engage/release/manual/off/on transitions.

The unchanged H05b recorder booted `v1/combat.json` with seed 74004. Recording ran
2026-12-07T14:09:57Z → 14:10:00Z and produced 1,200 ticks, 2,716 arrivals,
2,710 drained receives, 899 tie drains and zero refused frames. The extractor
follows selected Drain ordinals and uses original `ShipUpdate.Decode`; it feeds
all 1,200 taped SimDt values and 2,685 selected controls to both stage engines.
No tape repetition or synthetic tick extension was used.

| Live flags | Ticks | Ordered rows | Exact transcript SHA-256 |
| --- | ---: | ---: | --- |
| live-0-0 | 1200 | 127,686 | `8fcae3b930f4b98e857467dccec29abd0c2ad2f8e3f8bd30e91266f0a8ee4601` |
| live-0-1 | 1200 | 103,686 | `4c791cf9b72af39f9fc9446adeec2eec3105de6513f2ed2a4b5b1c2cdccdc3c0` |
| live-1-0 | 1200 | 124,086 | `2de9acddb70b0f65f3592892b41ea5a6ee634bd6fd623808b097b8e559a33d2b` |
| live-1-1 | 1200 | 100,086 | `c8113f4fa44e9a7396eb4117426dbb3ff68d74749ea4ffa06155d874e2d48e19` |

Each variant checks 3,600 ship states, including every position/velocity component
after the real stage loop. The original recording and private world data remain
in ignored scratch; public fixtures contain logical ship IDs, controls, raw clocks,
synthetic hulls/poses and hashes. This is **live-sourced stage/motion proof**, with
stubbed later-session bodies; it does not certify full authoritative-world or
collision replay. The pristine Core control returned exactly
7,200 matching state/clock/sector rows,
SHA-256 `79d5139c9899d48e7a52a1441ad84f469df7923f650168688c63f926e6f30c8b`.

Actual negative-control output:

```text
swapped-combat-asteroid: tick=0 stage=combat sector=0 object=-1
  expected combat; actual asteroidCollisions
missing-membership-recheck: tick=0 stage=model sector=0
  expected object=3; actual removed object=2
```

[A real pre-fix self-transfer divergence](RS_H36_assets/self-transfer-regression.txt)
identified tick 0 / ship.timers / ship 1: C# sector 1 versus old Rust sector 0.
All four self-transfer flag cases now match Core.

Both mutants compile actual altered Rust source in disposable crates. The working
tree, lockfile and golden expectations are not patched by those controls.

## Report-only measurements

Linux x86_64; Rust 1.95.0 Release/thin LTO, .NET 10.0.404
Release with tiered compilation disabled. Five fresh processes per cell alternate
arm order. Script fields are decoded before warmup; the measured loops call the mission and
TiDi directly. Boot, parsing, formatting and hashing are outside measurement. This is
a shared-runner microbenchmark; it is not a whole-server capacity or latency gate.

| Sectors | Flags | Dispatch µs/tick Rust / C# | Stages + motion µs/tick Rust / C# | Allocated B/tick Rust / C# |
| ---: | --- | ---: | ---: | ---: |
| 1 | legacy/legacy | 4.69 / 14.22 | 55.16 / 160.87 | 0 / 600.2 |
| 1 | native/native | 29.44 / 68.26 | 73.62 / 192.85 | 0 / 10,536.2 |
| 40 | legacy/legacy | 7.34 / 26.09 | 57.96 / 175.16 | 0 / 4,032.5 |
| 40 | native/native | 34.17 / 95.33 | 80.64 / 231.25 | 0 / 27,072.5 |

Dispatch-only keeps model clocks at 1e9, exercising the original forward-time
guards while all phase/model walks still visit 400 ships. The second measurement
includes motion. C# retains its original native `ToArray` phase allocations;
Rust retains and reuses snapshots. Every Rust timed cell had zero allocation
calls and zero requested bytes; the external meter's real allocation control
reported one call / 4,096 B. The isolated allocator test also covers nested
snapshots, remove/readd and timer churn across all eight sector/flag cells after
warmup. The server library retains `#![forbid(unsafe_code)]`; unsafe allocator
forwarding is confined to that test binary.

## Verification

[Actual commands, clocks and output](RS_H36_assets/verification.json),
[Rust output](RS_H36_assets/rust.json), and [strict proof runs](RS_H36_assets/proof-runs.json).
All Rust verification uses `TMPDIR=/tmp`. Direct .NET test runs own the shared
lock, and no oracle checker was wrapped in `flock`.

```text
cargo fmt --check: pass
cargo clippy --workspace --all-targets --locked -- -D warnings: pass
stages + stages_alloc, 3x alone: 6 passed / 0 failed each
cargo test --workspace --locked, 3x: 264 passed / 0 failed / 2 existing ignored each
cargo deny --locked check: unavailable (no such command: deny)
dotnet build AllegianceCore.slnx -p:NuGetAudit=false: 0 warnings / 0 errors
tools/build-tools.sh: all 178 tool projects built; final oracle changes rebuilt in Release
P928AllocationTests, 3x alone: both Live cases passed each time, artwork present
ShipKinematicsGoldenTests, 3x alone: 4/4 passed each time
```

Every existing checker ran without a golden refresh:

| Checker | Result | Actual UTC clock span |
| --- | --- | --- |
| `igc` | pass (exit 0) | 2026-12-07T14:43:57Z → 2026-12-07T14:46:13Z |
| `h24` | pass (exit 0) | 2026-12-07T14:46:13Z → 2026-12-07T14:48:30Z |
| `cvh` | pass (exit 0) | 2026-12-07T14:48:30Z → 2026-12-07T14:48:47Z |
| `bundles` | pass (exit 0) | 2026-12-07T14:48:47Z → 2026-12-07T14:49:20Z |
| `schema` | pass (exit 0) | 2026-12-07T14:49:20Z → 2026-12-07T14:49:21Z |
| `tcp` | pass (exit 0) | 2026-12-07T14:49:21Z → 2026-12-07T14:49:40Z |
| `ingress` | pass (exit 0) | 2026-12-07T14:49:40Z → 2026-12-07T14:49:56Z |
| `output` | pass (exit 0) | 2026-12-07T14:49:56Z → 2026-12-07T14:50:25Z |
| `udp` | pass (exit 0) | 2026-12-07T14:50:25Z → 2026-12-07T14:50:47Z |
| `udp-schedule` | pass (exit 0) | 2026-12-07T14:50:47Z → 2026-12-07T14:51:09Z |
| `ws` | pass (exit 0) | 2026-12-07T14:51:09Z → 2026-12-07T14:52:45Z |
| `motion` | pass (exit 0) | 2026-12-07T14:52:45Z → 2026-12-07T14:52:50Z |
| `directory` | pass (exit 0) | 2026-12-07T14:52:50Z → 2026-12-07T14:53:13Z |
| `directory-live` | pass (exit 0) | 2026-12-07T14:53:13Z → 2026-12-07T14:53:33Z |

### Fast gate

One full `tools/run-tests.sh --tier fast --no-build` executed
**17,696 tests: 17,687 passed, 2 failed, 7 skipped**.
[Fast receipt](RS_H36_assets/fast.json) includes failed test messages and every timing
offender under the unchanged calibration. Infrastructure checks are recorded
there. No filter, timing threshold or renderer golden was weakened.

- `Allegiance.ClientCore.MonoGame.Tests.P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct(width: 1920, skin: "Modern", scale: "default")`: Assert.Contains() Failure: Sub-string not found String:    "RGBA 1920 Modern 1093B39B5B9BA1616BF0C8AD"··· Not found: "28FB84F3BD41A1886F25D682CA62FB590F10FEDF1"···

- `Allegiance.ClientCore.MonoGame.Tests.P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct(width: 1920, skin: "Classic", scale: "default")`: Assert.Contains() Failure: Sub-string not found String:    "RGBA 1920 Classic C100F69A43C7A4E8DE520F9"··· Not found: "DEAF3D5912741439BF1F8487539FECD77D9B457AB"···

These renderer signatures match the existing RS-H35/TEST_FLAKES characterization. All Core assertions passed. The six timing offenders are already-ledgered asset/profile families; their exact times and unchanged 11.669 s calibration appear in the receipt. No new isolation or fix is claimed.

## Ledger, hygiene and handoff

The classifier ran `--from 26a34ab1 --to WORKTREE --audit-clean`; its audit and
all added contract rows use **PENDING** and owner **RS-H36** (field 7), with 11
fields each and CSV quoting for commas. Existing ledger content is preserved.
[Ledger validation](RS_H36_assets/ledger.json), [classifier output](RS_H36_assets/classifier.csv),
and [working-tree hygiene](RS_H36_assets/hygiene.json) retain actual results.
The glossary link check and 26 LF parity rows pass. Test-only parity remains
outside the production score.

Evidence is below 2 MB. Raw tapes, private core data and private world poses stay
in ignored scratch, alongside the full raw logs. There are no new media assets. The working-tree scan found no introduced secrets,
personal emails, absolute home paths or private IPs. No prohibited production C#,
client, service, transport, wire, motion or other-oracle files changed. H37+ remain
responsible for the exposed collision/damage/AI bodies and later process wiring.
