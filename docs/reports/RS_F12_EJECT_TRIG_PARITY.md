# RS-F12 — eject direction 1-ULP mismatch after a loot roll (root cause + fix)

- Repo: `AllegianceCore` worktree `wt-rs-f12`, branch `hermes/rs-f12`.
- Base: `base/rs-f12` = `bd597ed39` — "Merge RS-F10: mission-sized H51 loss engine and panic-safe death host".
- Started (UTC): `2026-12-12T18:47:46Z`; ended (UTC): `2026-12-12T20:22:02Z` (1 h 34 min of the 4 h cap).
- Time cap 4 h. No commits, pushes or stashes; the changes are in the working tree.

## Brief items

| Item | Status | Actual run evidence |
| --- | --- | --- |
| 1. Root cause by measurement (differential probe of every intermediate on both sides, recorded failing case first, ≥10⁶ RNG-derived inputs, first differing intermediate + per-intermediate counts, versions) | done | `tools/rs-trig-probe` (C# arm uses the production `Allegiance.Core.Collision.Vector3` ops; Rust arm is the line-for-line `loss.rs` transcription with `fixed`/`old` shapes). Recorded RS-F10 pair (draws 3,4): first differing intermediate = the normalised forward **x** (`fpx`), C# `bf7f24ca` vs pre-fix Rust `bf7f24c9`; every input-side intermediate identical. 1,000,000 RNG-derived cases: C# vs pre-fix fpx 239041 / fpy 207161 / fpz 217235 (velocity 173433/156565/141051); C# vs post-fix **0**; first pre-fix divergence fpy at case 2. Exhaustive `MathF.Sin/Cos` vs `f32::sin/cos` over 1,086,918,621 yaw inputs (1037 chunks): **0** mismatches. Versions in §1.4. |
| 2. Fix at the first differing operation, Rust only (`loss.rs` `server_random_direction`/`random_direction` + `sim/dock.rs` eject) | done | `src/Allegiance.Server.Rust/src/rules/loss.rs:1703-1717` (`eject_survivor`): `nx / sq` → `1.0f32 / l2.sqrt()` then component multiply, citing native `zlib/vector.h:158-162` and `src/Allegiance.Core/Collision/Vector3.cs:27,44-48`. `server_random_direction`/`random_direction` needed **no** change (bit-identical: exhaustive trig + the tapes' mission draws). `sim/dock.rs::eject` needed **no** change: it normalises through `sim::motion::Vector` `Div` (`src/Allegiance.Server.Rust/src/sim/motion/vector.rs:100-105`), which is already the reciprocal. No new dependency, no `mathf` module, `#![forbid(unsafe_code)]` untouched. |
| 3. Audit of the wire/sim-visible `sin`/`cos`/`sqrt`/normalise sites (Rust ↔ C#, root cause applies?, oracle coverage) | done | §3: all **38** `sin`/`cos` sites listed, plus the 20 vector-normalise/scalar-divide sites that mirror a C# `Vector3`/`MathF` computation; fix applied only to the two scoped owners. One real follow-up of the same class found: `src/Allegiance.Server.Rust/src/wire/extensions.rs` `normalize3` (line 1631-1632) divides per component while C# `Vector3.Normalize` multiplies by the reciprocal. |
| 4. Acceptance tape `ejectloot` (eject after a loot roll at the RS-F10 position + ≥2 probe-found edge positions), byte-identical to production C#, compiled negative control, old goldens untouched | done | `tools/rs-loss-oracle/corpus.py` `ejectloot()`; four ejects at `_rand` sample pairs (3,4) = RS-F10, (36,37) = probe case 18 (fpx), (72,73) = case 36 (fpy), (176,177) = case 88 (fpx/fpz). `check.py --write` then strict: `ejectloot` sha256 `393afd2bd44448923b14bad1a0bc3b3feb37fa3db112848af67fcb7d2367dcc9`; all 7 pre-existing goldens' sha unchanged; `git status tools/rs-loss-oracle/goldens/` = `M manifest.json` + new `ejectloot.trace.gz`. Compiled mutant `eject-normalise-divided` caught at step 1, `packet[conn 700]` (EJECT forward), expected `…ca247fbf…`, actual `…c9247fbf…`. |
| 5. Ledger rows + glossary bullet | done | §5: `changes.csv` two rows, owner `RS-F12`, commit `PENDING`, 11 fields validated with Python `csv`, LF only; `GLOSSARY.md` additive bullet "Eject-direction bit parity (RS-F12)"; `tools/check-glossary-links.py` OK. |

## 1. Root cause by measurement

### 1.1 The probe

`tools/rs-trig-probe` has two arms that record the bit pattern of every intermediate of the eject direction
computation, in a fixed 28-field order:

`sinPitch cosPitch yaw cosYaw sinYaw fx fy fz dpx dpy dpz length2 scale fNewx fNewy fNewz l2 sq inv fpx fpy
fpz fwdx fwdy fwdz vpx vpy vpz`

- **C# (oracle)** — `tools/rs-trig-probe/Program.cs` references `src/Allegiance.Core/Allegiance.Core.csproj`
  and performs the production lines with the **production vector type** (see §1.4 — it is not
  `System.Numerics.Vector3`):
  - `Server.cs:1591-1597` (`RandomDirection`, native `zlib/vector.cpp:37-49`):
    `sinPitch = (float)(NextDouble()*2-1)`, `cosPitch = MathF.Sqrt(1f - sinPitch²)`,
    `yaw = (float)(NextDouble()*2π)`, `f = (cos(yaw)·cosPitch, sin(yaw)·cosPitch, sinPitch)`.
  - `Server.Combat.cs:2721-2736` (the eject blend, called from `Server.Combat.cs:2695`):
    `dp = vectorLook - p1; length2 = dp.LengthSquared(); orientationForward = dp;
    fNew = f + dp·(8f/√length2); l2 = fNew.LengthSquared(); if (l2 > 0.01f) f = fNew / MathF.Sqrt(l2); v -= f·100f`.
- **Rust** — `tools/rs-trig-probe/rust/main.rs`, line-for-line transcription of
  `rules/loss.rs::server_random_direction` (1169-1178) and `rules/loss.rs::eject_survivor` (1656-1720), with
  the pre-fix shape (`old`: `nx / sq`) and the post-fix shape (`fixed`: `1/sqrt(l2)` then multiply).
  The transcription's equivalence with the production engine is proven end-to-end by the `ejectloot` golden
  (§4) and by the new in-crate unit test (§2).

`compare.py` drives both arms and reports the first differing intermediate plus per-intermediate counts.

### 1.2 The recorded failing case, reproduced first

The RS-F10 failing case is the first eject of the `scale50` tape **with ship 10050's loot loadout restored**
(`tools/rs-loss-oracle` replayed it at `seed 12052026`, victim `10050`): three loot rolls (`Next(5)` per part,
ammo, fuel → 3 samples) and then the eject's two `NextDouble`s (samples 3,4).

Two replays through the real engines, **before the fix**:

1. the `scale50` tape with ship 10050's loadout restored (`.scratch/rs-f12/repro.py`) — `DIFFER` at step 1,
   the EJECT packet's `…be54c742…ca247fbf…` (C#) vs `…bd54c742…c9247fbf…` (Rust);
2. the `ejectloot` tape (`corpus.ejectloot()`, `.scratch/rs-f12/ejectloot-repro.py`) — `DIFFER` at steps 1-4,
   step 1 being that same case:

```
 cs step|1|msg|700|30004d008c2300…be54c742…ca247fbf…
 rs step|1|msg|700|30004d008c2300…bd54c742…c9247fbf…
```

i.e. `forward.x 0xbf7f24ca` (C#) vs `0xbf7f24c9` (Rust) and `velocity.x 0x42c754be` vs `0x42c754bd` —
exactly the RS-F10 observation, at the same seed and victim.

The probe on the same draw pair (`compare.py recorded`, `skip=3`, tape geometry `p1=(100,0,0)`,
look = killer at the origin, velocity 0):

```
recorded draw pair 3 C# f = bf7f24ca 3d7d2caa bd5afb3c v = 42c754be c0c5cae5 40ab1447 inv = 3e0de555
recorded fixed: {} first null
recorded old  : {"fpx": 1, "vpx": 1} first {"case": 0, "field": "fpx", "expected": "bf7f24ca", "actual": "bf7f24c9"}
```

### 1.3 First differing intermediate, per-intermediate record

| intermediate | C# (production `Vector3`) | Rust post-fix | Rust pre-fix |
| --- | --- | --- | --- |
| sinPitch | `bec5895e` | `bec5895e` | `bec5895e` |
| cosPitch | `3f6c2dfd` | `3f6c2dfd` | `3f6c2dfd` |
| yaw | `3f012ff0` | `3f012ff0` | `3f012ff0` |
| cosYaw | `3f6016eb` | `3f6016eb` | `3f6016eb` |
| sinYaw | `3ef78c0c` | `3ef78c0c` | `3ef78c0c` |
| fx | `3f4ebd62` | `3f4ebd62` | `3f4ebd62` |
| fy | `3ee46193` | `3ee46193` | `3ee46193` |
| fz | `bec5895e` | `bec5895e` | `bec5895e` |
| dpx | `c2c80000` | `c2c80000` | `c2c80000` |
| dpy | `00000000` | `00000000` | `00000000` |
| dpz | `00000000` | `00000000` | `00000000` |
| length2 | `461c4000` | `461c4000` | `461c4000` |
| scale (8/√length2) | `3da3d70a` | `3da3d70a` | `3da3d70a` |
| fNewx | `c0e62854` | `c0e62854` | `c0e62854` |
| fNewy | `3ee46193` | `3ee46193` | `3ee46193` |
| fNewz | `bec5895e` | `bec5895e` | `bec5895e` |
| l2 | `425050a8` | `425050a8` | `425050a8` |
| sq (√l2) | `40e6ee13` | `40e6ee13` | `40e6ee13` |
| inv (1/sq) | `3e0de555` | `3e0de555` | `3e0de555` |
| **fpx** | **`bf7f24ca`** | **`bf7f24ca`** | **`bf7f24c9`** |
| fpy | `3d7d2caa` | `3d7d2caa` | `3d7d2caa` |
| fpz | `bd5afb3c` | `bd5afb3c` | `bd5afb3c` |
| fwdx/fwdy/fwdz | `c2c80000/00000000/00000000` | same | same |
| **vpx** | **`42c754be`** | **`42c754be`** | **`42c754bd`** |
| vpy/vpz | `c0c5cae5/40ab1447` | same | same |

**The first intermediate that differs is the normalised forward (`fpx`), and only at the normalise step.**
Every value up to and including `sq` — the trig outputs, the raw direction, dp, length², the blend scale, the
blended vector and its length² — is bit-identical. The two sides differ in what they do with `sq`: the C#
`Vector3` divides by the reciprocal (`fNew.x * (1/sq)`), the Rust code divided (`fNew.x / sq`).

The exact functions:

- C#: `Server.RandomDirection` (`Server.cs:1591-1597`) and the eject math in `Server.Combat.cs:2721-2736`;
  the arithmetic type is `Allegiance.Core.Collision.Vector3` (`src/Allegiance.Core/Collision/Vector3.cs`),
  its `operator /(Vector3, float)` at lines 44-48 computes `float divisor = 1f / s;` then multiplies —
  the direct port of native `Vector::operator/(const Vector&, float)` (`zlib/vector.h:158-162`).
- Rust: `rules::loss::server_random_direction` (`src/Allegiance.Server.Rust/src/rules/loss.rs:1169-1178`) and
  `rules::loss::eject_survivor` (`…/loss.rs:1656-1720`, the normalise at 1703-1713 before the fix).
  The trig calls are `f32::sin`/`f32::cos` (Rust std → libm `sinf`/`cosf`).

### 1.4 Ruled-out candidates (measured, not assumed)

- **`MathF.Sin`/`MathF.Cos` vs `f32::sin`/`f32::cos`** — RS-F10's hypothesis. Measured exhaustively over
  every f32 bit pattern in the reachable yaw domain `[0x00000000, 0x40c90fdc]` (all f32 < 2π plus the first
  f32 above it, which a double draw just below 2π rounds to): **1,086,918,621 inputs, 1037 chunks of 2²⁰,
  0 mismatching chunks** (`compare.py sincos`; C# 1.1 s on 16 threads, Rust 4.1 s). `.NET MathF.Sin/Cos` on
  this runtime and Rust's libm calls agree bit-for-bit everywhere. No `sim::mathf` module is needed, and the
  "host libm version" question does not arise: the C# result is *not* where the divergence is.
- **`LengthSquared()` summation order** — the production type is a scalar triple,
  `X*X + Y*Y + Z*Z` (`Vector3.cs:18`), identical in shape to the Rust scalar form. As a belt-and-braces
  check of the SIMD concern, `System.Numerics.Vector3.LengthSquared()` vs left-to-right scalar was
  0/1,000,000 on random vectors (±100).
- **FMA contraction** — none observed at any intermediate of the recorded case; the pre-fix bridge from
  `fNew` to `f'` differs by exactly one ULP, the reciprocal-vs-division signature.
- **f64→f32 cast order** — `sinPitch`/`yaw` and the `random_direction` f64 construction are bit-identical.
- **`System.Numerics.Vector3`** (the brief's premise) — the production eject does **not** use it. The repo's
  single vector type is `Allegiance.Core.Collision.Vector3` (scalar `float` triple mirroring native
  `Vector`). With `System.Numerics.Vector3`, `operator /` is a true divide and the probe reproduces the Rust
  bits instead of the server's — the difference between the two vector types is what RS-F10 attributed to
  `sinf`. This is the measurement that names the culprit.
- **Runtime/library versions** (`dotnet --info`, `ldd --version`, `rustc -Vv`):
  .NET SDK `10.0.404`, runtime host `10.0.15`, OS Debian 13, RID `linux-x64`; glibc (`ldd`) `Debian GLIBC 2.41-12+deb13u4`;
  Rust `rustc 1.95.0 (59807616e 2026-04-14)`, `LLVM 22.1.2`, host/target `x86_64-unknown-linux-gnu`;
  cargo 1.95.0.

### 1.5 10⁶ RNG-derived inputs from the real draw sequence

`compare.py rng --count 1000000`: consecutive `System.Random(12052026)` `NextDouble` pairs (one sample per
`_rand` draw, exactly the loot-roll/eject stream) paired with a cycling geometry table (tape geometry, near/far
dp, `length2 < 1`, the exact `length2 = 1` boundary, a no-look case).

```
rng C# vs fixed: cases=1000000 mismatches={} first=null
rng C# vs old:   cases=1000000 mismatches={"fpx":239041,"fpy":207161,"fpz":217235,
                 "vpx":173433,"vpy":156565,"vpz":141051}
                 first={"case":2,"field":"fpy","expected":"bebe9ae9","actual":"bebe9aea"}
rng fixed vs old: identical counts (the fix is the only change)
```

So the pre-fix code diverged from the C# server on roughly a fifth of all draws per component, and the
post-fix shape matches C# on all 10⁶ (≈10⁶ distinct direction computations, 2×10⁶ `_rand` samples).

## 2. Fix

One operation, Rust only, in `rules::loss::eject_survivor`:

```rust
// before
let sq = l2.sqrt();
f = (nx / sq, ny / sq, nz / sq);
// after (src/Allegiance.Server.Rust/src/rules/loss.rs:1703-1717)
let inv_norm = 1.0f32 / l2.sqrt();
f = (nx * inv_norm, ny * inv_norm, nz * inv_norm);
```

The .NET behaviour matched: `Allegiance.Core.Collision.Vector3.operator /(Vector3, float)`
(`src/Allegiance.Core/Collision/Vector3.cs:44-48`) — `float divisor = 1f / s;` then a per-component multiply —
which is itself the port of native `Vector::operator/(const Vector&, float)`
(`zlib/vector.h:158-162`, the corpus copy of the native source), so `fNew / MathF.Sqrt(l2)` in `Server.Combat.cs:2730`
evaluates to `fNew · (1/√l2)` in f32.

No change was needed at the other two scoped owners, and this was *checked*, not assumed:

- `rules::loss::server_random_direction` — same trig as `Server.cs:1591-1597`; the exhaustive trig comparison
  is clean (§1.4), so its two trig outputs already reproduce the C# bits.
- `rules::loss::random_direction` — the mission-RNG treasure direction (`Ship.cs:4755-4764`): f64
  `Math.Cos/Sin` both sides, then a cast; bit-identical (and the `parts`/scale goldens' mission-draw rows
  are unchanged).
- `sim::dock::eject` (`src/Allegiance.Server.Rust/src/sim/dock.rs:994-1011`) — normalises with
  `new / l2.sqrt()` on the `sim::motion::Vector` type whose `Div` impl is
  `let reciprocal = 1.0 / s; self * reciprocal` (`src/Allegiance.Server.Rust/src/sim/motion/vector.rs:100-105`),
  i.e. already the native/.NET reciprocal; `rs-dock-oracle`'s `eject` cases compare the decoded EJECT forward.

The rule this fixes is already registered: `docs/parity/rs-h51-loss.csv` row 3 ("A dying non-lifepod ship
ejects a survivor … the in-space eject draw is the server `_rand` RandomDirection",
`FedSrv/FedSrv.CPP:11918-12022`), verified by `tools/rs-loss-oracle/check.py` — the `ejectloot` golden now
also covers the direction arithmetic.

Constraints: no new dependency (`Cargo.toml` untouched), `#![forbid(unsafe_code)]` unchanged, no new module.

**Test for the new code** (in-crate, `rules::loss::tests`): `eject_direction_reproduces_the_vector_reciprocal`
builds the tape world in memory (`server_seed` 12052026, one part + ammo + fuel), kills ship 9100 at
`p1=(100,0,0)` with the killer at the origin, asserts the three loot draws + two eject draws
(`server_draws == 3`, `server_double_draws == 2`) and the whole EJECT packet — position, velocity, forward —
against the production C# bits (`bf7f24ca/3d7d2caa/bd5afb3c`, `42c754be/c0c5cae5/40ab1447`). It fails on the
pre-fix division (0xbf7f24c9) and passes 3× alone (§Verification).

## 3. Audit — every wire/sim-visible `sin`/`cos`/`sqrt`/normalise site

Scope of the listing: all **38** Rust `sin`/`cos` call sites in the crate (grep `\.sin()|\.cos()` on
`src/`), plus the 20 vector-normalise / scalar-divide sites that mirror a C# `Vector3`/`MathF` computation
(`/ sqrt` denominators and `Vector` divisions). "Root cause?" = does item 1's reciprocal-vs-division defect
apply to the site. Pure quadratic-formula `sqrt`s, distance/`Length()` calls without a following divide, and
client-rendering math are outside the "reaches the wire or sim state" filter (noted where relevant).

| # | Rust site | C# counterpart (native) | Reaches | Root cause? | Covered by |
| --- | --- | --- | --- | --- | --- |
| 1 | `rules/loss.rs:1175` `server_random_direction` | `Server.cs:1591-1597` (`vector.cpp:37-49`) | EJECT forward (wire) | no — trig identical (exhaustive) | `rs-loss-oracle` `ejectloot`/`scale50`/`scale100` |
| 2 | `rules/loss.rs:1187` `random_direction` | `Core/Sim/Ship.cs:4755-4764` | dropped-treasure direction (sim/wire) | no — f64 trig, no divide | `rs-loss-oracle` `parts`/`scale50` (mission draws) |
| 3 | `rules/showcase/map.rs:135` | `Server.Showcase.cs:119` | showcase map (UI feed) | no | `rs-showcase-oracle` |
| 4 | `rules/showcase/map.rs:136` | `Server.Showcase.cs:120` | showcase map (UI feed) | no | `rs-showcase-oracle` |
| 5 | `sim/orders/legacy.rs:169` | `DockApproach.cs:344,378` | legacy dock control (sim) | no — `cos(π/8)` constant | `rs-dock-oracle` `approach` |
| 6 | `sim/fire/weapon.rs:152` | `Weapon.cs:317` | projectile forward (wire) | no | `rs-fire-oracle` |
| 7 | `sim/fire/weapon.rs:153` | `Weapon.cs:318` | projectile forward (wire) | no | `rs-fire-oracle` |
| 8 | `sim/transit/exit.rs:73` `direction` | `Server.Docking.cs:1633` → `Server.cs:1591-1597` | transit exit velocity/pose (wire) | no — trig identical; `Vector` div is reciprocal | `rs-transit-oracle` |
| 9 | `sim/treasure.rs:547` `generate` | `Core/Model/Mission.Treasure.cs:59-62` | treasure position (sim/wire) | no | `rs-treasure-oracle` |
| 10 | `sim/treasure.rs:548` `generate` | `Mission.Treasure.cs:62` | treasure position (sim/wire) | no | `rs-treasure-oracle` |
| 11 | `sim/treasure.rs:1208` `random_direction` | `Core/Sim/Ship.cs:4755-4764` | treasure direction (sim/wire) | no — f64 trig | `rs-treasure-oracle` |
| 12 | `sim/motion/vector.rs:139` `Orientation::yaw` | `Orientation.cs:226` | ship pose (wire SHIP_UPDATE) | no | `rs-motion-oracle`, `rs-pose-oracle` |
| 13 | `sim/motion/vector.rs:140` | `Orientation.cs:227` | ship pose (wire) | no | same |
| 14 | `sim/motion/vector.rs:156` `Orientation::pitch` | `Orientation.cs:238` | ship pose (wire) | no | same |
| 15 | `sim/motion/vector.rs:157` | `Orientation.cs:239` | ship pose (wire) | no | same |
| 16 | `sim/motion/vector.rs:173` `Orientation::roll` | `Orientation.cs:269` | ship pose (wire) | no | same |
| 17 | `sim/motion/vector.rs:174` | `Orientation.cs:270` | ship pose (wire) | no | same |
| 18 | `sim/dock.rs:997` `eject` | `Server.Combat.cs:2695,2721-2736` | EJECT forward (wire) | **no — `Vector::Div` is already reciprocal** | `rs-dock-oracle` `eject` |
| 19 | `sim/dock.rs:1696` `launch_pose` | `Core/Sim/Station.cs:112-113` | launch pose/velocity (wire) | no | `rs-dock-oracle` `carrier-launch` |
| 20 | `sim/dock/approach.rs:184` | `DockApproach.cs:344` | dock control (sim) | no — constant | `rs-dock-oracle` `approach` |
| 21 | `sim/dock/approach.rs:219` | `DockApproach.cs:378` | dock control (sim) | no — constant | `rs-dock-oracle` `approach` |
| 22 | `sim/expendable/probe.rs:55` | `Core/Sim/Probe.cs:75-76` | probe pose (wire) | no | `rs-expendable-oracle` |
| 23 | `sim/expendable/probe.rs:294` | `Probe.cs:544` | probe fire direction (wire) | no | `rs-expendable-oracle` |
| 24 | `sim/expendable/probe.rs:295` | `Probe.cs:545` | probe fire direction (wire) | no | `rs-expendable-oracle` |
| 25 | `sim/expendable/math.rs:72` `turn_to` | `Orientation.cs:377` | expendable turn clamp (sim) | no — scalar trig | `rs-expendable-oracle` |
| 26 | `sim/expendable/math.rs:73` | `Orientation.cs:377` | expendable turn clamp (sim) | no | `rs-expendable-oracle` |
| 27 | `sim/expendable/mine.rs:184` `random_position` | `Core/Model/Sector.cs:4045-4048` | mine hit offset (sim/wire) | no — scalar trig, no divide | `rs-expendable-oracle` |
| 28 | `collision/contacts/separate.rs:66` | `Core/Collision/Separate.cs:246-251` | contact separation (sim) | no — trig only | `rs-contacts-oracle` |
| 29 | `data/population/treasures.rs:237` | `Mission.Treasure.cs:59-62` | boot world treasures (sim) | no | `population` test target |
| 30 | `data/population/treasures.rs:238` | `Mission.Treasure.cs:62` | boot world treasures (sim) | no | `population` test target |
| 31 | `data/topology.rs:441` | `MapGen/MissionMapGenerator.cs:1443-1445` | generated map (sim) | no — component divides both sides | `population`/`topology` test targets |
| 32 | `data/topology.rs:442` | `MissionMapGenerator.cs:1443-1445` | generated map (sim) | no | same |
| 33 | `data/topology.rs:446` | `MissionMapGenerator.cs:379-381` | map screen coords (sim) | no | same |
| 34 | `data/topology.rs:447` | `MissionMapGenerator.cs:379-381` | map screen coords (sim) | no | same |
| 35 | `data/topology.rs:504` | `MissionMapGenerator.cs:1071-1073` | warp placement (sim) | no | same |
| 36 | `data/topology.rs:505` | `MissionMapGenerator.cs:1071-1073` | warp placement (sim) | no | same |
| 37 | `data/population.rs:43` `direction` | `MissionMapGenerator.cs:1443-1445` | generated ships (sim) | no | `population` test target |
| 38 | `data/population.rs:464` | `MissionMapGenerator.cs:1333-1335` | team station ring (sim) | no | `population` test target |
| 39 | `rules/loss.rs:1700` (scalar `8/√length2`) | `Server.Combat.cs:2728` | EJECT blend scale | no — scalar **division** on both sides | `rs-loss-oracle` `ejectloot` |
| 40 | `rules/loss.rs:1714` (**fixed**) | `Server.Combat.cs:2730` + `Vector3.cs:27,44-48` | EJECT forward (wire) | **yes — fixed here** | `ejectloot` + `eject-normalise-divided` mutant + in-crate test |
| 41 | `sim/fire.rs:26` `normalize` | `Vector3.cs:22-28` (`vector.h:97`) | every firing normalise (wire) | no — `Vector::Div` reciprocal | `rs-fire-oracle` |
| 42 | `sim/dock.rs:1004,1007` | `Server.Combat.cs:2728,2730` | EJECT blend/normalise | no — reciprocal via `Div` | `rs-dock-oracle` `eject` |
| 43 | `collision/narrowphase.rs:271` | `Collision/NarrowPhase.cs:253` | contact normal (sim) | no — reciprocal both | `rs-narrowphase-oracle` |
| 44 | `collision/contacts/separate.rs:84` | `Separate.cs:178` (`Normalize`) | separation direction (sim) | no — reciprocal both | `rs-contacts-oracle` |
| 45 | `sim/motion.rs:108,295` | `Core/Sim/Ship.cs:6051` | control rate clamp (sim/wire) | no — `1/√l` both | `rs-motion-oracle` |
| 46 | `sim/motion.rs:179` | `ShipKinematics.cs:197` | engine vector (wire) | no — scalar divide both | `rs-motion-oracle` |
| 47 | `sim/dock/approach.rs:337` | `DockApproach.cs:432-433` | steer yaw/pitch (sim) | no — scalar divide both | `rs-dock-oracle` `approach` |
| 48 | `sim/orders/legacy.rs:96` | `ShipDodgeLaw.cs:62`, `Ship.cs:6098` (520) | dodge goal point (sim) | no — scalar divide both | `rs-flight-oracle` |
| 49 | `sim/dock.rs:1603` | `Core/Model/Sector.cs:1696-1702,1724` (segment closest-point) | probe/pod rescue sweep (sim) | no — scalar divide | `rs-dock-oracle` |
| 50 | `sim/expendable/math.rs:19,252,263` | `Orientation.cs:300`; `VisibilityMath.cs:118,136` | sensor visibility (sim/wire) | no — reciprocal/scalar both | `rs-expendable-oracle` |
| 51 | `sim/expendable/mine.rs:152` | `Sector.TickOrder.cs:289` | mine hit point (sim/wire) | no — scalar divide both | `rs-expendable-oracle` |
| 52 | `server/live/launchers.rs:495` | `Core/Sim/Ship.Equipment.cs:175` | launcher placement (wire) | no — scalar divide both | `rs-process-oracle` live families |
| 53 | `visibility/math.rs:96,110` | `VisibilityMath.cs:118,136` | visibility gates (wire) | no — `1/√` both | `rs-visibility-oracle` |
| 54 | `sim/expendable/math.rs:139` | `MissileIntercept.cs:35` | intercept exponent (sim) | no | `rs-expendable-oracle` |
| 55 | `data/topology.rs:374`, `data/population.rs:69` | `MissionMapGenerator.cs:1462-1465` | map normalise (sim) | no — component divides both | `population`/`topology` |
| 56 | **`wire/extensions.rs:1631-1632` `normalize3`** (used by `read_direction`, 1672) | `Core/Wire/GunfireBatch.cs:215` `new Vector3(...).Normalize()` → `Vector3.cs:27` | **GUNFIRE_BATCH(221) decoded direction (wire → client sim)** | **YES — still divides per component; follow-up owner** | not covered: the `GunfireBatch` extension is port-only wire (RS-H16); no oracle compares this decode bit-for-bit |

**Conclusion.** The defect class is "Vector3 divide by `√l` written as a component division". In this crate
every `Vector`-typed normalise goes through `sim::motion::vector`'s `Div` (reciprocal) and every C# side
mirror that divides components is matched by a component divide in Rust. Two sites were genuine mismatches:
`rules/loss.rs`'s eject (fixed in this task) and `wire/extensions.rs::normalize3` (found here; not in this
task's edit scope — listed for follow-up: RS-H16/RS-F12 follow-up, owner `wire` extension codec; it changes
`GunfireBatch` normal bytes only when the unnormalised input is not exactly unit length). Trig (`MathF` vs
`f32::sin/cos`) is not a divergence source anywhere on this host (exhaustive zero-mismatch proof, §1.4).

## 4. Acceptance tape `ejectloot`

`tools/rs-loss-oracle/corpus.py::ejectloot()` — 4 killers (side 0) and 4 victims (side 1), all in the boot
world's sector, each victim carrying a loot loadout chosen so that the number of loot-roll samples before its
eject puts the eject's two `NextDouble` draws at a probe-derived pair (every loot roll consumes exactly one
`_rand` sample):

| eject | samples consumed before | eject pair | probe case / geometry | pre-fix divergence |
| --- | --- | --- | --- | --- |
| ship 9100 (1 part + ammo + fuel) | 3 loot rolls | 3,4 | RS-F10 recorded case (`p1=(100,0,0)`, look at origin) | forward.x + velocity.x (`ca` vs `c9`) |
| ship 9101 (29 parts + ammo + fuel) | 31 | 36,37 | case 18, geometry 0 | forward.x + velocity.x (`bf7e824b` vs `bf7e824a`) |
| ship 9102 (32 parts + ammo + fuel) | 34 | 72,73 | case 36, geometry 0 | forward.y + velocity.y (`3dcba9e7` vs `3dcba9e8`) |
| ship 9103 (100 parts + ammo + fuel) | 102 | 176,177 | case 88, geometry 7 (`p1=(1000,1000,1000)`, look `(-1000,-999,1000)`, velocity `(300,-200,100)`) | forward.x/.z (`bf286616/3db6b74e` vs `bf286617/3db6b74f`) |

The trace's draw rows confirm the placement (`step|1|draws|2|3|2`, `step|2|draws|14|34|4`,
`step|3|draws|34|68|6`, `step|4|draws|74|170|8`) and the EJECT bytes of the fix match C# for every position.

- Golden: `tools/rs-loss-oracle/goldens/ejectloot.trace.gz`, sha256
  `393afd2bd44448923b14bad1a0bc3b3feb37fa3db112848af67fcb7d2367dcc9`, written only by
  `check.py --write`. The 7 pre-existing goldens keep their RS-F10 sha256 values (`smoke 8a57c05…`,
  `scripted df61be8…`, `live c1343b7…`, `scale50 b8e8871…`, `scale100 cdd7640…`, `bigmap d27d45d…`,
  `parts b2278f0…`); `git status tools/rs-loss-oracle/goldens/` = `M manifest.json` + new
  `ejectloot.trace.gz` (the manifest is the oracle's own source/golden pin and now pins the fixed
  `rules/loss.rs`).
- Compiled negative control (in `tools/rs-loss-oracle/mutants.py`, a disposable crate built from the
  patched-out `loss.rs` source): `eject-normalise-divided` restores `nx / sq`; caught at step 1,
  `packet[conn 700]`, expected `…be54c742…ca247fbf…` / actual `…bd54c742…c9247fbf…`.

## 5. Ledger and glossary

`docs/plans/rust-server/ledger/changes.csv` — two rows from
`python3 tools/rs-oracle/classify_changes.py --from base/rs-f12 --to WORKTREE --audit-clean` (which reports
"no watched path changed (N file(s) outside the watched set)"; the Rust crate is outside the watched set),
reclassified by hand with the required contract detail, `commit = PENDING`, owner (7th field) `RS-F12` on both
rows including the audit row, LF only, validated with Python `csv` (11 fields). See the exact rows in the
diff.

`GLOSSARY.md` — additive bullet **"Eject-direction bit parity (RS-F12)"** after the RS-F10 bullet, naming the
files, the reciprocal rule (`zlib/vector.h:158-162`), the probe, the tape and the `normalize3` follow-up;
`python3 tools/check-glossary-links.py` → OK.

## Verification

All commands run in this worktree; `TMPDIR=/tmp` for every cargo/dotnet test run and the tier lock
`/tmp/allegiance-test-tiers.lock` is taken by the oracles themselves (never flocked here).

| Check | Command | Actual result |
| --- | --- | --- |
| format | `cargo fmt --all --check` (from `src/Allegiance.Server.Rust`) | clean (one formatting fix applied to the new test first) |
| clippy (default) | `cargo clippy --workspace --all-targets --locked -- -D warnings` | `Finished dev profile` — 0 warnings, 0 errors |
| clippy (all features) | `cargo clippy --workspace --all-targets --locked --all-features -- -D warnings` | `Finished dev profile` — 0 warnings, 0 errors |
| tests ×3 | `cargo test --workspace --locked --no-fail-fast` ×3 (`TMPDIR=/tmp`) | run 1: 122 targets / **907 passed / 0 failed / 2 ignored**; run 2: identical; run 3: identical. Logs: `~/allegiance-evidence/RS-F12/test-run-{1,2,3}.log` |
| new test 3× alone | `cargo test --lib rules::loss::tests::eject_direction` ×3 | `1 passed; 0 failed` each run |
| loss oracle | `python3 tools/rs-loss-oracle/check.py --write` then `--no-build --negative-controls` | 8/8 tapes byte-identical: `smoke 8a57c05c…`, `scripted df61be8e…`, `live c1343b7b…`, `scale50 b8e88716…`, `scale100 cdd76406…`, `bigmap d27d45d4…`, `parts b2278f0b…`, **`ejectloot 393afd2b…`**; 4/4 compiled mutants caught: `kill-credit-to-ejected-pod` (step 3, score.kills), `lives-decrement-skipped` (step 4, side.deaths), `sector-order-reversed` (step 5, packet[conn 700]), **`eject-normalise-divided`** (step 1, packet[conn 700]). `git status tools/rs-loss-oracle/goldens/` = `M manifest.json`, `?? ejectloot.trace.gz` |
| process oracle | `python3 tools/rs-process-oracle/check.py` (strict, once; needs the `tools/rs-clients` Debug build from `tools/build-tools.sh`) | `PROCESS_ORACLE_PASS configured=12 configured-policy=6 configured-controls=6 transports=3 separate+mixed+reverse TCP/WS same-seat services/drain clocks=4 briefings=10 provisioning=2 research-transports=3 research-consumers=3 process-controls=4 live-world=75 live-controls=30 launchers=32 launcher-controls=6 session-flight=TCP+WS/130s session-world=16 economy=40 production=20 automation=12 side-change=14 continuation=9 commands=17 travel=4 pickup=13 periodic-world=9 normal-game=TCP+WS+UDP/150s`, plus all four compiled negative controls (`migration-pair`, etc.) |
| coverage audit | `python3 tools/rs-oracle/coverage/check.py` (strict; no `--write`) | `COVERAGE_AUDIT_PASS {"configContracts":354,"console":10,"consumers":13,"declarations":13317,"disposition":{"excluded":1363,"owned":11954},"environmentBindings":41,"files":532,[…],"unowned":0,"unexplainedExclusions":0,"wireDirections":186}` + both Roslyn negative controls caught. No new declaration identity was required: the probe project lives under `tools/` (not scanned) and no production Rust function was added to a wire/codec owner module (no `mathf` module was needed). |
| probe: recorded | `python3 tools/rs-trig-probe/compare.py recorded` | C# f `bf7f24ca 3d7d2caa bd5afb3c`, v `42c754be c0c5cae5 40ab1447`; post-fix `{}`; pre-fix `fpx`/`vpx` 1 mismatch each (`bf7f24ca` vs `bf7f24c9`) |
| probe: 10⁶ inputs | `python3 tools/rs-trig-probe/compare.py rng --count 1000000` | C# vs post-fix 0; C# vs pre-fix fpx 239041, fpy 207161, fpz 217235, vpx 173433, vpy 156565, vpz 141051; first divergence `fpy` case 2 |
| probe: trig domain | `python3 tools/rs-trig-probe/compare.py sincos` | 1,086,918,621 inputs, 1037 chunks, **0** mismatching chunks (C# 1.1 s / 16 threads, Rust 4.1 s) |
| solution build (AGENTS gate) | `dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` | **fails only on the pre-existing NuGet audit advisory** (`NU1903 Microsoft.Extensions.Validation 10.0.10`, GHSA-rqwp-67g9-2w53) in the untouched Browser projects; with `-p:NuGetAudit=false`: **Build succeeded, 0 Warning(s), 0 Error(s)** |
| tool projects | `tools/build-tools.sh` | 216/220 built; the same 4 pre-existing `NU1903` failures (`tools/p1065-battle-proof`, `p1066-scene-proof`, `p1067-watch-proof`, `p1069-scene-proof`) — each builds 0/0 with `-p:NuGetAudit=false`; the new `tools/rs-trig-probe` project builds clean in the same sweep |
| glossary | `python3 tools/check-glossary-links.py` | `GLOSSARY.md link check OK (1972 distinct paths checked)` |
| ledger | Python `csv` round-trip on `docs/plans/rust-server/ledger/changes.csv` | 750 rows, 11 fields each, `grep -c $'\r'` = 0, owner `RS-F12` on both new rows; `classify_changes.py --from base/rs-f12 --to WORKTREE --audit-clean` reproduces the audit row text (`17 file(s) outside the watched set`, no watched path) |

## Notes / follow-ups

- **`wire/extensions.rs::normalize3`** (audit row 56) is the one remaining site of the same class
  (component division where C# multiplies by `1/√l`); it is outside this task's edit scope
  (`loss.rs` / `dock.rs` only) and has no oracle comparing the decoded `GUNFIRE_BATCH` direction. Suggested
  owner: the RS-H16 wire-extension codec follow-up (the same one-line reciprocal change plus a wire decode
  golden).
- **Environment, not this change:** in this container the `dotnet build AllegianceCore.slnx` and
  `tools/build-tools.sh` gates fail only on the NuGet audit advisory `NU1903`
  (`Microsoft.Extensions.Validation 10.0.10`, GHSA-rqwp-67g9-2w53) raised in the untouched Browser projects;
  both are 0 warnings / 0 errors with `-p:NuGetAudit=false`. This is pre-existing at `base/rs-f12` — no C#
  project was edited here.
- Raw logs live outside the repo: `~/allegiance-evidence/RS-F12/` (`test-run-{1,2,3}.log`,
  `loss-check.json`). The small probe evidence (receipts, recorded dumps) stays in the ignored
  `.scratch/rs-f12/`; the oracle/mutant build workspaces were deleted after the runs.
- No commits/pushes/stashes; only the working tree is changed.
