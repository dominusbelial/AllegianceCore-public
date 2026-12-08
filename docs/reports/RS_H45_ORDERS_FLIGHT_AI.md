# RS-H45 — Orders and flight AI

Started **2026-12-08T17:10:51Z**; ended **2026-12-08T22:02:30Z** (actual `date -u` readings).
Codex lane, base `d926a3a7`; changes remain in the working tree. No commits,
pushes or stash. Repository qualification remains **red**: Fast failed and training is incomplete.

## Brief items

All times below are actual `date -u` readings on **2026-12-08**, UTC.

| Item | Status | Start–end UTC; actual result and evidence |
| --- | --- | --- |
| 1. Orders | done | 17:10:51–18:40:56. Slots, acceptance/replacement/expiry, defaults, validation, native/legacy planning, routing, dodge and combat flight implemented. **20 passed ×3**; warmed 200-ship allocation test has zero allocations/frees. [Rust output](RS_H45_assets/rust.json), [counts](RS_H45_assets/rust-counts.json). |
| 2. Differential | done | 18:34:20–18:38:48. `--write`, then strict: **34 public suites equal**, including 1,500 seeded planner steps, 2,548 legality/default combinations and six docking float-edge cases. **447 hull +78 drone classes; 7,350 private default checks equal**. [Write](RS_H45_assets/proof-write.json), [strict](RS_H45_assets/proof.json). |
| 3. Live-sourced chain | done | 18:38:48–18:38:50. **1,200 ticks /149,971 ordered rows equal**; 2,400 slot and 2,400 control rows, 2,400 RNG states, 240 float and 2,491 double draws. Original chain clocks/control rows retained. [Live output](RS_H45_assets/live.json). |
| 4. Negative controls | done | 18:38:40–18:38:48. Compiled skipped-validation mutant caught **tick 4 /ship 900 /control.yaw** (`00000000`→`b96a3ffa`); compiled dodge-candidate reversal caught **tick 0 /ship 900 /buttons** (128→64). Literal dodge-draw swap is inapplicable: source Dodge/diversion take zero draws; the explicitly substituted ordering control also takes zero. [Named failures](RS_H45_assets/proof.json). |
| 5. Performance / allocations | done | 18:38:50–18:38:55. Release, 200 ships, five fresh alternating pairs: Rust median **34.616 µs/tick**, C# **71.228 µs/tick**; **zero** warmed allocation calls/bytes in Rust and managed bytes in C#. Final states equal; 4,096-byte meter control detected. [Actual samples](RS_H45_assets/performance.json). |
| 6. C# goldens | done | 17:29:02–17:33:01. Both P928 Live cases: **2 passed ×3**; ShipKinematicsGoldenTests: **4 passed ×3**. No failures/skips. [Output](RS_H45_assets/managed.json), [named TRX results](RS_H45_assets/test-details.json). |
| 7. Ledger / glossary / parity | done | 18:41:04–22:01:54. Requested classifier executed; **10 additive ledger rows**, including audit, all `PENDING` /owner field 7 `RS-H45`; Python CSV validates 11 fields and comma quoting. Glossary links pass; **39 LF-only parity rows** validate. [Classifier](RS_H45_assets/classifier.json), [documentation checks](RS_H45_assets/documentation.json). |
| Training Fast + Live | not done | 18:51:05–22:00:29. Artwork-backed `--no-build --repeat 3` interrupted to reserve finalization time within the five-hour cap. One headless project: **131 passed**; **30/32 window completion markers**, including full Classic and Modern Nanite. One M5/lesson-4 timeout. First MonoGame project unfinished; repeats 2/3 not reached. [Partial output](RS_H45_assets/training.json). |
| Repository qualification | not done | Fast 17:58:37–18:09:38: **17,739 passed /3 failed /7 skipped**. Required builds, Rust and existing oracles otherwise pass; training is incomplete with one reported failure. See below. |

## Implementation and proof boundaries

[`sim/orders`](../../src/Allegiance.Server.Rust/src/sim/orders.rs) owns command
slots/lifetimes, player queue timeout, native scalar planning, legacy steering
and docking, visibility, NPC ripcord intent, accepted-target pursuit, priority
interruption and wingman aim/sight memory. Shared H43 equipment/world and H44
transit supply H35 motion controls. Replacement rearms H44's route through its
public same-identity registration, preserving handshake/ripcord metadata;
no foreign accessor was necessary. Scratch grows only at a new capacity peak.

Native anchors and C#-port policy distinctions are recorded per rule in
[`rs-h45-orders.csv`](../parity/rs-h45-orders.csv). Legacy/native modes are a
C# distinction. All 39 rows remain **test-only**, earning no production parity
credit. H46 job selection and H56 client dispatch remain outside this slice.
There are no new dependencies, services, ports or environment variables; no
production C#, clients, foreign Rust implementation or foreign oracle pins changed.
Shared source changes are one module declaration and owned Cargo targets.

[`tools/rs-orders-oracle`](../../tools/rs-orders-oracle/README.md) calls original
production C# in instrumented scratch, cross-checks a pristine Core/Server arm,
and compares raw bits, signed zero, event order, plan/path/slots/controls and RNG
against Rust. First divergence names tick, ship and planner field. Only owned
sources are manifest pins; read-only dependency hashes are observations.
The live proof extends the existing combat chain with native carrier 908 and
legacy player 909 using the same equipment and mission RNG. It is a controlled
live-sourced slice, not an authoritative replay of the private original world.

Private records stay ignored under `.scratch/rs-h45/`. Public evidence contains
counts and hashes only. Core SHA-256:
`f73aa7bbce7414140f6691366f8829ea58829727660a8a86c114b29a83a55de8`;
private transcript SHA-256:
`e59ba290e9cfd534bf97e43839d8b711384a00c9d9b2ebb07d438aaba820a489`.
One drone references a missing hull: its hull-independent default/legality
operations use an explicit public stand-in; this does not claim it can spawn.
Batched fixture setup deduplicates byte-identical hull rows before the original
loader in both C# arms; conflicting same-ID rows still fail. The seeded grid
retains its exact trace and a generator/seed/input-hash recipe to fit the evidence cap.

## Verification and remaining red gate

`cargo fmt --check`, strict workspace/all-targets Clippy and three full locked
workspace runs passed with `TMPDIR=/tmp`: **460 passed /0 failed /2 existing
ignored per run**. New tests passed **20/20 ×3**, including the independent
200-ship allocation test covering navigation, repeated orders and queue expiry.
`cargo deny --locked check` was attempted but is unavailable (`no such command:
deny`). The library retains `#![forbid(unsafe_code)]`.

Solution build **17:12:04–17:13:06: 0 warnings /0 errors**, using
`-p:NuGetAudit=false`.
Final tools gate **18:40:40–18:49:01: all 197 projects built**, including this
lane's projects. [Managed output](RS_H45_assets/managed.json),
[final tools output](RS_H45_assets/tools.json).

All **44 requested existing oracle invocations** have passing output, including
the five required write/strict pairs and required live scripts. Initial two WIP
compile failures passed fresh retries; no foreign pin was refreshed.
Runs **17:12:05–17:58:09**: [initial output](RS_H45_assets/oracles.json),
[retries](RS_H45_assets/oracle-retries.json). New proof/benchmark binary hashes
agree for both Rust and pristine C#.

The single complete Fast run remains **red**. P1091 at 1920/default failed both
HUD skins on the recorded software-GL hashes. P1074's
`Engaged_browser_autopilot_reads_new_shared_selections` threw a null reference
at line 163; it subsequently **passed 3/3 isolated fresh processes**
(18:13:24–18:13:43). Its cause is unproven.
Three passing tests exceeded the unchanged calibrated 12.7594164456 s threshold:
SC2NaniteSupport civ25 (15.183 s), P796VariedLoadout civ35 (15.516 s), P814Gunner
(16.956 s). No client tests, baselines, timeout or quarantine changed.
[Fast output](RS_H45_assets/fast.json), [named failures/timing](RS_H45_assets/fast-details.json),
[isolation output](RS_H45_assets/isolates.json), [flake ledger](../TEST_FLAKES.md).

The additional training gate ran **18:51:05–22:00:29** with artwork, after the
shared lock. It was stopped to reserve finalization time inside the five-hour
brief cap. ClientCore finished **131/0/0**; the first MonoGame project remained
unfinished. There were **30 completed P912 window markers from 32 starts**,
including full Nanite in both styles. Mission 5 /lesson 4 failed after **20 m**
at goal **4.3**, with the previously ledgered three-probe/dead-layer signature.
This run establishes no new cause; no isolated replay fit the cap. Repeats 2/3
were not reached. No lesson, proof driver, assertion or timeout changed.
[Partial training receipt](RS_H45_assets/training.json).

Performance is local and report-only: Rust sample range **34.151–50.636 µs/tick**,
C# **69.098–73.480 µs/tick** (median ratio **2.06×**). Both time original-equivalent
planner execution/waypoint refresh with resolved geometry, 100 warmup and 1,000
measured ticks; setup/serialization excluded. Managed bytes and external glibc
allocation requests are distinct measurements. Rust workspace qualification
overlapped this short timing run, so these are not idle-machine measurements.
No rig or production claim.

Publication audit: unchanged HEAD/index, scope clean, no hygiene findings;
public evidence **1,976,335 bytes**, below 2 MB. [Audit receipt](RS_H45_assets/hygiene.json),
[final source/CSV checks](RS_H45_assets/final-state.json).
