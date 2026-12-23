# BB1: sounds and billboards now follow the camera at every heading

The 3D sound listener and every flat effect sprite read the camera's axes from the wrong part of the view matrix. Both are
fixed, on desktop and in the browser. No effect needed resizing: with a level camera at 0° everything looks as before, and at other
headings it now matches its 0° look.

## Decisions for you
1. **Is the chase-view smoke fade right for you now?** This is the one fix that changes more than facing. The fade that
   hides smoke between the camera and your own ship shut itself off when the camera faced more than 90° away from world -Z,
   and used a distorted area in between. It now works everywhere, so in chase view you will see less of your own trail at
   most headings. I have tested it but not captured it. I recommend keeping it, since that is what P561 intended.
2. **Should the explosion shock ring lie in the ship's plane, as native does?** Ours always faces the camera; native lays it
   along the exploding object's forward and right (`effect/explosion.cpp:160-169`). I left it alone as out of scope. *(Done since: `SHOCK_RING_BB2.md`.)*

## Sound
| Camera heading | Before, for a sound on your right | Now |
| --- | --- | --- |
| 0°, 180° | right ear | right ear |
| 45°, 135°, 225°, 315° | centred (sounds ahead or behind went hard to one side) | right ear |
| 90°, 270° | **left ear** | right ear |

The "before" column follows from the old formula, for a level camera. Native gives DirectSound the camera's own forward and
up vectors (`WinTrek/WinTrek.cpp:665-697`, `soundengine/ds3dengine.cpp:169-203`), which fix the right ear. Only the right
axis was read here, so nothing else in the listener was wrong. The browser build does not include this sound code.

## Billboards
Native offsets a sprite's corners along the eye's own X and Y (`engine/context.cpp:204-224`), so it always faces the camera.
I drew one quad through each real renderer at 24 headings and 5 pitched or rolled poses:

| Renderer | Width before | Not visible before | Width now |
| --- | --- | --- | --- |
| Shared batcher (smoke, sparks, trails, glow, strobes, warp) | 159-478 px | 4 of 29 poses | 342 px in all |
| Distant-ship sprite | 159-478 px | 4 | 342 px in all |
| Explosion ring | 77-466 px | 0 | 432 px in all |
| Chaff | 512-1024 px (picture edge) | 4 | 682 px in all |
| Mine | 159-479 px | 4 | 342 px in all |
| Dust | 113-316 px | 4 | 292 px in all |

Heights are just as constant. The widths above the 0° size came from the pitched and rolled poses.

## Captures
Real client window, software GL. Columns: before 0°, before 45°, now 0°, now 45°. I looked at all of them.

**Native explosion, enhanced explosion with its sparks, missile smoke:**

![Explosion, sparks and smoke](docs/reports/BB1_assets/explosion-sparks-smoke.png)

**Chaff, mines, native dust:**

![Chaff, mines and dust](docs/reports/BB1_assets/chaff-mines-dust.png)

## Did anything grow?
No. These are lit pixels, less the 2,998 (0°) or 2,937 (45°) that the empty scene has:

| Effect | 0° before | 0° now | 45° before | 45° now |
| --- | --- | --- | --- | --- |
| Native explosion | 17,181 | 17,181 | 496 | 16,411 |
| Enhanced explosion | 7,787 | 7,787 | 73 | 7,826 |
| Enhanced explosion, early (sparks) | 12,836 | 12,901 | 522 | 14,018 |
| Missile smoke, with the missile | 7,828 | 7,636 | 3,241 | 6,983 |
| Chaff | 31,495 | 31,563 | 0 | 31,479 |
| Mines | 1,964 | 1,964 | 1,484 | 3,652 |
| Native dust | 36 | 35 | 0 | 22 |

- **Mines and sparks** cover more at 45° because their pieces sit at fixed places in the world, so another heading shows a
  different arrangement. In the mine picture one decal happens to be close to the camera. The quads are the same size.
- **Smoke and dust** build up over real time, so their counts vary a little from run to run.
- **Average look:** these effects used to shrink on diagonals, so over a whole fight they will seem fuller than before.

## Every place that reads the axes
All were found by searching `src` and `tools` for row reads, the matrix's `Right`/`Up`/`Forward` properties and
`Matrix.Invert`.

| Place | Verdict |
| --- | --- |
| `SoundManager.SetListenerCamera` | Wrong, fixed |
| `ParticleBillboardBatcher` (also feeds `SoftParticleRenderer` and `ShipLodSpriteRenderer`) | Wrong, fixed. The opt-in `basis` parameter and `FacingBasis` are gone |
| `ExplosionRenderer`, `ChaffRenderer`, `MineRenderer`, `AmbientDustRenderer` | Wrong, fixed |
| `EnhancedExplosionRenderer` | Wrong, fixed; its own copy was not used for drawing, which goes through the batcher |
| `NativeScene.GatherDust` | Wrong, fixed. Native dust appeared off to one side at most headings (`effect/debrisgeo.cpp:61-65`, `:137-147`). It is only used when "Subtle dust" is off |
| `EnhancedSmokeSizing` (`ChaseOccluder`) | Wrong, fixed. It also never turned positions into the camera's view; see decision 1 |
| `SpaceVisualMotion` | Wrong, fixed; not in the brief. It read `view.Forward` and `view.Up`, so some sudden rolls did not reset star and dust trails |
| `tools/hud2-proof`, `tools/p982-space-proof`, `tools/roster-capture` | Wrong, fixed |
| `EngineNozzleGlowRenderer` | Already right (NG4); now uses the default path |
| `ExplosionEjecta`, `ExplosionEjectaRenderer`, `ProjectileSpriteRenderer`, `TargetModelPreview`, `VolumetricRenderer`, `MiningBoltRenderer`, `Game1.VolumetricProof`; tools `dw1-wear-proof`, `fx1-ejecta-proof`, `ss1-station-smoke-proof` | Already right, not touched |
| `Matrix.Invert(view)` in `Game1.VrHud`, `CameraEasing`, `HdMaterialRenderer`, `LensFlareRenderer`, `LoadoutV2Hardpoints`, `ShipRenderer`, `VrEyeCamera`, `VrHudGeometry` | Right: an inverted view does hold the axes in its rows |
| `ShipRenderScale`, `hullswap-proof`, `roster-capture/Program.cs`, `soft-frame-proof` | Not a camera: scale of a model matrix |
| `p1124-hud-proof/RadarProof.cs`, `CommandPointerProjection` | Not an axis read: a matrix dump and general matrix maths |
| Browser client | No copy of its own; it compiles the shared files above |

Hull-hit sparks are meshes and surface decals, not billboards, so they were never affected. No shader needed changing.

## What was added
- **Helper:** `src/Allegiance.ClientCore.Game/Rendering/CameraAxes.cs`, `CameraAxes.From(view)`.
- **Tests:** `BB1CameraFacingTests` covers 0-360° in 15° steps plus 5 pitched or rolled poses, for the listener, billboards,
  dust and smoke fade. A guard test fails if any file in `src` or `tools` reads the axes from rows again. With the fault put
  back in a scratch copy, 136 of the 158 cases fail.
- **Tool:** `tools/bb1-facing-proof` (captures, or `sweep` for the size table).
- **Records:** a glossary entry, and parity rows `EFX-0029`, `EFX-0030` and `SND-0027`.

## Gate
| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| Tool projects | All 231 build with no warnings. I stopped `tools/build-tools.sh` after 47 to save time and ran its build command on the other 184 in parallel |
| New and touched tests, three times alone | 288 passed each time (158 are new) |
| Fast suite, once | **FAIL**: 18,522 passed, 7 failed, 7 not executed; 13 tests over the time limit |
| Glossary, parity and port-addition checks | Pass |
| `scripts/publish-guard.sh` | Not run: it checks commits, and there are none. I searched the changes for home paths, emails and private addresses |

All seven failures were already in `docs/TEST_FLAKES.md`. Two are the known P1091 HUD goldens, with the same hashes as in
NG4. The other five passed three times out of three alone. The run is recorded in the ledger.

`global.json` pins SDK 10.0.405 and `~/.dotnet` has 10.0.404, so I used a copy of 10.0.405 in the git-ignored `.scratch`.

## Not verified
- **By ear.** The panning is tested as numbers; nobody has listened to it.
- **In a real browser or a headset.** The browser tests that cover the shared scene code pass.
