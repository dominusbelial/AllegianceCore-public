# RS-H35 — ship motion

Started **2026-12-07T12:06:35Z** (`date -u`; report created first at 12:06:47Z).
Finished **2026-12-07T12:46:35Z**. Codex lane; base/HEAD `e5db8c2d`. No commits, pushes or stash.
All clocks below are actual UTC `date` readings from the command receipts;
long waits include the shared .NET test lock. The five-hour cap is respected.

The scalar motion implementation and independent proof are complete. The Fast
gate is **red on existing failures/timing families**, detailed below; it is not
reported as green. Cargo-deny is unavailable. Native/C# control-mask differences
are explicit rather than silently claimed as native parity.

## Brief items

| Item | Status | Evidence / actual run result | Start UTC | End UTC |
| --- | --- | --- | --- | --- |
| 1. Motion | done | `sim/motion.rs`, `sim/motion/vector.rs`; 2,723 public raw-bit steps; new movement/allocation tests 3× alone; full workspace 3× | 2026-12-07T12:06:35Z | 2026-12-07T12:40:23Z |
| 2. Differential trace | done | Fresh unchanged Core + Rust Release drivers; gzip/plain goldens and SHA-256; 96 P448a + 2,585 scripted steps exact | 2026-12-07T12:14:30Z | 2026-12-07T12:40:13Z |
| 3. Live-sourced trace | done | Real 320-host-tick config boot; 42 selected control/SimDt movement steps from 3 peers; all bits exact | 2026-12-07T12:18:52Z | 2026-12-07T12:20:52Z |
| 4. V3 100k recipe | done | 100,000 steps; seed 350035; final wall time 1.564 s; exact canonical bytes | 2026-12-07T12:32:48Z | 2026-12-07T12:40:13Z |
| 5. Negative controls | done | Two compiled source mutants caught: step 38 / ship 6 / orientation.00 / 1 ULP; step 9 / ship 9 / velocity.x / 4 ULP | 2026-12-07T12:32:48Z | 2026-12-07T12:40:13Z |
| 6. Performance | done | Five fresh-process samples at 1/400 ships; exact final states; zero Rust/native and C#/managed allocation; sensitivity control 1 call / 4096 B | 2026-12-07T12:29:14Z | 2026-12-07T12:39:56Z |
| 7. Ledger/glossary | done | 11 RS-H35 PENDING rows including the classifier audit; 11 fields each; glossary and 13 LF parity rows validate | 2026-12-07T12:29:16Z | 2026-12-07T12:46:35Z |

## Implementation and boundaries

[The motion module](../../src/Allegiance.Server.Rust/src/sim/motion.rs) owns inline
velocity, row-basis orientation and three turn rates. Inputs are explicit controls,
all 32 state bits, effective hull limits, afterburner prediction state and ripcord
state. H19's actual hull/part decoders and side/civ attribute array supply limits.
`HullStats.from_side` resolves the four native GA indexes; absent/unresolved sides
use identity. Missing hull IDs require the caller's explicit fallback record.
No universal fallback hull or new selection policy is invented.

The step retains the C# f32 expression order and width, including reciprocal
vector division. Drag retains the original f64 exponential and quotient, with
one cast back to f32. There is no FMA, reassociation, fast-math or approximate
sqrt. A cold explicit NaN path preserves the C# scalar first-NaN-operand sign
when LLVM would otherwise commute operands. The expanded corpus covers positive
durations overflowing to infinity and subsequent finite steps without masking
or normalizing NaNs in the comparator.

The branches cover spherical turn controls, torque-limited rate ramps, yaw /
negative pitch / roll and renormalization, manual axis/opposed thrust, side/back
multipliers, coast, throttle cruise, thrust clipping, boost ramp edges, partial
mount/fuel gates, ripcord suppression and turret slew including reverse/zero
time. Above-cruise speed is handled by the actual thrust/drag model; **no hard
velocity clamp** is added. `execute_move` rejects non-increasing/NaN times before
motion/ramp mutation; positive tiny/large dt is not clamped. Pure `step` retains
C#'s unvalidated dt behavior. Turret time can run backwards.

Position is unchanged by these C# entrypoints, and the prediction afterburner
pass is `useFuel=false`: fuel and energy are dumped and remain unchanged.
Position integration, sector ordering, equipment mount progression/fuel burn,
telemetry callbacks and world ownership integration remain later owners' work.
No collision, AI, weapons, networking projection or production backend is added.
The serial tick/arena boundaries remain untouched. The library still forbids
unsafe code; allocator forwarding is isolated to the allocation-test binary.

Every rule has native and C# provenance in [the parity CSV](../parity/rs-h35-ship-motion.csv):
`Igc/shipIGC.cpp:2852-3054,1618-1702,4529-4542`, `Igc/shipIGC.h:542-549`,
`Igc/afterburnerIGC.cpp:111-146`, `Igc/afterburnerIGC.h:72-93,113-116,160-165`,
`zlib/orientation.cpp:173,358-390,514-584`, `zlib/orientation.h:156,190`, and
`zlib/vector.h:97,158-166; vector.cpp:62`. All 13 rows are **test-only** and
therefore earn no production/headline parity credit.

### Existing native/oracle differences

The mounted native `Igc/igc.h:803-835` defines coast=4 through afterburner=512;
unchanged C# `ShipControlState.cs` defines coast=8 through afterburner=1024.
RS-H35 preserves the frozen **C#** values required by the brief and unchanged
clients. The parity CSV and a dedicated ledger row record this pre-existing
literal-mask discrepancy; it is not a newly certified native equality.
Native `ExecuteShipMove` also guards non-increasing time, whereas the C# public
entrypoint throws. C# supplies `Ship.Mass` (hull mass) rather than inventing any
additional mass calculation here. Production C# is unchanged.

## Differential, live and long proof

[The independent driver and reproduction commands](../../tools/rs-motion-oracle/README.md)
call unchanged `Ship.ExecuteMove`, `ExecuteTurretMove`, `ShipKinematics.Step`,
`ShipUpdate.Decode`, hull/part decoders and real side global attributes. There
is no translated C# substitute, seam or golden weakening. The canonical dump
contains position, velocity, all nine basis entries (the actual stored orientation,
not an invented quaternion), turn rates, fuel, energy, boost power, full stateM,
ripcord and afterburner-active bits. Floating values are raw IEEE hex including
signed zero/NaN. Every step is compared directly, not only by its final hash.

Final strict rebuilt run, from [the receipt](RS_H35_assets/motion-check.json):

```text
smoke: 96 steps, sha256 edf55c98145a7f332ff043ed1a021dd44b08885deedc48b9b983cafad8bb5bc9
scripted: 2585 steps, sha256 99fcc1e25e72e83496c02bc272c6f65a9a1bc03c47c1224a8703b8c72038d78c
live-controls: 42 steps, sha256 5a70b2269fc95ee7cf6e57d1d8c062c56e121a3bf3e27bed93bf259ddfd2a030
seeded: 100000 steps, seed 350035, wall 1.564 s
  sha256 8eab1eb3750bc2a539ad84aee79f4804ce03e291c3d90c47e0b49704c2f493b3
static-core-hulls: 447 hulls, 36 ability classes, 21456 steps
  core sha256 f73aa7bbce7414140f6691366f8829ea58829727660a8a86c114b29a83a55de8
  trace sha256 9090e58a2276890ebf7c73235b2444ce56138d18ad859ecc431b7fd1e4ce5af9
motion oracle: all C#/Rust canonical bytes and owned source/golden hashes match
```

This is **124,179 exact regular trace steps** in the final proof. The scripted
corpus includes every axis, opposed/manual mix, boost on/off/absent/partial and
zero-fuel cases, turn saturation, overspeed, dt boundaries, missing-hull fallback,
side GAs/unknown side, degenerate bases, signed zeros and reverse turret motion.
The optional PCore001 run consumes all 447 real hull motion records privately;
only counts/hashes/timings are public. Every engine branch is exercised with
nonidentity GA factors. Decoded private rows and their traces stay in ignored
scratch. The manifest pins only owned files, never shared Cargo files, `sim.rs`,
`lib.rs`, wire/net sources, ledgers or glossary. Current production C# hashes are
observations in the run receipt, not shared-file pins.

Live recording output ([receipt](RS_H35_assets/live-record.json)):

```text
[shutdown] clean: 320 ticks, 0 overruns
[rs-h05b] bots armed at tick 6
RECORDED 320 2079482
arrivals=62 joins=3 leaves=3 drainedReceives=56 refusedFrames=0
selectedControlFrames=42 ships=3 movementSteps=42
```

The extractor follows selected drain ordinals and actual SimDt samples, using
the production wire decoder. Synthetic hulls/initial poses isolate movement;
this is not full-world collision/stage replay. Public provenance includes tape
SHA-256 `2d0384de1e684a9de93edf781b1c3190b8d71eb10a7bb40d42e6e1fde7ccd95c`
and config hash; no raw tape, chat, names, addresses or private world poses.

V3 command, **run successfully**:

```sh
python3 tools/rs-motion-oracle/check.py --random-steps 100000 --seed 350035 \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc" --negative-controls
```

`check.py --write` deliberately refreshes gzip/plain goldens and owned hashes;
plain `check.py` rebuilds both drivers, independently regenerates C# bytes and
compares C# == Rust == saved gzip, plus strict owned-source/input hashes.
The README also reproduces the live recording/extraction and performance run.

### Compiled negative controls

Actual source replacements are compiled in disposable crates; original source,
Git index and Cargo lock are untouched. A separate 4,096-step seeded input
exercises rounding-sensitive controls. The initial fixed controls were not
sensitive to reassociation; the seeded control corpus caught both real mutants:

```text
reassociated-control-sum: step 38, ship 6, orientation.00
  expected 3f7a3a3b, actual 3f7a3a3c, ULP distance 1
widened-desired-rate-f64: step 9, ship 9, velocity.x
  expected c0c026da, actual c0c026de, ULP distance 4
```

## Report-only performance

Same linux-x64 Ryzen 9 9955HX host; Rust 1.95.0 portable thin-LTO release / one
CGU, .NET SDK 10.0.404 Release with tiered compilation disabled. Build float/ISA
overrides were unset. Five fresh processes per cell, alternating A/B order,
10,000 warm steps then 1,000,000 measured ship-steps; exact final-state equality
in every sample. Raw samples/toolchains/binary hashes are in
[the final performance receipt](RS_H35_assets/performance-final.json).

| Ships | Rust median ns/ship-step | C# median ns/ship-step | Rust allocation calls / requested B | C# managed allocated B |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 99.02 | 267.07 | 0 / 0 | 0 |
| 400 | 98.03 | 281.20 | 0 / 0 | 0 |

Both allocation meters are sensitized; the external Rust meter reports exactly
one 4096-byte request for the injected allocation. The Rust test separately
runs 100,000 mixed movement/boost/turret iterations at each population with zero
allocation calls. Parsing, boot, formatting/hash and meter IO are outside timing.
The timed loop includes control/state assignment; C# resolves production
stats per call while Rust receives cached effective values. These are shared-host
microbenchmark observations, not whole-server speedup, latency or rig qualification.

## Verification

[The frozen Rust receipt](RS_H35_assets/rust-frozen.json) records actual clocks
and output for fmt, clippy, three isolated and three workspace runs:

```text
cargo fmt --all --check: exit 0
cargo clippy --workspace --all-targets --locked -- -D warnings: exit 0
motion + motion_alloc, 3x alone: 3 passed / 0 failed each
cargo test --workspace --locked --no-fail-fast, 3x: 248 passed / 0 failed / 2 existing ignored each
cargo deny --locked check: unavailable; error: no such command: deny
```

All verification test runs explicitly used `TMPDIR=/tmp`. The .NET solution build has **0 warnings / 0
errors**, with `NuGetAudit=false` (the brief permits this). All **176 tool projects**
built green; the final motion tool was rebuilt in Release by strict certification
and the benchmark after the last tool-source change. No production C# seam was
added. [C# isolation receipt](RS_H35_assets/csharp.json):

```text
ShipKinematicsGoldenTests: 4/4 passed in each of 3 isolated runs
P928AllocationTests: 2/2 passed in each of 3 isolated runs (both Live cases; artwork present)
```

Each existing oracle was actually run without a `--write` refresh. Checkers own
the shared lock; none was wrapped in flock. The schema checker additionally
passed using its supported `--dotnet` adapter that locks only dotnet execution.

| Existing checker | Result | Actual UTC clock span |
| --- | --- | --- |
| `tools/rs-igc-oracle/check.py` | pass | 2026-12-07T12:22:17Z → 2026-12-07T12:24:57Z |
| `tools/rs-igc-oracle/check_h24.py` | pass | 2026-12-07T12:24:57Z → 2026-12-07T12:27:41Z |
| `tools/rs-cvh-oracle/check.py` | pass | 2026-12-07T12:27:41Z → 2026-12-07T12:28:34Z |
| `tools/rs-oracle/bundles/check.py` | pass | 2026-12-07T12:28:34Z → 2026-12-07T12:39:02Z |
| `tools/rs-oracle/schema/check.py` | pass | 2026-12-07T12:39:02Z → 2026-12-07T12:39:03Z |
| `tools/rs-tcp-oracle/check.py` | pass | 2026-12-07T12:39:03Z → 2026-12-07T12:40:24Z |
| `tools/rs-ingress-oracle/check.py` | pass | 2026-12-07T12:40:24Z → 2026-12-07T12:40:48Z |
| `tools/rs-output-oracle/check.py` | pass | 2026-12-07T12:40:48Z → 2026-12-07T12:41:17Z |
| `tools/rs-udp-oracle/check.py` | pass | 2026-12-07T12:41:17Z → 2026-12-07T12:41:39Z |
| `tools/rs-udp-oracle/schedule/check.py` | pass | 2026-12-07T12:41:39Z → 2026-12-07T12:42:03Z |
| `tools/rs-ws-oracle/check.py` | pass | 2026-12-07T12:42:03Z → 2026-12-07T12:43:32Z |

[Oracle outputs/clocks](RS_H35_assets/oracles.json),
[solution build output](RS_H35_assets/solution-build.json) and
[tool build output](RS_H35_assets/tools.json) retain the actual run output.

### Fast gate remains red

One `tools/run-tests.sh --tier fast --no-build` run executed **17,696** tests:
**17,685 passed, 7 skipped, 4 failed**. Infrastructure checks passed. There were
seven executions over the calibrated **11.535 s** limit (six of them assertions
passed). No filters, goldens or timing limits were weakened. Details:
[Fast receipt](RS_H35_assets/fast-details.json).

- P1091 1920/default Classic: actual software-GL hash `C100F69A43C7A4E8` versus
  `DEAF3D5912741439`; Modern `1093B39B5B9BA161` versus `28FB84F3BD41A188`.
  Both match the pre-existing persistent renderer characterization in TEST_FLAKES.
- `NpcAsteroidContentionLiveTests.Two_same_side_idle_miners_lower_ore_keeps_rock_higher_ore_redirected_to_unload`:
  higher-ore ship had not sold before the real-time deadline; existing load-sensitive family.
- `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity`: one extra queued receipt;
  existing intermittent family, previously reproduced on its base.

Fresh method-only mining isolations under the shared lock: contention: pass/pass/pass; capacity: pass/pass/pass.
[Their receipts](RS_H35_assets/isolation.json) and the appended
[flake ledger entry](../TEST_FLAKES.md) keep these observations distinct from
motion equality. The six passing timing-overrun cases are the already-ledgered
P796 civ 35, SC2 civs 25/3, P814b turret preference, P999 civ 5 and P1000 civ 3
families. The failed contention case is the seventh timing offender.

## Ledger, hygiene and handoff

The classifier was run exactly as requested:

```sh
python3 tools/rs-oracle/classify_changes.py --from e5db8c2d --to WORKTREE --audit-clean
```

Its audit row and ten explicit contract/proof rows have commit **PENDING** and
7th-column owner **RS-H35**. Python csv validates every ledger row has 11 fields;
all 11 new rows have the correct owner/commit; fields containing commas are
quoted. Shared ledger/glossary changes are additive. The native-mask difference
has its own row. All rows await Claude review; no production reachability or
review approval is claimed. Glossary links and the 13-row LF parity CSV validate.

No C# production/client code, protected wire/net/transport/state/journal/tape
paths, WS-lane files, Cargo dependencies/lock or service/env/compose files changed.
Cargo gains only this session's example/test blocks; `sim.rs` gains only the
motion module declaration. No new service, port or operator environment variable
requires compose changes. No media, secrets, personal emails, private IPs,
absolute home paths or decoded private game data are added. Public evidence is
below 2 MB; raw logs/private recording stay in ignored `.scratch/rs-h35/`.
The pre-existing untracked brief remains untouched. All changes are left in the
working tree, with nothing staged, committed, pushed or stashed.
