# RS-H38 narrowphase oracle

Production Rust is `collision::narrowphase`, consuming fixed H37 colliders and
candidate streams plus immutable, cold H20 hull support. Scalar mixed widths,
CVH sub-shape order, strict support ties, reflected interval probes and
Gilbert/Johnson region/fallback priority follow original Core. No dependency,
SIMD, production backend or contact resolver is added.

The C# driver calls actual `NarrowPhase.TestPair`, the internal boundary API,
private Johnson routine (a typed Span delegate), `Collider` support and
`CollisionDetector.Detect`. A scratch Core only adds coverage counters inside
NarrowPhase; **every transcript also equals a pristine Core build**. Production
C# and H35/H36/H37 interfaces are read-only. Raw IEEE bits have no tolerance.

C# narrowphase does not return a contact point/normal. Transcript witness fields
are diagnostic seed normals and the two support points at returned impact time,
computed by original Collider APIs. They are not H39's separation normals or
resolved contact points. Queue sorting in the proof adapter checks cached hit
expansion against original C# Detect; the library itself returns candidate order.

```sh
python3 tools/rs-narrowphase-oracle/check.py --write --private --negative-controls
python3 tools/rs-narrowphase-oracle/check.py --private --negative-controls
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked \
  --test narrowphase --test narrowphase_alloc
python3 tools/rs-narrowphase-oracle/bench.py \
  --output docs/reports/RS_H38_assets/performance.json
```

Scripts take their own `/tmp/allegiance-test-tiers.lock`; never wrap `check.py`
in flock. The supplied `verify.py managed|rust|oracles|fast` runner retains full
ignored logs and dated compact receipts. NuGet auditing is disabled for the
qualification build, as allowed by the brief. Writable Cargo/NuGet caches live
under temporary storage; no machine home is written.

`--write` refreshes gzip scripts/traces (mtime zero) and an owned-source manifest;
strict mode rebuilds and rejects script, golden or source drift. No shared
Cargo/module/ledger/glossary file is pinned. Private static types and CVH content
remain in memory or disposable ignored scratch; only counts/hashes are retained.
A missing private corpus is explicitly reported as incomplete.

Public cases cover edge/face/corner, grazing, deep/shallow/coincident overlap,
zero dt, absent hulls, point/sphere/ellipse, signed zero, signaling/payload NaNs,
scale extremes, rotated frames, and direct/sparse/unique cache paths. Independent
simplex inputs cover all dimensions, region priorities and degeneracy. Compiled
mutants reassociate the actual dot sum and reverse actual CVH sub-shape traversal;
first-divergence diagnostics identify step, candidate pair, field and ULP (not
applicable to integer sub-shape fields).

The live input reuses all 1,200 clocks/controls from H36's sanitized recording
fixture, driving both real stage engines and H37 formation. Native zero-length
synthetic hulls are preserved; an explicitly labeled radius-32 sphere probe
reuses the same poses. This proves narrowphase over those live-sourced
candidates, not private world playback or H39 contact resolution.

The Linux/glibc external allocator meter brackets Release solver work and has a
4,096-byte positive control. Unsafe allocator forwarding is isolated in the
allocation test executable; the production library remains `forbid(unsafe_code)`.
Performance is report only: uncached kernel cost excludes candidate generation;
full detection includes bounds/broadphase/cache and sorted hit delivery in both
languages, plus retained per-candidate Rust results. Rust sorting is benchmark
adapter code; H39 owns the production queue. Complete ordered-hit digests must
match outside the measured window.
