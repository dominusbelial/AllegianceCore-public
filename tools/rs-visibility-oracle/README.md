# RS-H50 visibility oracle — C#/Rust differential for visibility and discovery

Independent proof that the Rust `visibility` module reproduces the C# cross-side
visibility slice bit-for-bit: per-side and allied visibility, scanner range and
target/side signature math, asteroid occlusion, the predictable seen-before latch,
the last-spotter record, aleph-pair discovery, the P324 cadence and the P1103
discovery latch.

- `Program.cs` — C# driver. Links the **unchanged** production Core and calls the
  real `Sector.ResolveCrossSideVisibility` (the private sweep, reflection only),
  builds production `Ship`/`Station`/`Probe`/`Mine`/`Treasure`/`ResolvedWarp`/
  `Asteroid` models through their public placement seams, and compiles the
  unchanged `src/Allegiance.Server/DiscoveryLatch.cs` into the oracle (read-only
  source, never edited). The only mirrored lines are the `Sector.Update` cadence
  byte (`pass % 10`) and the cross-side discovery sweep's per-(recipient, kind,
  id) latch feed, both one-liners cited in the report.
- `driver.rs`/`main.rs` — the Rust driver (built as the `visibility_oracle`
  example). Mirrors Program.cs field for field: same script, same object
  enumeration order (models → stations → warps → asteroids), same cadence byte,
  same latch feed, same canonical trace.
- `corpus.py` — deterministic raw-bit scripts: `smoke`, `scripted` (the brief's
  case list: cloak at the range edge, warp out/in, destroyed-ID reuse in the same
  and the next tick, ally sharing on/off, a side losing its last scanner,
  discovery cadence boundaries, occlusion, every static kind), `latch_control`
  (the negative-control tape) and `live` (the public RS-H36 1,200-tick
  clock/control fixture re-targeted onto its three models plus a static net;
  no world data of its own), plus `bench(per_side)`.
- `check.py` — strict golden comparison (`--write` once, then strict),
  `--negative-controls` compiling the mutants below in disposable crates,
  `--core PATH` for the private hull/station class sweep (counts and hashes only)
  and `--bench`. Pins only RS-H50-owned files.
- `mutants.py` — two compiled negative controls: `skipped-occlusion` (the
  line-of-sight predicate removed) and `early-latch-clear` (the predictable
  seen-before latch dropped). Both must be caught and named with the tick, the
  viewer side, the object and the field.

Trace rows (LF, floats as 8-hex IEEE bits, no tolerance anywhere):

```
step|N|mode|outcome
obj|N|objectIndex|kind|objectId|side|predictable
vis|N|objectIndex|viewerSide|seen|currentEye|spotterType|spotterId
disc|N|viewerSide|kind|objectId|fresh|latchCount
warpdisc|N|viewerSide|revision
```

Usage:

```
python3 tools/rs-visibility-oracle/check.py --write          # once, with fixtures
python3 tools/rs-visibility-oracle/check.py                  # strict
python3 tools/rs-visibility-oracle/check.py --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc" --bench
```
