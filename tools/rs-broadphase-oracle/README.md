# RS-H37 broadphase oracle

`collision::broadphase` ports original C# `Collider`, ordered `BroadPhase`
candidates and all five Sector formation modes. Hull support data borrows H20
CVH files; vertices never enlarge the C# radius bound. The library remains safe,
scalar, serial and independently callable from H36 hooks. No production backend,
new dependency or C# production seam is enabled.

The executable C# oracle links Core sources read-only. `prepare.py` asserts five
scratch-only replacements: the four legacy Detect calls become a recording
callback (later H38/H39 bodies return no contacts), and the uniform-velocity
ship early return exposes its formed table. Collider, BroadPhase, every formation
loop, eligibility gate, list walk and native collider builder remain original.
The separate baseline links pristine Core. Direct scenes and live runs must
match its entire transcript; legacy formation also checks its pooled scalar
table after executing real narrowphase/dispatch. Dispose clears Data/Hull and
orientation, so that control compares every retained scalar and ordinal rather
than inventing identity after release. Native formation uses actual private
`BuildNativeColliders`/`NativeContactPair` through read-only reflection.

All floats are raw IEEE bits. Canonical LF rows identify step, pass, ordinal,
identity, category/mask, radius/scale/shape, position/velocity/orientation,
step endpoints and bounds, then each candidate index and (I,J). Summaries carry
filtered/unfiltered candidate counts, chosen axis/algorithm/covering count and
the full quadratic reference count. Algorithm annotation reads C#'s actual
private widest-axis method; it never supplies candidates. Pair order is always
registration-index order, independent of IDs. Categories are a Rust encoding of
C# type predicates, **not native attribute masks**. `Masks` is the generic
pure-filter API exercised by synthetic scenes; Sector policies use exact kinds.

Run from the repository root with the pinned Rust toolchain on PATH. Checkers
own `/tmp/allegiance-test-tiers.lock`; never wrap them in `flock`.

```sh
python3 tools/rs-broadphase-oracle/check.py --write --negative-controls
python3 tools/rs-broadphase-oracle/check.py --negative-controls
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked \
  --test broadphase --test broadphase_alloc
python3 tools/rs-broadphase-oracle/bench.py \
  --output docs/reports/RS_H37_assets/performance.json
```

`--write` deliberately refreshes gzip goldens and input scripts (mtime=0), digests and
owned-source manifest. A plain check rebuilds both languages and independently
checks C# == Rust against saved canonical digests and scripted golden bytes. The large random trace retains its digest; compressed raw input scenes reproduce it. No shared Cargo/module/ledger/glossary file is
pinned. Current C# source hashes are observations in the run receipt. The default
random corpus is 256 finite scenes, seed 370037. Scripted cases also exercise
signed zero, subnormals, nonfinite values including signaling/payload NaNs, negative/zero radii, shape reduction,
1023/1024/1025 endpoint storage boundaries and exact dense thresholds. Every
scene compares against the full O(n²) bounds predicate. Known C# pathological
mismatches are emitted individually as missing/extra pairs, never repaired or
masked by a tolerance. Finite regular/random scene mismatches fail.

The live input is the existing sanitized RS-H36 1,200-tick `v1/combat.json`
recording fixture: every SimDt and selected control frame is used once, with
synthetic hulls/poses and the original stage engines. C#'s existing model-phase
observer snapshots real native formation before contacts; Rust registers a
synchronous H36 hook, observing movement starts at original model callbacks.
No frozen H35/H36 interface accessor is needed. The literal H36 synthetic hull
has zero Length; that native-formation table is preserved exactly. A second
explicit radius-32 sphere probe reuses every live position/velocity and original
category/ordinal with positive bounds, calling actual C# Collider/BroadPhase.
It changes no world state and never enters H38/H39 contact resolution. This proves live-sourced
formation and broadphase, not a replay of the private authoritative world or
H38/H39 contact resolution. The original recording's provenance stays in H36's
`live.provenance.json` and is observed by the checker.

Negative controls compile actual Rust mutations in disposable scratch crates:
reverse sparse pair order, and remove the category filter. Both must diverge,
with step, pair index and field diagnostics as well as first summary divergence.
No working source or expected bytes are patched.

Performance uses five fresh processes per population/path, alternating arms,
at 40/400/2,000 colliders. C# enumerates its original stream; Rust writes the
required ordered vector into retained storage. Complete ordered little-endian
(I,J) SHA-256s also agree, including all 1,999,000 dense pairs. Allocation tests
exercise formation, churn and both algorithms after warming their high-water
marks; unsafe system-allocator forwarding is confined to an isolated test
binary. A glibc external meter brackets the Release kernel and is sensitized by
a real 4,096-byte allocation. All measurements are report-only microbenchmarks.

The full brief gates can be reproduced with `verify.py rust`, `verify.py managed`,
`verify.py oracles`, then `verify.py fast`. These keep full output in ignored
scratch and compact, dated command receipts in the report assets. Managed
builds disable NuGet auditing for this qualification; existing oracle scripts
are invoked directly and retain their own lock handling. `hygiene.py` checks
owned paths, the unchanged staging area, ledger CSV width/owner/commit fields,
LF parity rows, publication content and the 2 MB evidence cap without a commit.
