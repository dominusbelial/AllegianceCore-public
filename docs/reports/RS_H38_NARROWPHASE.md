# RS-H38 — scalar narrowphase

Started: **2026-12-07T22:28:09Z**. Finished: **2026-12-07T23:29:29Z**. Codex lane; base
`410e5a0e`; within the five-hour cap. No commits, pushes or stash. Changes remain
in the working tree; the user-supplied brief remains untouched and untracked.

All seven implementation/evidence items are complete. **Repository qualification
remains red on existing Fast failures and timing families.** Cargo-deny is not
installed. No production C#, client, H35/H36/H37 interface or dependency changed;
no Rust backend is activated. The required H24 regeneration corrected one stale
inherited source-hash receipt, detailed below.

## Brief items

Clocks are actual `date -u` observations in the command receipts; spans include
preparation and waits for `/tmp/allegiance-test-tiers.lock`. Oracle checkers were
invoked directly, never wrapped in flock.

| Item | Status | Evidence / actual run result | Start UTC | End UTC |
| --- | --- | --- | --- | --- |
| 1. Narrowphase | done | Exact scalar sphere/interval/support/Gilbert/Johnson; seven new tests and zero-allocation proof passed | 2026-12-07T22:28:09Z | 2026-12-07T23:02:55Z |
| 2. Differential | done | Public raw bits, 2,044 simplex queries and 447 hull / 143 station types match instrumented and pristine Core | 2026-12-07T22:35:38Z | 2026-12-07T23:26:39Z |
| 3. Live-sourced run | done | 1,200 clocks/controls; all 2,096 H37 candidates / 1,200 hits match per tick | 2026-12-07T22:35:40Z | 2026-12-07T23:26:32Z |
| 4. Negative controls | done | Actual compiled reassociation and reversed-sub-shape mutants caught, with pair/field/ULP diagnostics | 2026-12-07T23:26:20Z | 2026-12-07T23:26:39Z |
| 5. Performance note | done | Five fresh-process samples/cell; identical ordered-hit hashes; zero Rust allocation calls/bytes | 2026-12-07T23:23:56Z | 2026-12-07T23:25:19Z |
| 6. C# goldens | done | P928: both Live cases ×3; ShipKinematics: four cases ×3; no skips | 2026-12-07T22:49:04Z | 2026-12-07T22:59:29Z |
| 7. Ledger and glossary | done | 10 PENDING RS-H38 rows including audit; 16 LF parity rows; glossary, CSV and hygiene checks | 2026-12-07T23:21:58Z | 2026-12-07T23:28:58Z |
| Repository qualification | not done | Fast red: two existing software-GL assertions and four passing timing overruns; other required checks passed | 2026-12-07T22:36:30Z | 2026-12-07T23:25:38Z |

## Implementation and provenance

`collision::narrowphase` consumes the fixed H37 collider/candidate interfaces.
The sphere solve retains f32 vector products and radius square, then f64
quadratic/discriminant/sqrt operations and the original f32 root conversions.
Overlap, the inclusive 1/128-second tolerance, missing-hull sphere fallback and
the dedicated zero-duration boundary remain distinct branches. No radius
substitution, reassociation, FMA, approximate math or SIMD is used.

Cold `HullSupport` preparation borrows immutable H20 files and stores eight
octant start indices per sub-hull. First strict argmax, original adjacency order,
scaling and point/sphere/ellipse support match Core. Cone support remains
unsupported. C# omits native's point/ellipse shortcut; this port likewise uses
the general interval path. No support vertices are copied per tick.

Intervals transform into B's frame, test four reflected support directions,
then use Gilbert/Johnson and left-first time bisection. A zero adjusted direction
preserves the incoming time. Zero-denominator probes match Core's initialized
stack state. Johnson's bit-mask subset addresses preserve every arithmetic
expression, region priority and vertex/edge/face fallback order. Simplex and
history storage remain on the stack.

Per-call geometry keys include hull reference, shape and every radius, scale,
position, velocity and basis bit. They distinguish signed zeros and NaN payloads;
ordered A/B keys remain separate. The C# direct-table threshold (at most 256
groups and half the population) and sparse/unique paths retain capacity after
warmup. Cached hits and misses scatter onto original identities and pair indices.
The next detect call invalidates all solved geometry. H39 owns production queue
consumption, separation and bounce.

Native rules and C# policies are classified per rule in the
[16-row parity sheet](../parity/rs-h38-narrowphase.csv):
`_Utility/HitTest.cpp:114-206,304-549,865-909,921-1136,1226-1948`,
`zlib/vector.h:97,158-166`, `zlib/vector.cpp:62`.
Every row is test-only and earns no headline gameplay credit. Shared Rust edits
are one module declaration and three additive Cargo test/example blocks.

## Independent differential

[Recipe](../../tools/rs-narrowphase-oracle/README.md),
[refresh receipt](RS_H38_assets/proof-write.json),
[strict receipt](RS_H38_assets/proof.json).
The C# driver calls actual NarrowPhase, Collider support and CollisionDetector.
Scratch instrumentation only adds coverage counters; **every transcript also
matches a separate pristine Core build**. Private Johnson calls use a typed
Span delegate. Production C# is read-only. Strict checking rebuilds both
languages and verifies scripted/golden bytes and owned-source hashes. The H38
manifest pins no shared registry, Cargo, ledger or glossary file.

```text
narrowphase oracle: exact raw bits; pristine Core decisions equal
```

| Suite | Steps/ticks | Candidates | Hits | Canonical rows | SHA-256 prefix |
| --- | ---: | ---: | ---: | ---: | --- |
| boundaries | 236 | 229 | 227 | 853 | `c70ab310ecb60c2e` |
| cache | 5 | 2,922 | 2,618 | 5,550 | `8be70e26b37b45fe` |
| random | 1,200 | 10,057 | 3,223 | 14,699 | `906b5995672baceb` |
| simplex | 2,044 | 0 | 0 | 2,044 | `af971cf7c69bfd56` |
| live | 1,200 | 2,096 | 1,200 | 10,496 | `dfca00e220edf8e4` |

Coverage includes face/edge/corner, shallow/deep/coincident overlap, an exact
3-4-5 swept-sphere tangent surviving H37's AABB filter, grazing neighbors,
rotations, scale extremes, point/sphere/ellipse, missing hulls, zero/negative-zero
durations, signaling/payload NaNs and direct/sparse/unique geometry caches.
Seed 380038 supplies 1,200 random scenes. The 2,044 independent simplex queries
include 511 cases at each size, degeneracy, infinities and NaNs.

All **447 hull types and 143 station types**, across 260 present model names,
match at their actual static-table scales: 2,360 steps / 7,995 rows. Private
source/geometry remains in memory or disposable ignored scratch; only counts
and hashes are public. Result SHA-256:
`8b38048b2637dd7a577d3bec7d50d27ea684b0cae9f94d183c8e30294b3404ae`.
Private run coverage also reaches Johnson segments, triangles, tetrahedra,
zero-denominator probes and coincident-center exits.

C# `CollisionTest`/`CollisionEvent` do **not** contain a contact point or normal.
The extra raw-bit fields are explicitly diagnostic center-adjusted seed normals
and support witness points at returned impact times, computed using original
Collider APIs. They are not H39's resolved contact points/separation normals.

The live run uses all 1,200 clocks and selected controls from H36's sanitized
`v1/combat.json` fixture, driving both stage engines and H37 formation. Its
literal native synthetic hull lengths remain zero. The separately labeled
radius-32 sphere probe reuses the same poses to supply positive-bound candidates.
All 2,096 candidates match per tick; this is not authoritative private-world
or H39 contact-resolution replay.

## Regressions and compiled controls

A signaling-NaN differential failed before the fix at simplex step 2033,
closestPoint.x: C# `7fe12345`, Rust `7fa12345`. Computed simplex points now quiet
the signaling bit; copied vertices retain original bits. The extended C# sheet
and isolated Rust regression pass. [Actual pre-fix record](RS_H38_assets/nan-regression.json).

```text
reassociated-dot-sum: step 4, candidate 6, pair (1,3), impactTime
  C# 3d0aac02; mutant 3d0aac07; 5 ULP
reversed-cvh-subshape-order: step 9, pair (0,1), impactTime
  C# 3dd34000; mutant 3de48400; 1,131,520 ULP
  first changed sub-shape: step 13, pair (0,1), subShapeA: C# 1; mutant 0
  ULP is not applicable to the integer sub-shape field.
```

These compile real Rust source mutations in disposable crates; working sources
and expected goldens are never mutated by a control.

## Performance and allocations

[Every sample, source/binary hashes and toolchains](RS_H38_assets/performance.json).
Linux x86_64, Rust 1.95.0 thin-LTO Release, .NET Release with tiered compilation
disabled; five fresh processes per cell alternate arm order. Kernel timing uses
the same pre-generated H37 candidates and uncached TestPair calls.

Complete detection includes bounds, broadphase, cache and **sorted hit delivery
in both languages**; Rust additionally retains per-candidate outcomes. Sorting
in the Rust benchmark is adapter code; H39 still owns the production queue.
Complete ordered-hit SHA-256s agree for every sample. Parsing, cold preparation,
hashing and formatting are excluded. The final measurement replaces an earlier
broader-scope mismatch that omitted Rust hit sorting; only corrected results
are retained below. These are report-only microbenchmarks, not server capacity
or tail-latency certification.

| Colliders | Geometry | Scope | Rust ns/pair | C# ns/pair | C#/Rust | Cache hit rate |
| ---: | --- | --- | ---: | ---: | ---: | ---: |
| 40 | unique | kernel | 452.84 | 759.91 | 1.68× | 0.0000% |
| 40 | unique | bench | 446.28 | 772.47 | 1.73× | 0.0000% |
| 40 | repeated | kernel | 222.55 | 424.19 | 1.91× | 0.0000% |
| 40 | repeated | bench | 21.04 | 39.91 | 1.90× | 99.4872% |
| 400 | unique | kernel | 449.20 | 747.10 | 1.66× | 0.0000% |
| 400 | unique | bench | 468.37 | 797.47 | 1.70× | 0.0000% |
| 400 | repeated | kernel | 235.02 | 454.84 | 1.94× | 0.0000% |
| 400 | repeated | bench | 35.12 | 42.98 | 1.22× | 99.9950% |

Every Rust cell measured **zero allocation calls / zero requested bytes**.
The external Release meter's real positive control reports exactly one call /
4,096 bytes. The isolated test also counts frees after warming direct, sparse,
unique and hull paths. Cold support preparation and new capacity peaks may
allocate; no candidate is truncated. Native requests and C# managed bytes are
separate metrics. Library `forbid(unsafe_code)` is unchanged; unsafe allocator
forwarding is confined to the isolated test executable.

## Repository verification

Actual output and clocks:
[Rust](RS_H38_assets/rust.json), [counts](RS_H38_assets/rust-counts.json),
[managed](RS_H38_assets/managed.json), [existing oracles](RS_H38_assets/oracles.json),
[final benchmark adapter checks](RS_H38_assets/final-adapter-checks.json),
[Fast command](RS_H38_assets/fast.json), [Fast details](RS_H38_assets/fast-details.json).
Full logs and TRX remain ignored; compact public receipts retain output and hashes.

```text
cargo fmt --check: passed
cargo clippy --workspace --all-targets --locked -- -D warnings: passed
new tests alone: 7 passed ×3
cargo test --workspace --locked: 304 passed / 2 existing ignored doc examples ×3
solution build: 0 warnings / 0 errors (-p:NuGetAudit=false)
build-tools: all 183 tool projects built
P928AllocationTests: 2 passed / 0 skipped ×3 (both Live cases)
ShipKinematicsGoldenTests: 4 passed / 0 skipped ×3
existing oracles: 36/36 commands passed
cargo deny: error: no such command: `deny`
```

The final changed benchmark adapter additionally passes fmt, all-target strict
clippy and its Debug build; its Release builds and complete ordered-hit checks
pass in the corrected performance run. Production/test bodies did not change
after their three complete Rust runs. Cargo-deny is unavailable, as the brief
allows; the pinned CI check remains. Cargo.lock and dependencies are unchanged.

The 36-command sweep covers IGC, H24, CVH, bundles (including private), schemas,
TCP, ingress, output, UDP, UDP scheduling, both WS suites, motion, directory plus
live, stages, broadphase, identity plus live, logon plus live, and crypto vectors.
Every checker supporting `--write` ran refresh then strict; read-only CLIs ran
their supported drift check. No oracle checker was wrapped in flock.

### Fast remains red

One complete sweep ran **17,749 tests in 626.9 s**: **17,740 passed, 2 failed, 7 skipped**. Infrastructure checks passed; the calibrated limit was 11.581 s.

| Existing failure | Actual signature |
| --- | --- |
| P1091 1920/default Modern | RGBA `1093B39B5B9BA161…`, expected `28FB84F3BD41A188…` |
| P1091 1920/default Classic | RGBA `C100F69A43C7A4E8…`, expected `DEAF3D5912741439…` |

Both match the already ledgered software-GL characterization in
[TEST_FLAKES.md](../TEST_FLAKES.md). Core and ClientCore had no assertion failures.
No golden, timeout, tier, quarantine or calibration was weakened.

| Passing timing offender | Seconds |
| --- | ---: |
| `Allegiance.ClientCore.Tests.P814GunnerTests.P814b_TurretCarrier_pref_keeps_or_beats_the_Best_hulls_turret_seats` | 14.438 |
| `Allegiance.ClientCore.Tests.P796VariedLoadoutTests.Varied_equips_every_legal_hull_and_part_of_the_role_over_many_purchases(civ: 35)` | 15.146 |
| `Allegiance.ClientCore.Tests.SC2NaniteSupportTests.Support_selection_obeys_research_dock_budget_and_mounts(civ: 25)` | 13.134 |
| `Allegiance.Core.Tests.P999CivStrategyTests.Every_profile_is_reachable_in_catalog_and_actual_side_buy_gates(civ: 5)` | 14.488 |

These timing families are also already ledgered. Production C#/client code is
unchanged from base, and no Rust backend is enabled. No new isolated-renderer
study or causal fix is claimed.

## Change tracking and hygiene

The unchanged classifier ran with `--from 410e5a0e --to WORKTREE --audit-clean`.
[Actual output hash and normalized rows](RS_H38_assets/classifier.json).
All ten added rows have commit `PENDING` and seventh-field owner `RS-H38`,
including its audit row. Python csv validates eleven fields for every repository
row; comma-containing fields are quoted. Glossary links and all parity CSVs pass;
[documentation checks](RS_H38_assets/documentation.json).

The mandated H24 refresh corrected only one stale inherited source pin in
`tests/Allegiance.Server.Rust.Tests/fixtures/tick-owner/manifest.json`:
`Server.Lobby.cs` already hashes to `31f3b59d…` at base `410e5a0e`, while its
receipt held `700bbed1…`. No source, script, golden outcome or other pin changed;
strict H24 passes. [Receipt](RS_H38_assets/h24-refresh.json). Hygiene verifies
this exact single-field correction. H38's own manifest pins owned files only.

H29's `--write` also emits a timing-dependent loopback receipt excluded by its
strict manifest. Its prior fixture was preserved after retaining this run's
hash in [H38 evidence](RS_H38_assets/udp-loopback-receipt.json); fresh strict
loopback/fallback checks passed. No other lane's oracle code was edited.

[Final working-tree hygiene](RS_H38_assets/hygiene.json) verifies owned path
boundaries, the unchanged empty staging area, no secrets/personal emails/home
paths/private addresses, no new media and the ≤2 MB evidence cap (817,839 bytes in final evidence). The commit
publish guard reports `no new commits`; the working-tree scan covers the actual
uncommitted files. No production backend, service, environment setting or
client behavior is activated.
