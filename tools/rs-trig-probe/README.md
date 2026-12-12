# rs-trig-probe — RS-F12 eject-direction differential probe

Records the bit pattern of **every intermediate** of the EJECT direction
computation on both sides of the port and reports the first intermediate that
differs, with per-intermediate mismatch counts.

## Arms

- **C# (oracle)**: `Program.cs` uses the production vector type itself
  (`Allegiance.Core.Collision.Vector3`, the repo's single vector type and the
  port of native `Vector` in native `zlib/vector.h`) and the production lines:
  - `Server.cs:1591-1597` — `RandomDirection()` (native `zlib/vector.cpp:37-49`):
    `sinPitch = (float)(NextDouble()*2-1)`, `cosPitch = MathF.Sqrt(1f - sinPitch²)`,
    `yaw = (float)(NextDouble()*2π)`, `(cos(yaw)·cosPitch, sin(yaw)·cosPitch, sinPitch)`.
  - `Server.Combat.cs:2721-2736` — the eject blend/normalise:
    `dp = look - p1`, `length2 = dp.LengthSquared()`, `fNew = f + dp·(8f/√length2)`,
    `l2 = fNew.LengthSquared()`, `f = fNew / MathF.Sqrt(l2)`, `v -= f·100f`.
- **Rust**: `rust/main.rs` is the line-for-line transcription of
  `rules/loss.rs::server_random_direction` and `rules/loss.rs::eject_survivor`
  with two shapes: `fixed` (post-fix: `1.0f32 / sqrt(l2)` then a component
  multiply, the `Vector::operator/` behaviour) and `old` (pre-fix: `nx / sq`).
  The production end-to-end equivalence of the transcription is proven by the
  `ejectloot` golden in `tools/rs-loss-oracle` (the real engine's EJECT bytes
  compared against the production C# server).

The intermediate record (28 LE `u32` fields per case, in this order):
`sinPitch cosPitch yaw cosYaw sinYaw fx fy fz dpx dpy dpz length2 scale fNewx
fNewy fNewz l2 sq inv fpx fpy fpz fwdx fwdy fwdz vpx vpy vpz`.

## Usage

```sh
python3 tools/rs-trig-probe/compare.py build       # build both arms
python3 tools/rs-trig-probe/compare.py recorded    # the RS-F10 failing draw pair
python3 tools/rs-trig-probe/compare.py rng         # 10^6 RNG-derived cases
python3 tools/rs-trig-probe/compare.py sincos      # exhaustive sin/cos domain
python3 tools/rs-trig-probe/compare.py all
```

`compare.py` builds the Rust arm into `.scratch/rs-f12/rust-target` (the ignored
worktree scratch dir), so no build artifacts land in the tree.

Raw modes:

```sh
dotnet tools/rs-trig-probe/bin/Release/net10.0/rs-trig-probe.dll gen 12052026 1000000 cases.txt mix
dotnet …/rs-trig-probe.dll cases cases.txt out.bin            # binary records
dotnet …/rs-trig-probe.dll cases cases.txt out.txt text       # text records
tools/rs-trig-probe/rust/target/release/rs-trig-probe-rust cases cases.txt out.bin binary old
dotnet …/rs-trig-probe.dll sincos chunks.txt
dotnet …/rs-trig-probe.dll sincos-dump <chunk> chunk.bin
```

`gen` derives consecutive `System.Random(seed)` `NextDouble` pairs — one
sample per `_rand` draw, exactly the loot-roll/eject stream — and pairs each
with a geometry from its table (`mix`) or the RS-F10 tape geometry (`tape`).
`skip` consumes samples before the first case, so a case can sit at an arbitrary
stream position (`skip 3` = three loot rolls, then the eject pair).

`sincos` hashes the `MathF.Sin`/`MathF.Cos` (C#) and `f32::sin`/`f32::cos`
(Rust) bits over every f32 bit pattern in `[0x00000000, 0x40c90fdc]` — every f32
below 2π plus the first f32 above it, which is the widest a
`(double · 2π) as f32` yaw draw can round to — in 2²⁰-input chunks (FNV-1a 64).

## Result (RS-F12)

- recorded pair (draws 3,4; `server_seed` 12052026): C# forward.x `0xbf7f24ca`,
  pre-fix Rust `0xbf7f24c9` — the RS-F10 signature.
- 1,000,000 RNG-derived cases: C# vs post-fix = **0** mismatches; C# vs pre-fix =
  fpx 239041 / fpy 207161 / fpz 217235 (velocity x/y/z 173433/156565/141051).
- 1,086,918,621 yaw inputs × (sin, cos): **0** mismatching chunks.

Receipt: `docs/reports/RS_F12_EJECT_TRIG_PARITY.md`.
