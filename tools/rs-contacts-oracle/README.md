# RS-H39 contact oracle

`collision::contacts` consumes immutable H20/H38 hull support and H37 colliders
in original registration order (models, rocks, stations). Body identities must
be stable unique caller handles, not reusable wire IDs. `Mode::Legacy` runs at
the post-model-update boundary; `Mode::Native` includes deferred integration.
`resolve_legacy_pass` accepts each original H37 pass formation separately.
Caller-supplied live/eligibility and per-contact exclusions preserve H37
formation and the later docking, rescue, builder and transit owners. The
synchronous `Sink` emits contact, separation, debounce, collision, damage-request
and resolved events; H41 applies damage and returns whether either hit killed.
Damage callbacks can change body membership/geometry. There is no production
backend, service, operator setting, dependency or C# production seam.

```sh
python3 tools/rs-contacts-oracle/check.py --write --negative-controls
python3 tools/rs-contacts-oracle/check.py --negative-controls
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked \
  --test contacts --test contacts_alloc
python3 tools/rs-contacts-oracle/bench.py
python3 tools/rs-contacts-oracle/verify.py rust
python3 tools/rs-contacts-oracle/verify.py managed
python3 tools/rs-contacts-oracle/verify.py oracles
python3 tools/rs-contacts-oracle/verify.py fast
```

The checker owns `/tmp/allegiance-test-tiers.lock`; never wrap it in flock.
`--write` refreshes scripts/goldens and owned source hashes; strict mode rebuilds
and rejects any drift. Shared Cargo, module registries, ledgers, glossary and
other lanes' sources are not manifest pins. C# production source hashes are
observations in the receipt. All bytes are public synthetic inputs or sanitized
H36 clocks/controls. Private world data, identifiers and geometry are excluded.

The C# executable calls original private Sector resolver methods through the
existing friend assembly and reflection. Scratch Core adds observation callbacks
only, preserving all original arithmetic, branches, detection, queue loops,
RNG and damage calls. A separate executable links pristine production Core.
Its existing CollisionResolved/Site callbacks and every final position/velocity
must match the instrumented executable. Direct separation output also matches
pristine Core. No C# solver arithmetic is reimplemented in the proof adapter.
All scalar outputs are raw IEEE words, with no tolerance or NaN canonicalization.

Live scripts reuse all 1,200 H36 combat clocks/controls. Literal zero-length
synthetic hulls and a separately labeled radius-32 *resolved world* both run.
A third labeled world injects one synthetic rock and one synthetic station to
force actual bounce responses, with nonzero synthetic hull HP and a valid side
so original damage/dock gates are meaningful. Literal H36 hulls remain intact
in the other variants; recorded clocks/controls remain unchanged in every run.
H35 motion, H36 stages, H37 formation, H38 detection and H39 resolution chain
on both sides. The Rust proof adapter replaces H36's old placeholder final
movement at its immediate next synchronous hook with H39's exact final state;
there are no intervening modeled effects. No fixed interface is edited. This
is live-sourced synthetic-world evidence, not authoritative private-world replay.

Body debounce is velocity projection (`v·n >= 0`, or relative projection for
two ships), not an elapsed-time cooldown. Tests bracket both sides of zero,
including subnormal inputs. The mine explosion half-second throttle belongs to
H42, as do mine and ordnance dispatch bodies; docking/rescue and warp belong to
H43/H44. The queue exposes synchronous dispatch hooks for these owners.

The implementation evaluates the **26** literal native fixed directions (the
C# comments call them 27), plus the center-line seed. It uses the public H38
immutable support accessor and no copied per-tick geometry. Cold capacity growth
may allocate; warmed queue/broadphase/version/handled buffers retain capacity.
Unsafe allocator forwarding exists only in the isolated test executable; the
production library remains `#![forbid(unsafe_code)]`.
