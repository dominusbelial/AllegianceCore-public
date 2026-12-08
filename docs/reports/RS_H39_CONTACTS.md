# RS-H39 — contact resolution

Started **2026-12-08T00:28:04Z**; finished **2026-12-08T01:56:32Z** (UTC, actual `date -u` observations in the linked receipts).
Base/HEAD: `1db747f88`. Codex lane; no commits, pushes or stash. Changes remain in the working tree.
The five-hour cap is respected.

The seven implementation/proof items are complete. **Repository qualification remains red on the unchanged C# Fast sweep.**
Cargo-deny is unavailable. No production C#, client, service, dependency, operator setting or backend was changed/enabled.

## Brief items

| Item | Status | Start UTC | End UTC | Actual run output / evidence |
| --- | --- | --- | --- | --- |
| 1 Contacts | done | 2026-12-08T00:28:04Z | 2026-12-08T01:32:29Z | Ten new tests ×3 alone; full workspace 314 passed / 2 existing ignored ×3; [Rust output](RS_H39_assets/rust.json), [counts](RS_H39_assets/rust-counts.json). |
| 2 Differential | done | 2026-12-08T01:23:42Z | 2026-12-08T01:26:40Z | Six suites; exact ordered event/state bits and pristine-Core controls; [refresh](RS_H39_assets/proof-write.json), [strict](RS_H39_assets/proof.json). |
| 3 Live-sourced chain | done | 2026-12-08T01:24:33Z | 2026-12-08T01:26:34Z | Every one of 1,200 source clocks/controls; controlled world: 1,251 contacts / 31 bounces; every state equal. |
| 4 Negative controls | done | 2026-12-08T01:24:34Z | 2026-12-08T01:26:40Z | Actual compiled swapped-order and skipped-re-detection mutants caught at named tick/pair/field. |
| 5 Performance/allocation | done | 2026-12-08T01:25:35Z | 2026-12-08T01:26:52Z | Five fresh processes/cell; identical final-state hashes; zero Rust allocation calls/bytes; [samples](RS_H39_assets/performance.json). |
| 6 C# goldens | done | 2026-12-08T00:48:22Z | 2026-12-08T01:15:05Z | Both Live P928 cases ×3 and four ship-kinematics cases ×3; zero skips; [managed output](RS_H39_assets/managed.json), [TRX counts](RS_H39_assets/test-details.json). |
| 7 Ledger/glossary/parity | done | 2026-12-08T01:52:52Z | 2026-12-08T01:54:21Z | 10 PENDING/RS-H39 rows including audit; 11 fields throughout; 19 LF-only parity rows; [classifier](RS_H39_assets/classifier.json), [hygiene](RS_H39_assets/hygiene.json). |
| Repository qualification | not done | 2026-12-08T00:32:24Z | 2026-12-08T01:56:32Z | Required commands ran; Fast has five assertion failures and five timing overruns. Exact outcomes below. |

Times include waits for `/tmp/allegiance-test-tiers.lock`. Checkers take their own lock; none was wrapped in flock.

## Implementation and provenance

`collision::contacts` is declared by one additive line in `collision.rs`. It calls unchanged H37 broadphase and
H38 narrowphase/cache APIs, borrowing H20/H38 immutable support. No fixed interface or production C# seam was
changed. Cargo adds only the owned example and two test targets.

Separation follows `Igc/shipIGC.cpp:479-616`: collision-time positions, B-local frame, adjusted center-line seed,
strict support winner/early exit, world normal, and the native 0.5 clearance split. There are **26 literal fixed
probe directions plus the seed**; the C# comments call the table 27. Vector operations stay f32, while distance
comparison and clearance subtraction use the original f64 intermediates. Coincident centers consume exactly two
injected mission draws using C#'s f64 spherical construction. No FMA, approximate math or horizontal reassociation.

Legacy mode runs asteroid, ship and station stages against each stage's detected geometry and live dispatch
velocities. `resolve_legacy_pass` also accepts the exact separate H37 formation for each stage. Native mode retains
chronological time, ordinal/shape ties, live checks, versioned handled pairs, full re-detection after a changed
participant and inclusive zero-time tail processing. Newborns use the conservative backwards extension and an
actual-lifetime retest. Final movement advances from the last contact; there is no iteration cap or hit limit.
Body identities are unique stable caller handles, not reusable wire IDs.

`Sink` calls are synchronous. Collision and proposed damage events remain ordered. Both damage requests run using
HP pools captured before the first request; the damage owner can mutate membership and return killed to suppress
correction. Dock/rescue/carrier preemption belongs before separation; asteroid drilling/building actions have an
after-separation hook, preserving RNG order. Damage application, ordnance/mines, docking/rescue decisions and transit
remain H41–H44. Body debounce uses projection through zero, not a wall-clock cooldown.

Native anchors and exact C# policies are classified in the [19-row parity sheet](../parity/rs-h39-contacts.csv).
C# retains nonfinite bounce results where native zeroes invalid velocities; its collision signal precedes damage,
and its finite-body correction waits for damage verdicts. These are explicit C# policy rows, preserved unchanged.
All rows are test-only and earn no headline gameplay credit. Production library `#![forbid(unsafe_code)]` stays.

## Independent differential

[Reproduction recipe](../../tools/rs-contacts-oracle/README.md). The C# executable invokes original private Sector
resolvers through reflection and the existing friend assembly. Scratch Core adds observation callbacks only:
original arithmetic, branches, detection, queue loops, RNG and damage calls remain intact. A separate executable
links pristine production Core; its existing collision callbacks and every final position/velocity equal the
instrumented executable. Direct separation output also equals pristine Core. No C# solver math is reimplemented.

```text
contacts oracle: exact raw bits; pristine Core controls equal
```

| Suite | Steps/ticks | Contacts | Resolved | Canonical rows | SHA-256 prefix |
| --- | ---: | ---: | ---: | ---: | --- |
| separation | 111 | 0 | 0 | 111 | `fd2c8870e23001e2` |
| boundaries | 82 | 79 | 60 | 736 | `6ed267625c3dbbc9` |
| random | 256 | 50 | 30 | 1,210 | `910d5dd92b6879f3` |
| live | 1,200 | 0 | 0 | 3,600 | `e927af51dc7a88f7` |
| live-radius32 | 1,200 | 1,200 | 0 | 4,800 | `1da91178e889a9e6` |
| live-contacts | 1,200 | 1,251 | 31 | 7,766 | `60dd3d710f881afe` |

Scripted coverage includes pair ties, wall bounce then third body, simultaneous tick-end re-detection, newborn
lifetime edges, velocity-debounce edges/subnormals, both queue settings, all three body pair types, rotated CVHs,
point/sphere/ellipse support, zero masses, infinities, signed zeros and distinct signaling/payload NaNs. Seed 390039
supplies 256 randomized scenes. Normal fields come from actual `Separate` results; pre-separation observations use
zero until a normal exists. All times/positions/velocities/normals are raw IEEE words with no tolerance. Shared Cargo files, module registries,
ledgers and glossary are never manifest pins; only owned sources are pinned, while C# source hashes are observations.

The live suites reuse **all 1,200 H36 combat clocks and selected controls**. Literal zero-length/zero-HP H36 hulls
remain intact in `live`; radius-32 co-moving contacts remain a separate control. The labeled `live-contacts` world
adds one synthetic rock and one synthetic station, radius 32 ships, 1,000 hull HP and side 0. These valid HP/side
values avoid zero-HP death and side-less station exclusions in original Core, while its synthetic zero damage
matrix keeps damage application outside this slice. This variant produces 31 actual bounces and changed
trajectories, rather than a vacuous contact-only result. Original/pristine Core and Rust agree every tick.
This is live-sourced synthetic-world proof, **not authoritative private-world replay**.

The Rust proof adapter replaces H36's old placeholder final movement at the immediate next synchronous hook with
H39's exact final state; no modeled effect intervenes. H35 motion, H36 stages, H37 formation, H38 detection and H39
resolution all execute without changing their fixed interfaces.

## Regression and negative controls

A distinct-NaN differential failed at separation step 106, pair (1,2), `normal.z`: C# `7fc34567`, Rust `7fe12345`.
FullOpts x64 disassembly showed Core's `Orientation.Times`/`TimesInverse` final Z add chooses the Z-product NaN
before the XY-prefix NaN. Contacts now preserves that cold-path choice, with finite grouping unchanged. The
new regression fails before and passes after the fix; [actual output and JIT digest](RS_H39_assets/nan-regression.json).
H35–H38 math and all goldens there are unchanged.

```text
swapped-pair-order: tick 4, pair (90,2), field pair.A
  expected contact (90,2); mutant contact (2,1)
skipped-redetection: tick 45, pair (2,1), field kind
  expected another contact; mutant emitted state immediately
```

Both controls compile actual Rust source mutations in disposable crates. Working sources and expected goldens
are never changed by controls. [Source/binary hashes and exact first-divergence rows](RS_H39_assets/proof.json).

## Performance and allocations

[Every sample, toolchain and binary digest](RS_H39_assets/performance.json). Linux x86_64, Rust 1.95.0 thin-LTO
Release, .NET Release with tiered compilation disabled. Five fresh processes per cell alternate arm order.
Measured scope includes pose reset, complete contact passes and native final movement; parsing, cold setup,
formatting and hashing are excluded. C# uses typed resolver delegates; native clock reset uses reflection.
Lifepod-exempt benchmark bodies avoid measuring damage application. Full ordered transcripts match outside the
window and final pose/velocity hashes match every sample. These are local report-only costs, not capacity or tail certification.

| Bodies | Mode | Rust ns/step | C# ns/step | C#/Rust | C# managed B/step |
| ---: | --- | ---: | ---: | ---: | ---: |
| 2 | legacy | 696.24 | 1,708.60 | 2.45× | 1,624.0 |
| 2 | native | 619.87 | 2,992.70 | 4.83× | 6,520.3 |
| 40 | legacy | 12,454.93 | 20,083.90 | 1.61× | 5,040.0 |
| 40 | native | 75,930.53 | 225,715.15 | 2.97× | 423,553.4 |

Every Rust cell reports **zero allocation calls / zero requested bytes**. The external meter's real positive
control reports exactly one call / 4,096 bytes. The isolated test checks allocation calls and frees after warmup
in both modes, sparse pairs and dense overlaps, with spheres and CVHs. Cold capacity growth is allowed; no hit is
truncated. Unsafe allocator forwarding is isolated in the test executable. C# managed bytes and Rust native
allocation requests are different metrics.

## Repository verification

[Actual Rust output](RS_H39_assets/rust.json), [full counts](RS_H39_assets/rust-counts.json),
[managed output](RS_H39_assets/managed.json), [final complete tools sweep](RS_H39_assets/tools-final.json),
[existing oracle sweep](RS_H39_assets/oracles.json).

```text
cargo fmt --check: passed
cargo clippy --workspace --all-targets --locked -- -D warnings: passed
new tests alone: 10 passed ×3
cargo test --workspace --locked: 314 passed / 2 existing ignored doc examples ×3
solution build: 0 warnings / 0 errors (-p:NuGetAudit=false)
final tools/build-tools.sh: all 184 projects built
P928AllocationTests: both Live cases passed ×3; no skips
ShipKinematicsGoldenTests: four cases passed ×3; no skips
cargo deny: error: no such command: `deny`
```

Initial scratch-project clean-build failures (generated-file inclusion and scratch friend access) were corrected;
the final complete tools sweep is green. Cargo-deny is unavailable as the brief permits. Cargo.lock/dependencies
are unchanged. No production C# test seam was added.

The 38-command initial sweep had 37 passes and 1 failure. The unchanged full WebSocket strict retry passed both H30 and H31, so every required oracle has a successful strict result.
The sweep covers IGC/H24, private CVH, private bundles, schemas, TCP, ingress/output, UDP and scheduling, both WS
suites, motion, directory plus live, stages, broadphase, identity plus live, logon plus live, crypto vectors and
H38 narrowphase. Every checker supporting refresh ran `--write` then strict; read-only checkers used their supported
CLI. The additional [private H38 strict run and compiled controls](RS_H39_assets/h38-private.json) also passed: 447 hull
and 143 station types. No existing source pin needed refresh. H29's timing-dependent loopback receipt was retained by hash and its
pre-task bytes restored after successful fresh strict checks; [receipt](RS_H39_assets/udp-loopback-receipt.json).

The first WS strict run differed at `loopback-dev-off`, send step 1, `source.attempts` (C# 0 / Rust 1). This is
consistent with its asynchronous snapshot sampling: original driver `Program.cs:243-256` stops after two equal
samples 20 ms apart, which can precede request processing. This is an inference from the observed field and driver;
no response policy, timeout, checker or golden was weakened. [Unchanged strict retry](RS_H39_assets/ws-retry.json).

### Fast remains red

One complete sweep ran **17,749 tests in 653.2 s: 17,737 passed, 5 failed, 7 skipped**. Infrastructure checks passed;
calibrated limit 12.818 s. [Actual Fast output](RS_H39_assets/fast.json),
[TRX failures/counts/timings](RS_H39_assets/test-details.json).

| Failure | Actual message |
| --- | --- |
| `Allegiance.ClientCore.MonoGame.Tests.P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct(width: 1920, skin: "Classic", scale: "default")` | Assert.Contains() Failure: Sub-string not found String:    "RGBA 1920 Classic C100F69A43C7A4E8DE520F9"··· Not found: "DEAF3D5912741439BF1F8487539FECD77D9B457AB"··· |
| `Allegiance.ClientCore.MonoGame.Tests.P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct(width: 1920, skin: "Modern", scale: "default")` | Assert.Contains() Failure: Sub-string not found String:    "RGBA 1920 Modern 1093B39B5B9BA1616BF0C8AD"··· Not found: "28FB84F3BD41A1886F25D682CA62FB590F10FEDF1"··· |
| `Allegiance.ClientCore.Tests.DeadLatchRespawnLiveTests.Remote_client_sees_victim_again_after_death_and_respawn` | B never saw A's death (IsDead never latched on B) after 2500 delivery polls |
| `Allegiance.ClientCore.Tests.P975ReceiveContainmentTests.MalformedLogonAck_IsMandatory_AndDeliberatelyDisconnects` | Assert.True() Failure Expected: True Actual:   False |
| `Allegiance.Core.Tests.AsteroidCombatLiveTests.Lethal_hit_kills_asteroid_removes_from_mineable_and_broadcasts_destroy_to_whole_mission` | lethal cross-side hit must kill the asteroid |

All five families already appear in [TEST_FLAKES.md](../TEST_FLAKES.md). Three fresh isolated runs of each
`DeadLatchRespawnLiveTests`, `P975ReceiveContainmentTests` and the failing asteroid test passed:
[client isolation output](RS_H39_assets/isolates.json), [asteroid isolation output](RS_H39_assets/core-isolates.json).
The Classic/Modern software-GL signatures match the existing ledger. No causal fix or fresh renderer study is claimed.

| Timing offender | Seconds | Outcome |
| --- | ---: | --- |
| `Allegiance.ClientCore.Tests.P814GunnerTests.P814b_TurretCarrier_pref_keeps_or_beats_the_Best_hulls_turret_seats` | 17.967 | Passed |
| `Allegiance.ClientCore.Tests.SC2NaniteSupportTests.Support_selection_obeys_research_dock_budget_and_mounts(civ: 25)` | 17.919 | Passed |
| `Allegiance.ClientCore.Tests.P796VariedLoadoutTests.Varied_equips_every_legal_hull_and_part_of_the_role_over_many_purchases(civ: 35)` | 17.874 | Passed |
| `Allegiance.Core.Tests.AsteroidCombatLiveTests.Lethal_hit_kills_asteroid_removes_from_mineable_and_broadcasts_destroy_to_whole_mission` | 14.969 | Failed |
| `Allegiance.Core.Tests.P999CivStrategyTests.Every_profile_is_reachable_in_catalog_and_actual_side_buy_gates(civ: 5)` | 13.241 | Passed |

No assertion, golden, budget, tier, timeout or quarantine was weakened. Production C#/clients have no diff from
base and the Rust backend is not active. Isolation does not turn this full Fast run green.

## Change tracking and hygiene

The unchanged classifier ran `--from 1db747f8 --to WORKTREE --audit-clean`.
[Actual output/hash and normalized appended rows](RS_H39_assets/classifier.json). All ten additions have commit
`PENDING` and seventh-field owner `RS-H39`, including the audit row. Python csv validates eleven fields across the
whole ledger; csv.writer quotes comma-containing fields. Glossary links and LF-only parity rows pass
[documentation checks](RS_H39_assets/documentation.json).

[Working-tree scan](RS_H39_assets/hygiene.json): 63 owned paths checked, no secrets/personal emails/home
paths/private addresses, no new media, unchanged empty staging area, unchanged C#/clients, and 512,888 evidence
bytes (cap 2,000,000). The commit-range publish guard reports `no new commits`; the separate scan covers actual
uncommitted files. The user-supplied internal `RS-H39_BRIEF.md` remains untouched and untracked.
