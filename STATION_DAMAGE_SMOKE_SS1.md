# SS1 — Stations vent native damage smoke (parity fix)

A destroyed station used to look untouched: the port streamed the continuous damage-debris
smoke from ships only. Stations now run the **same ThingSite stream** ships do, on every
effects tier and in both HUD styles, with the behaviour pinned to the native code cited below.

## 1. What the port's ship vents actually do (the brief's first question)

**Answer: a simplification, and a degenerate one.**

- `Rendering/DamageDebrisParticles.cs` (`Emit`) is a faithful port of native
  `AddDamageParticles` (`effect/thinggeo.cpp:699-755`), but the vent *positions* are not
  native's recorded `m_damageFrames`. Native stores each hit's model-space offset in
  `AddDamage` (`thinggeo.cpp:1367-1378`); the port's wire carries no hit positions, so its
  private `VentDirection(objectId, vent)` hashes the id and vent index into a unit direction
  and multiplies it by `radius · 0.33` (native's damage-position scale, `thinggeo.cpp:1366`).
  That substitution is documented in the class remarks (P297).
- The hash itself is **degenerate**: `Frac(h * 0.6180339887f)` with a 32-bit `h` loses every
  fractional bit in float32 (the product is ≥ 2^24), so `Frac` is always 0 → `z = −1`,
  `r = 0` → **every ship vent direction is `(0,0,−1)`**. In practice all of a ship's vents
  emit from one model-space point, not from a spread of points. Ship smoke was declared out
  of scope, so ships are left exactly as they were; the finding is recorded in
  `docs/parity/p915-client-effects.csv` (SS1-STATION-SMOKE limitations) and in
  `StationDamageSmoke.VentDirection`'s remarks.
- Stations use the **same deterministic-hash design with exact integer fractions**
  (`StationDamageSmoke.VentDirection`), so a station's vents genuinely spread over the hull,
  as native's recorded per-hit frames do. Everything else — vent count, threshold, puff
  maths, pool, renderer — is identical to ships.

Related finding worth recording: on the **native client**, station condition arrives only as
`station->SetFraction(...)` (`clintlib/appmsg.cpp:570-579`), and `CstationIGC::SetFraction`
assigns `m_hullFraction` without touching the ThingSite (`Igc/stationIGC.h:295-299`), so a
native client's stations never open damage frames at all. The port's hull-fraction level
inference is the same substitution P297 already documents for ships; the one native case the
wire *can* distinguish — a capture — is modelled exactly (see §3).

## 2. Changes

| File | Change |
| --- | --- |
| `src/Allegiance.ClientCore.Game/Rendering/StationDamageSmoke.cs` (new) | Pure rules: vent table (`VentCount` → `DamageDebrisTracker.DamageFrameCount`), capture latch (`StationDamageVents`), radius size scale, station vent directions, the per-frame emitter gather (`StationDamageEmitterGather` + `StationDamageSource`/`StationDamageEmitter`). |
| `src/Allegiance.ClientCore.Game/Game1.Rendering.cs` | Per-frame station emitter gather in `PrepareSceneGeometry` from the **same drawn station set** as the colour pass; the emit loop in the damage-debris block emits station vents through the existing `DamageDebrisParticles` pool; `_stationDamageVents.Reset()` on a new mission. |
| `src/Allegiance.ClientCore.Game/Rendering/StationSceneGather.cs` | The colour-pass entry carries `StationId`, so the emitter is keyed to the station the pass actually draws. |
| `src/Allegiance.ClientCore.Game/Rendering/DamageDebrisParticles.cs` | Two optional `Emit` parameters (defaults preserve ship behaviour exactly): `positionScale` and a `ventDirection` delegate. |
| `src/Allegiance.ClientCore.Game/Game1.cs`, `Game1.FlightInput.cs`, `Game1.Benchmark.cs` | New fields (`_stationDamageEmitters`, `_stationDamageSources`, `_stationDamageVents`) and their per-frame/benchmark clears. |
| `tests/Allegiance.ClientCore.MonoGame.Tests/SS1StationDamageSmokeTests.cs` (new) | 25 pure tests (table, repair, capture, destroyed, radius, vent spread, art independence). |
| `tools/ss1-station-smoke-proof/` (new) | Real-window capture harness (scripted replay → real `Game1` frame loop → PNG + emitter/pool counts). |
| `docs/parity/p915-client-effects.csv` | SS1-STATION-SMOKE parity row with the native cites and the documented limitations. |
| `GLOSSARY.md` | "Station damage smoke (SS1)" entry. |
| `docs/reports/SS1_assets/` | Six HUD-pair captures (100/60/15 % hull), the Native and Volumetric tier captures and a montage. |

No server, wire, flag or ship-visual change; everything is ON by default (native parity).

## 3. Rules ported (native cites)

- **Vent count / threshold.** `CstationIGC::ReceiveDamage` calls
  `GetThingSite()->AddDamage(position2 - position1, m_hullFraction)` **while the hull is above
  0** (`Igc/stationIGC.cpp:184-196`) — the ThingSite path ships use (`Igc/shipIGC.cpp:1308-1311`).
  Native opens `int((1 − f)·MAX_DAMAGE_FRAMES) − 1` bounded to −1…9
  (`effect/thinggeo.cpp:1358-1382`, `MAX_DAMAGE_FRAMES = 10` at `thinggeo.cpp:215`) and streams
  one puff per open vent per frame (`thinggeo.cpp:699-755`; gate `m_iLastDamageIndex >= 0` at
  `:701`, size `random(1.5,2.5)` at `:739`, ejection args at `:745`, `−0.333·velocity` at `:749`,
  duration 0.35 s at `:751`). The port uses the same level function as ships
  (`Flight/DamageDebrisTracker.DamageFrameCount`), so a station and a ship at the same hull
  fraction stream from the same number of vents.
- **Repair closes the vents.** Native's repair path calls `RemoveDamage(m_hullFraction)`
  (`Igc/stationIGC.cpp:149-153`, inside `ReceiveDamage`'s negative-amount branch), and armour
  regeneration raises the fraction in `CstationIGC::Update` (`Igc/stationIGC.h:189-200`);
  `RemoveDamage` lowers the open index (`effect/thinggeo.cpp:1384-1395`). The port's level
  function closes the vents as the fraction rises and stops entirely above 0.9.
- **Capture closes them.** `CFSShip::CaptureStation` fudges the hull with
  `SetFraction(GetFraction() * 0.5f)` (`FedSrv/fsship.cpp:582`) and `CstationIGC::SetFraction`
  never opens a vent (`Igc/stationIGC.h:295-299`), so a captured base keeps its old damage
  record — a full-health station captured to 50 % hull streams **nothing** until it is hit
  again. `StationDamageVents` latches the vents closed when a station's wire side changes
  (`STATION_CAPTURE`, `clintlib/appmsg.cpp:674-679`) and re-opens them only for a hull below
  the value the capture itself produces (`0.5 ×` the captured hull), or after a full repair
  above 0.9 (native `RemoveDamage` closing the record). One wire step of hull tolerance
  (`WireHullEpsilon`) absorbs the `BpHullFraction/240` quantisation.
- **Destroyed stations.** A station gone from the drawn set (or at hull 0) has no emitter: the
  gather is rebuilt from scratch every frame. Native gates `AddDamage` on `m_hullFraction > 0`
  (`stationIGC.cpp:184-196`), so a dead hull never vents either.
- **Stationary.** The emitter's velocity is zero — `CstationIGC` has no frame velocity and
  `AddDamageParticles` inherits `vecFrameVelocity` (`thinggeo.cpp:705,742`).

### 3a. Vent spacing and puff size on a large hull (does native scale?)

**Native does not scale either.** The damage puff is the constant `random(1.5, 2.5)` for every
ThingSite (`thinggeo.cpp:739`) — `m_sizeSmoke` belongs to the THRUST particles only
(`thinggeo.cpp:208,487,770`) — and the vent offset is `vecDamagePosition · 0.33`
(`thinggeo.cpp:1366`) applied to the *collision segment*, whose length is a projectile's
per-tick travel, not a hull-surface distance. On a station (radius 5–12× a fighter's) that
offset lands inside the mesh and a 1.5–2.5 puff is a few pixels.

SS1 therefore (documented port visual scales; vent count, lifetime, drag, ejection range and
the grey growth/fade stay native):

1. **Vent spacing** — each vent sits just outside the rendered radius
   (`StationDamageSmoke.VentSurfaceFraction = 1.05`). The station radius *is* the model's
   bounding sphere (`DataStationTypeIGC.Radius` folded into the native uniform scale by
   `NativeStationResolver.ScaleForRadius`), and the smoke is depth-tested
   (`DepthStencilState.DepthRead`, P339), so a vent inside the sphere is occluded by the hull.
   1.05 puts the puff centre clear of it, and the vents are spread by
   `StationDamageSmoke.VentDirection`.
2. **Puff size / ejection** — both are multiplied by `SizeScale(radius) = radius / 50` clamped
   to [1, 10] — the single scalar the ship path already uses for its own-hull adjustment (P915,
   `ShipEffectRules.DamageSmokeScale`). A 540-unit shipyard gets ×10: puffs 15–25 units at
   birth, growing to 45–75, i.e. 4–7 % of the hull — the plume reads at a normal chase-camera
   distance instead of being invisible.

### 3b. Tiers, HUD styles, station art

- **Tiers:** stations emit into the *same* `DamageDebrisParticles` pool and are drawn by the
  same `DamageDebrisRenderer`, emitted in the same block as ship smoke, so they exist exactly
  where ship smoke exists: Native (P545 sprite path), Enhanced (P546 smoke field) and
  Volumetric (same Enhanced smoke). Captures below cover all three.
- **HUD styles:** no HUD code was touched; the effect is world-space. Captures are paired
  Classic + Modern (the Modern HUD renders its own arc gauges, so the pair is visibly different).
- **Station art:** the emitter is keyed by `StationId` from the station table and fed only by
  the drawn pose/radius/hull — never by the model stem or texture. The native `.mdl` path and
  the procedural fallback (art missing) therefore both get it, and the HD pack plays no part
  (it only changes the texture/material binding). This host has **no HD pack installed**, so
  the HD-on pair is verified structurally (a test gathers the emitter from an art-less
  station entry), not photographed; the capture harness uses the real corpus art
  (`ALLEGIANCE_ARTWORK_PATH`).

## 4. Verification

### 4.1 Unit tests — `tests/Allegiance.ClientCore.MonoGame.Tests/SS1StationDamageSmokeTests.cs`

25 tests, all pure (no device):

- **Vent table, same as ships:** 1.00 → 0, 0.95 → 0, 0.85 → 1, 0.45 → 5, 0.05 → 9, 0.00 → 0,
  plus an equality sweep over the whole wire quantisation (0…240/240) against the ship function.
  *Note:* the brief lists 0.05 → 10; native and the ship table give **9** — `int((1 − 0.05)·10)`
  is 9.5 → 9 in native float math (`thinggeo.cpp:1360`), and 10 vents would need a hull of
  exactly 0, which native never vents from (that is the destroyed case,
  `stationIGC.cpp:184-196`). The test asserts the ship-table value and documents this.
- Damage accrual opens vents monotonically; repair closes them (0.45 → 3 at 0.65 → 0 above 0.9 →
  1 again after a fresh hit).
- Destroyed station: hull 0 gives no vents and the emitter is removed (and a station that leaves
  the drawn set leaves no stale emitter).
- Capture: full-health station captured → 0 vents at 50 % hull, 5 vents only after a real hit to
  45 %, repair closes, a later hit re-opens; a station captured while already damaged latches at
  the captured hull.
- Radius: size scale grows and caps; vent offsets use the station surface fraction while ships
  keep native 0.33 byte-for-byte; the scale never changes vent count or lifetime.
- Station vent directions are 10 distinct unit vectors spanning both hemispheres.
- Art independence: the `StationSceneGather` entry carries the station id with a null model
  stem, and the gather still produces the emitter.

Result: **3 runs alone, 25/25 passed each** (43–77 ms). Evidence log:
`~/allegiance-evidence/SS1/`.

### 4.2 Real-window captures

`tools/ss1-station-smoke-proof/Program.cs` drives the real `Game1` frame loop on a scripted
replay (own ship healthy, one native Shipyard station — type 3, `ss18.mdl`, radius 540 from
PCore001 — placed ahead in the viewed sector), applies `STATIONS_UPDATE` for the hull, lets the
stream run 45 frames on the real effect clock and writes the 1280×720 back buffer plus the
emitter/pool counters. Run with `SDL_VIDEODRIVER=offscreen ALSOFT_DRIVERS=null` (software GL).

| Capture | vents | live puffs | smoke pixels vs 100 % | what it shows |
| --- | --- | --- | --- | --- |
| `station-3-hull100-Enhanced-classic.png` | 0 | 0 | — | station intact, no smoke |
| `station-3-hull60-Enhanced-classic.png` | 3 | 66 | 650 | the first plume |
| `station-3-hull15-Enhanced-classic.png` | 8 | 176 | 3469 | three grey puff clusters around the hull |
| `station-3-hull100-Enhanced-modern.png` | 0 | 0 | — | same station, Modern HUD |
| `station-3-hull60-Enhanced-modern.png` | 3 | 66 | 650 | Modern HUD pair |
| `station-3-hull15-Enhanced-modern.png` | 8 | 176 | 3512 | Modern HUD pair, plume |
| `station-3-hull15-Native-classic.png` | 8 | 176 | 1019 | Native tier (P545 sprite path: dimmer than Enhanced) |
| `station-3-hull15-Volumetric-classic.png` | 8 | 176 | identical frame to Enhanced | Volumetric tier |

("smoke pixels" = pixels above the 100 %-hull frame by more than 12 levels of RGB sum, outside
the HUD strip; hull 60 % gives **3** vents because the wire value 144/240 = 0.6f makes
`(1 − 0.6f)·10 = 3.9999998` → 3 in native float truncation.)

I opened every capture and checked what is visible (not just pixel counts):

- **15 %, Classic:** a large, dark, battle-worn station fills the centre under the classic
  circular reticle; **three distinct greyish-white puff clusters** sit to the left, lower-left
  and just below the hull (the 8 vents; some vent directions face away and are occluded by the
  depth-tested hull). The HUD is the classic teal/white reticle with THRUST/FUEL/ARMOR/SHIELD/
  AMMO/ENERGY labels.
- **15 %, Modern:** the same station and puff clusters, with the Modern HUD's arc gauges and
  monospaced typography instead of the classic reticle — the pair visibly differs.
- **60 %:** the same framing with a single faint plume (3 vents) — the smoke grows with damage.
- **100 %:** no puffs at all — the station is untouched.
- **Native tier 15 %:** the same plume, dimmer (the P545 sprite path is the native grey
  `(0.25c, 0.2c, 0.25c, 0.25c)` additive decal); **Volumetric 15 %:** byte-identical to
  Enhanced (the volumetric tier changes explosions only, and the station emits through the same
  Enhanced smoke field).

Asset copies (960×540): `docs/reports/SS1_assets/` (montage included, 936 KB total). Full-size
frames, the capture log and the gate logs:
`~/allegiance-evidence/SS1/` (`full/`, `captures.log`, `build-tools.log`, `fast-tier.log`).

### 4.3 Gate

- `dotnet build AllegianceCore.slnx` — **0 warnings, 0 errors**.
- `tools/build-tools.sh` — **all 223 tool projects built, exit 0**
  (`~/allegiance-evidence/SS1/build-tools.log`).
- New tests 3× alone — **25/25 passed each**.
- ONE fast-tier suite (`TMPDIR=/tmp python3 tools/test-tiers/runner.py --tier fast --no-build`,
  `~/allegiance-evidence/SS1/fast-tier.log`): **18,161 tests, 671.4 s, FAIL** — every red is a
  ledgered family this task does not touch:

| Failure | Sweep observation | Isolated reruns | Classification (docs/TEST_FLAKES.md) |
| --- | --- | --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920 Classic / Modern | goldens `C100F69A43C7A4E8` / `1093B39B5B9BA161` instead of `DEAF3D5912741439` / `28FB84F3BD41A188` — the recorded host signature | failed identically 3/3 alone | Ledgered software-GL rasterisation golden (FX1/P1155 entries); SS1 touches no HUD source |
| `P871bCreateGameClientTests.Ready_joins_the_created_mission_and_failure_stays_on_the_wizard(fail: False)` | created-mission address null at line 113 (the ledger's exact sweep signature) | **3/3 pass alone** | Ledgered load flake |
| 5 executions over the calibrated 10 s limit (P814b 19.7 s, P796 civ 3 14.0 s / civ 35 15.3 s, SC2 nanite civ 25 19.9 s, P999 civ 5 22.3 s) | heavy fixtures under shared-host load | — | Ledgered heavy-fixture families |

- Ship smoke unchanged: the existing `DamageDebrisParticlesTests` / `DamageDebrisTrackerTests` /
  `P915ShipEffectsTests` / `P570StationGatherTests` all pass in the sweep (the `Emit` defaults
  reproduce the pre-SS1 ship call exactly, and a test asserts the explicit native scale is
  byte-identical to the default). No flag was added.

## 5. Not done / follow-ups

- **Ship vent spread** — the degenerate ship `VentDirection` (all vents at one point) is a real
  port defect, but "ship smoke changes" are out of scope here. Fixing it means computing the
  hash fractions in integer math exactly as `StationDamageSmoke.VentDirection` does. Recorded in
  the parity row's limitations; **recommend a follow-up task**.
- **Browser client** — `src/Allegiance.ClientCore.Game.Browser` gathers ship vents only; station
  smoke there was not in the brief's scope.
- **HD pack pair** — no HD pack on this host, so the "classic vs remodelled station art" pair is
  verified structurally (the emitter never consults the model/texture) rather than photographed.
- **Capture realism** — the captures come from a scripted replay (station placed by the proof
  harness) rather than a live battle; the client path exercised is the production one
  (`STATIONS_UPDATE` → `StationLive.HullFraction` → the same gather/emit code).
