# RS-H36 sector stage oracle

The production Rust library is `sim::stages`. A single owner passes authoritative
simulation time (the existing H24 owner's `now`) to `Mission::update`. The module
owns ordered sector memberships, generation-checked model handles, retained
snapshot buffers and deadline queues. A ship's live sector is read again after
callbacks; stopped-plot decisions and movement-start clocks belong to each sector. It calls H35 motion at the native execute
phase, or inside each legacy model update; deferred position integration follows
contacts. It does not enable a process backend or modify H24's existing empty-world
proof. H37 and later bodies attach through synchronous `Hook::call` callbacks.

`prepare.py` builds scratch copies of actual Core sources. It asserts every
instrumentation/stub anchor, keeps production Mission/Sector loops, snapshots,
rechecks, ship gates, clocks, motion and TiDi arithmetic intact, and replaces
out-of-scope collision, damage, AI/equipment *resolver bodies* with recorded
callbacks. Synthetic player ships have no mounted equipment or autonomous plans.
The production source tree and Core project are read-only. A second driver links
the pristine production Core through the existing `rs-oracle-runner` friend;
its live state/clock transcript must equal the instrumented driver's state.

Run from the repository root with the pinned Rust toolchain on PATH. Checkers
own `/tmp/allegiance-test-tiers.lock`; **never wrap them in flock**. Builds use
`NuGetAudit=false`, writable task caches and `TMPDIR=/tmp`.

```sh
# Deliberate refresh, then strict independent regeneration.
python3 tools/rs-stage-oracle/check.py --write --negative-controls
python3 tools/rs-stage-oracle/check.py --negative-controls

# All public scripts, golden SHA-256/row counts and allocation sensitivity proof.
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked \
  --test stages --test stages_alloc

# Report only; five fresh processes per cell, alternating arms.
python3 tools/rs-stage-oracle/bench.py \
  --output docs/reports/RS_H36_assets/performance.json
python3 tools/rs-stage-oracle/bench.py --overhead-only \
  --output docs/reports/RS_H36_assets/overhead.json
```

The canonical LF transcript starts `tick|stage|sector|object|time|delta`.
Times are sixteen lowercase hexadecimal f64 bits. Mutation callbacks have explicit `callback.<operation>` rows; a script fails if any
requested callback never executes. State rows append position,
velocity, right/up/backward basis and turn rates as eight-digit f32 bits, without
quantization or tolerance. Clock rows also include mission time, TiDi scale/EMA,
engaged/manual flags, next payday and refusal. Sector rows preserve duplicate
membership and order. Gzip goldens use `mtime=0`; their uncompressed SHA-256 and
row counts are independently checked by Rust tests. Missing fixtures fail.
The live fixture also runs at all four flag combinations, with independent C#
transcript digests for each. Only owned source files and public fixture bytes are pinned. Shared registries,
Cargo manifests/lockfiles, ledgers and glossary are never manifest inputs.

Coverage includes all four ship-phase/collision-queue flag combinations, fresh
phase snapshots, spawn/remove/transfer inside callbacks, duplicates and reused
wire IDs, nested sector updates, stable equal-time timers and due insertion from
a callback, paused ticks, TiDi engage/release/manual/off/on transitions, exact
chunk boundaries, clock refusal timing, countdown/payday strict deadline precedence, mission stage/sector-active
changes, empty missions/sectors and 40 sectors/400 ships. Ship gates cover parent,
parent docked, docked, dead and equal-time ships, plus oxygen equality, expiry and
fire-once clocks. Damage, collision detection, weapons and AI decisions remain
later sessions; their ordering is exposed without inventing their mechanics.

Two real Rust source mutants compile in disposable scratch crates: swap combat
and asteroid contact stages, and omit membership rechecks. Each must diverge and
report tick, stage, sector and object (plus exact expected/actual rows). No working
source, Cargo lockfile or fixture is patched by negative controls.

## Live-sourced proof

Record genuine config-boot TCP bots with the unchanged H05b recorder under the
shared lock. Keep the raw tape and logs in ignored scratch:

```sh
flock /tmp/allegiance-test-tiers.lock dotnet build \
  tools/rs-oracle/runner/runner.csproj -p:NuGetAudit=false
flock /tmp/allegiance-test-tiers.lock dotnet \
  tools/rs-oracle/runner/bin/Debug/net10.0/rs-oracle-runner.dll record \
  --config tools/rs-oracle/runner/v1/combat.json --seed 74004 --script combat \
  --tape .scratch/rs-h36/combat.alj --ticks 1200
python3 tools/rs-stage-oracle/extract_live.py .scratch/rs-h36/combat.alj
python3 tools/rs-stage-oracle/check.py --write --negative-controls
python3 tools/rs-stage-oracle/check.py --negative-controls
```

The extractor walks every taped SimDt tick and **selected Drain ordinals**, then
uses the actual Core `ShipUpdate.Decode` to decode FM24 controls. Public fixtures
contain only logical ticks/ships, controls, raw clock samples, synthetic hulls and
hash provenance. Names, packets, endpoints, private core data and world poses
stay in scratch. All 1,200 clocks and all stage/ship state rows must match, including
ticks without new controls. This proves motion inside real Core stage order on
live-sourced inputs; it does not claim authoritative-world/collision replay.

The benchmark brackets warmed stage loops and reports C# managed allocated bytes
and Linux/glibc Rust allocator calls/bytes. Boot, parsing, hashing and formatting
are outside timing. The Rust global-allocator test also exercises nested passes,
remove/readd churn and timer churn at steady high-water capacity, for all flags.
Allocator forwarding is unsafe only in the isolated test binary; the library
retains `#![forbid(unsafe_code)]`. Both meters have a real 4,096-byte positive
control. These are local microbenchmarks, not capacity, tail-latency or rig claims.

Dispatch-only measurements set ship clocks to 1e9, exercising unchanged forward-time
guards while every phase/model walk still visits all 400 ships. This separates
walk/dispatch overhead from the accompanying stage-plus-motion measurement. Both
measurements retain original C# snapshot allocations. Scratch buffers are returned
even if a callback unwinds; arena slot reuse requires an outer quiescent boundary
with no active snapshot and no external publication reader.
