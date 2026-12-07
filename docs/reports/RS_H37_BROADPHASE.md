# RS-H37 — Broadphase and collider formation

Start: 2026-12-07T16:04:59Z. End: 2026-12-07T17:14:43Z. Clocks are actual `date -u` observations;
command spans include waits for the shared .NET test lock. Codex lane; base
`4fa5bd81`. No commits, pushes or stash. Changes remain in the working tree.

The scalar implementation and seven brief items are complete. Quadratic set equality
has documented pre-existing C# exceptions; no missed pair was found. **The repository
qualification gate remains red on existing C# Fast failures and timing families.**
Cargo-deny is unavailable. No production C# or client code changed, and no Rust
backend is enabled.

## Brief items

| Item | Status | Evidence / actual run result | Start UTC | End UTC |
| --- | --- | --- | --- | --- |
| 1. Collider formation and broadphase | done | Five pass modes; raw-bit C# equality; final safe scalar kernel; retained scratch | 2026-12-07T16:04:59Z | 2026-12-07T16:59:05Z |
| 2. Differential scripted scenes | done | Eight suites; 122,243 canonical rows; original and pristine Core controls agree | 2026-12-07T16:20:38Z | 2026-12-07T16:59:05Z |
| 3. Brute-force cross-check | done | 256 C#-paired random scenes + 512 independent Rust scenes; no missed pairs; C# extras retained and recorded | 2026-12-07T16:20:38Z | 2026-12-07T16:59:05Z |
| 4. Live-sourced 1,200 ticks | done | 4,800 sector tables; 896 literal pairs + 1,200 radius-32 control pairs; pristine equality | 2026-12-07T16:20:38Z | 2026-12-07T16:58:59Z |
| 5. Negative controls | done | Compiled reversed-order and dropped-filter mutants caught at step/pair/field | 2026-12-07T16:20:38Z | 2026-12-07T16:59:05Z |
| 6. Performance and allocations | done | Five fresh processes per cell; 40/400/2,000 sparse/dense; 0 Rust allocations; real 4,096 B control | 2026-12-07T16:20:38Z | 2026-12-07T16:55:47Z |
| 7. Ledger, glossary, parity | done | Additive glossary; 17 LF parity rows; 11 PENDING RS-H37 ledger rows incl. classifier audit; CSV width validated | 2026-12-07T16:25:26Z | 2026-12-07T17:14:43Z |
| Qualification gate | not done | Fast red: five existing assertion failures and four timing overruns; other commands recorded below | 2026-12-07T16:22:34Z | 2026-12-07T17:14:43Z |

## Implementation and provenance

`collision::broadphase` exposes reusable collider formation and ordered candidate
vectors at the reserved collision boundary. H20 hull files remain borrowed and
immutable: original/desired/effective radius, scale, ellipse equation, true/current
shape and orientation remain available to H38. Support vertices do not enlarge
the original C# bound. Missing hulls retain the sphere fallback; zero/nonpositive
file radii and shape caps follow executed C# behavior.

Step math retains f32 subtraction, component multiply, then addition. Static
bodies never evaluate velocity times duration. MathF min/max preserve signed zero
and NaNs. Arithmetic quiets signaling NaNs while copied state preserves original
bits, without changing H35. There is no FMA, reassociation, approximate math or SIMD.

The widest-axis sweep uses C# spread ties (X, then Y, then Z), Single.CompareTo
(NaNs first; signed zeros equal), then registration index. The dense probe and
ceil-three-quarter threshold are unchanged. Sparse active removal retains the
negated comparison, including NaNs. An in-place tuple sort produces exactly the
original first-index buckets / sorted-second-index stream. Dense direct loops
already produce that order. No pair is truncated; new high-water capacity can
grow, while warmed buffers retain capacity and allocate/free nothing.

| Pass | Original registration order and eligibility | Immutable pair gate |
| --- | --- | --- |
| Combat | Projectile/missile presence gate; ordnance/ships/probes in model order, then positioned rocks, then positioned stations | Ordnance against ship/probe/rock/station |
| Ship–asteroid | Models/list guards; non-dead ships, then positioned rocks | Ship against rock |
| Ship–ship | At least two models; non-dead ships with mission and no dock; uniform velocities skip detection | All formed pairs |
| Ship–station | Models/list guards; non-dead ships with mission and no dock, then positioned stations | Ship against station |
| Native queue | Original live/member/sector/parent/rescue gates; supported models, then live positioned rocks, then live stations | Combat plus ship against ship/probe/mine/treasure/rock/station |

Ordinal indexes are rebuilt in original list order. Repeated references/IDs remain
separate registrations; pair indexes satisfy i<j and are never duplicated. Native
newborn bounds retain the conservative backward extension, with original f64
clock subtraction/max followed by f32 vector math. Invalid native station centers
become zero. Detect's count<2 return leaves zero bounds; the native zero-time
boundary explicitly steps every collider. Warp-cone contacts bypass this
broadphase and remain H38/H39 work, as in C#.

Native anchors and exact C# policies are in the
[17-row parity sheet](../parity/rs-h37-broadphase.csv):
`_Utility/HitTest.cpp:14-110,552-575,844-860`,
`_Utility/KDroot.cpp:166-205`, `_Utility/KDnode.cpp:238-331`,
`Igc/clusterIGC.cpp:255-321`, `Igc/shipIGC.cpp:1416-1419`,
`Igc/projectileIGC.cpp:53-69,166-190`, `Igc/probeigc.cpp:115-118`,
`Igc/asteroidigc.cpp:36-39`, `Igc/stationIGC.cpp:244-249`,
`Igc/mineigc.cpp:103-116`, `Igc/treasureIGC.cpp:193`.

Sparse/dense algorithms, category-bit encoding, registration ordinals and separate
legacy passes are **C# port design**. Native projectile point/sphere differences
are explicit: C#'s ordnance sphere and type radius are retained. Mutable launcher,
friendly-fire, damage and dispatch death gates remain later contact work. Every
parity row is test-only and earns no production/headline credit. No service,
operator setting, dependency or deployable backend is introduced.

## Independent differential and quadratic proof

[Reproduction commands](../../tools/rs-broadphase-oracle/README.md),
[final dated proof receipt](RS_H37_assets/proof.json).
The C# driver compiles original Core sources read-only with five asserted
scratch-only observation/stub insertions. Collider, BroadPhase, formation loops,
filters and native builder are original. The four legacy Detect calls record the
formed table and return no H38/H39 contacts; the uniform-velocity early return
also exposes its table. A separate driver links pristine production Core.

Direct scenes and live transcripts match pristine Core completely. Legacy
formation additionally matches every retained pool scalar and ordinal after
real pristine narrowphase/dispatch; disposal clears Data/Hull/orientation, so
those released references are not invented by the control. Native formation
uses the original private builder and type filter through read-only reflection.
No production seam or frozen H35/H36 accessor was needed.

Canonical LF rows include ordinal, identity, kind/category/mask, static flag,
radii/scale/shape, position/velocity/basis, endpoints/bounds as raw IEEE bits,
filtered/unfiltered counts, selected axis/path/covering count, and every ordered
pair index. No tolerance, NaN canonicalization or quantization is used. Gzip
inputs and scripted goldens use mtime=0; the larger random trace retains its
canonical digest. Strict checking rebuilds both languages, compares all bytes
and checks owned source/input/golden hashes. Shared registries, Cargo files,
ledgers and glossary are never manifest pins. C# hashes are observations only.

| Suite | Steps/ticks | Detection calls | Canonical rows | Candidate pairs | SHA-256 prefix |
| --- | ---: | ---: | ---: | ---: | --- |
| boundaries | 16 | 16 | 61 | 8 | `a7bac7f2a9f4ba2c` |
| categories | 7 | 7 | 356 | 138 | `3437d5f856b6e1e8` |
| switch-and-order | 68 | 68 | 13,320 | 3,701 | `35ebba7f88e0b8b5` |
| hull-bounds | 39 | 39 | 195 | 39 | `eb108e45e8ba4d9b` |
| formation | 22 | 110 | 555 | 75 | `e157ab4547a041d6` |
| nonfinite-policy | 36 | 36 | 191 | 28 | `fd1df9734d23424b` |
| random | 256 | 256 | 91,373 | 39,112 | `6e90c95ba27f9b09` |
| live | 1200 | 4800 | 16,192 | 2,096 | `7d55393cd2711f8e` |

Coverage includes empty/single, coincident, exact tangency and one-ULP overlap,
all sweep axes and ties, signed-zero/subnormal/reverse/zero durations, crossings
in one step, every kind/filter/mask combination, 1023/1024/1025 storage boundaries,
exact dense thresholds, all five formation gates, actual Sector remove/reinsert,
duplicate registrations, cached/resolved/missing/zero-hull geometry and ellipse
shape changes. All 256 seeded scenes use seed 370037. An additional 512-scene
Rust test compares against an independently written full three-axis O(n²)
predicate, including asymmetric pure filters and duplicate identities.

### Existing C# broadphase discrepancies

No missed pair was found. Ordinary scripted/random bounds agree with the
quadratic reference. NaNs on the sweep axis produce **extra** C# candidates:
expired-active removal negates <=, and the sparse path checks only the other
axes. Rust retains the exact C# vector. The checker requires the exact named
exception list and fails on any new discrepancy; it never repairs C#.

`formation`: step 12 / asteroid: extra [[0, 2]]; step 12 / ship: extra [[0, 1]]; step 12 / station: extra [[0, 2]]; step 12 / native: extra [[0, 1], [0, 2], [0, 3], [0, 4]].

`nonfinite-policy`: step 0 / all: extra [[0, 1], [0, 2], [0, 3], [0, 4]]; step 1 / all: extra [[0, 1], [0, 2], [0, 3], [0, 4]]; step 16 / all: extra [[0, 1]]; step 19 / all: extra [[0, 1], [0, 2]]; step 20 / all: extra [[0, 1], [0, 2]]; step 22 / all: extra [[0, 1], [0, 2]]; step 23 / all: extra [[0, 1], [0, 2]]; step 25 / all: extra [[0, 1], [0, 2]]; step 26 / all: extra [[0, 1], [0, 2]]; step 28 / all: extra [[0, 1], [0, 2]]; step 29 / all: extra [[0, 1], [0, 2]].

A separate finite degenerate-bound audit also exercises a zero-width point
at another box's minimum coordinate, then reverses registration order. It calls
both original/pristine C# and the same Rust driver on the public
[script](RS_H37_assets/zero-width.script.json); exact results and the quadratic
difference are in [the receipt](RS_H37_assets/zero-width-proof.json).
Observed differences: `[{'step': 0, 'passName': 'all', 'missing': [], 'extra': [[0, 1]]}]`. No pair was missed.

### Signaling-NaN regression

The extended comparison caught a pre-fix mismatch at `nonfinite-policy`, step 25,
collider 0, `stop.x`: C# `7fc12345`, old Rust `7f812345`, input position
`7f812345`. The collider now quiets the computed endpoint/bounds while retaining
raw position/start bits. All 36 nonfinite/payload scenes now match original and
pristine Core. The specific raw-bit regression also has an isolated Rust test.
[Actual pre-fix receipt](RS_H37_assets/nan-regression.json).

## Live-sourced 1,200-tick run

This reuses the exact sanitized H36 `v1/combat.json` recording: seed 74004,
7,440,599-byte tape, 1,200 recorded/replayed ticks, 2,685 selected FM24 controls,
three ships and every taped SimDt once. No tape repetition or synthetic tick
extension is used. The original provenance and observed input hash are retained
in the proof receipt; raw packets, names, endpoints and private world data are
not published.

The fixed H36 Rust stage API supplies synchronous model/collision callbacks;
movement starts are observed at the original callbacks. C#'s existing model-phase
observer captures original native formation before contacts. Both stage engines
advance original movement; this does not claim authoritative-world/AI/weapon or
H38/H39 replay.

The literal H36 synthetic hull has zero length. That input is preserved exactly,
including its zero-radius native formation. A second explicit radius-32 sphere
probe uses the same live swept poses, categories and ordinals with positive
bounds through real C# Collider/BroadPhase calls. It changes no live world state
and never enters contact resolution. Scripted CVH/radius scenes independently
cover actual formation scale and support metadata.

| Stream | Sector tables | Candidate pairs | Exact SHA-256 |
| --- | ---: | ---: | --- |
| native. | 2400 | 896 | `94e843f5310598ad22a8d53f11c8df2d0bd44aac678a2892681ed4160f450125` |
| radius32. | 2400 | 1200 | `bb3c8e29d2b497ef32fecea5d9f56f6711dad90bcebe482d0fc30e54d8ccf3ea` |

## Compiled negative controls

Actual Rust source mutations compile in disposable crates. No working source,
expected output or Cargo lockfile is patched. Exact caught diagnostics:

```text
swapped-pair-order: step 0 / combat / pair index 0 / field I
  expected 0|combat|pair|0|0|1
  actual   0|combat|pair|0|1|2
dropped-category-filter: step 0 / combat / pair index 1 / field I
  expected 0|combat|pair|1|1|2
  actual   0|combat|pair|1|0|2
  first summary divergence: candidateCount (expected 2; actual 6)
```

## Report-only performance and allocation note

Linux x86_64, Rust 1.95.0 / LLVM 22.1.2 Release thin LTO, .NET 10 Release with
tiered compilation disabled. Five fresh processes per cell alternate arm order.
Boot, input parsing, SetStep, formatting and hashing are outside timed loops.
Sparse scenes have n-1 neighboring pairs; dense launches have n(n-1)/2.
C# enumerates/counts its original stream; Rust materializes the required ordered
vector into retained capacity. These are local shared-runner microbenchmarks,
not server capacity or latency certification.
[All samples and exact pair digests](RS_H37_assets/performance.json).

| Colliders | Path | Pairs | Rust µs/call | C# µs/call | Rust alloc B/call | C# managed B/call |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 40 | sparse | 39 | 0.243 | 2.456 | 0 | 3,840 |
| 40 | dense | 780 | 1.617 | 5.706 | 0 | 120 |
| 400 | sparse | 399 | 2.422 | 25.356 | 0 | 32,640 |
| 400 | dense | 79,800 | 158.803 | 474.287 | 0 | 120 |
| 2000 | sparse | 1,999 | 12.234 | 107.470 | 0 | 192,664 |
| 2000 | dense | 1,999,000 | 4622.129 | 11574.287 | 0 | 32,144 |

Every timed Rust cell had zero allocator calls and zero requested bytes. A real
positive control reported one call / 4,096 B. The isolated Rust allocator test
also counts frees while rebuilding formation, churning remove/reinsert order and
alternating sparse/dense paths at 40/400/2,000 colliders after warmup. The library
retains `#![forbid(unsafe_code)]`; unsafe allocator forwarding is test-only.
Dense 2,000-body output contains all 1,999,000 ordered pairs (about 32 MB of pair
payload); capacity growth is a cold high-water event and never drops candidates.

## Repository verification

Actual commands, clocks and output:
[Rust](RS_H37_assets/rust.json), [managed](RS_H37_assets/managed.json),
[existing oracles](RS_H37_assets/oracles.json), [Fast command](RS_H37_assets/fast.json),
[Fast details](RS_H37_assets/fast-details.json),
[aim isolation](RS_H37_assets/isolation.json),
[NPC isolation](RS_H37_assets/npc-isolation.json).
Full logs/TRX remain in ignored scratch; public receipts retain summaries and
full-output hashes. Oracle checkers own the shared .NET lock and were never
wrapped in flock.

- `cargo fmt --check` and strict all-target clippy: passed.
- Final workspace tests (270 passed / 2 ignored doc examples per run): 3/3 completed green; new tests alone: 3/3 completed green. Six new tests include independent differential, scalar reference, identity/order, H20 borrowing, signaling-NaN regression and allocation proof.
- Cargo-deny: unavailable (`error: no such command: deny`); existing CI checker retained.
- Solution: 0 warnings / 0 errors with `-p:NuGetAudit=false`; all 179 tool projects built. The final checker rebuilt the modified oracle projects afterward.
- `P928AllocationTests`: 3/3 standalone runs green, 2 cases per run.
- `ShipKinematicsGoldenTests`: 3/3 standalone runs green, 4 cases per run.
- Existing oracle sweep: 15/15 completed green. Full required list: IGC, H24, CVH, bundles, schema, TCP, ingress, output, UDP, UDP scheduling, both WS suites, motion, directory, directory live, stages.
- No production C# seam, HUD, training, service, dependency or operator-setting change.

### Fast remains red

One unchanged Fast sweep ran 17,696 tests in 652.5 s:
**17,684 passed, 5 failed, 7 not executed**. All nine
infrastructure checks passed. The calibrated limit was
11.882 s. No assertion, golden, timeout,
tier, quarantine or calibration was weakened.

| Failure | Actual message |
| --- | --- |
| `Allegiance.ClientCore.Tests.P890OwnAimLoopbackTests.Turning_and_firing_preserve_client_aim(training: False, model: "native")` | skirmish/native sustained aim drift |
| `Allegiance.Core.Tests.NpcWingmanAttackLiveTests.Wingman_engages_nearest_enemy_closes_distance_and_deals_damage` | the enemy must take REAL damage (fraction dropped below 1.0): fraction=1 after 20000 ticks |
| `Allegiance.Core.Tests.NpcAutopilotLiveTests.Damaged_npc_take_cover_now_produces_observable_movement` | take-cover must produce real movement toward the hiding station: d0=486.0 minD=337.5 dockedHide=False |
| `Allegiance.ClientCore.MonoGame.Tests.P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct(width: 1920, skin: "Modern", scale: "default")` | Assert.Contains() Failure: Sub-string not found; String:    "RGBA 1920 Modern 1093B39B5B9BA1616BF0C8AD"···; Not found: "28FB84F3BD41A1886F25D682CA62FB590F10FEDF1"··· |
| `Allegiance.ClientCore.MonoGame.Tests.P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct(width: 1920, skin: "Classic", scale: "default")` | Assert.Contains() Failure: Sub-string not found; String:    "RGBA 1920 Classic C100F69A43C7A4E8DE520F9"···; Not found: "DEAF3D5912741439BF1F8487539FECD77D9B457AB"··· |

The two P1091 software-GL signatures match the existing Classic/Modern ledger
entries. P890 native aim drift and both NPC signatures also have existing entries.
Production C#/client code has no diff from base; no Rust backend can affect these
runs. Isolation is evidence about this run, not a claimed fix or cause.

P890: 3/3 standalone runs green (all four theory cases each time). NpcWingmanAttackLiveTests: 3/3 standalone runs green. NpcAutopilotLiveTests: 3/3 standalone runs green.

| Timing offender | Seconds | Assertion outcome |
| --- | ---: | --- |
| `Allegiance.ClientCore.Tests.P814GunnerTests.P814b_TurretCarrier_pref_keeps_or_beats_the_Best_hulls_turret_seats` | 15.266 | Passed |
| `Allegiance.ClientCore.Tests.P796VariedLoadoutTests.Varied_equips_every_legal_hull_and_part_of_the_role_over_many_purchases(civ: 35)` | 14.259 | Passed |
| `Allegiance.ClientCore.Tests.SC2NaniteSupportTests.Support_selection_obeys_research_dock_budget_and_mounts(civ: 25)` | 12.209 | Passed |
| `Allegiance.Core.Tests.NpcWingmanAttackLiveTests.Wingman_engages_nearest_enemy_closes_distance_and_deals_damage` | 33.320 | Failed |

## Change tracking and hygiene

The unchanged classifier was run with
`python3 tools/rs-oracle/classify_changes.py --from 4fa5bd81 --to WORKTREE --audit-clean`.
[Actual classifier output and explicit row normalization](RS_H37_assets/classifier.json).
Its audit row is retained with commit `PENDING` and seventh-field owner `RS-H37`.
Every new ledger row uses that owner and commit value. Python csv validation
checks every repository ledger row has 11 fields; comma-containing fields are
quoted. The glossary and 17 LF-only test-parity rows validate.

[Working-tree hygiene receipt](RS_H37_assets/hygiene.json) checks owned path
boundaries, the empty staging area, secrets/personal emails/absolute home paths/
private addresses, no new media and the 2 MB evidence cap. The commit-range
publish guard reports `no new commits`; the working-tree scan covers actual
uncommitted additions. The final hygiene evidence is below 2 MB. The user-supplied internal `RS-H37_BRIEF.md` remains
untouched and untracked. No commits, pushes, stash or production activation.
