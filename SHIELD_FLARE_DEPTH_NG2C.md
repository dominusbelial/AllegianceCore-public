# NG2C: shield flares hidden by the hull, and added once

The hull now hides any part of a shield flare that is behind it, and each part of the flare adds its light once instead of
twice. Both are always on, and Desktop and Browser share the code. No shader changed.

**Was the double brightness confirmed from native source? Yes.** Native draws one of the two copies of each triangle, with one
rare exception (see [Culling](#culling)). This is from reading the source; I did not run a native client.

**For Domingo:** on some hulls a flare on the camera's own side is now mostly hidden, because the hull sticks out past the
shield shape. Seen straight on, that is 66 of 1,074 hits (6%), on 55 of 179 ship models. See
[Hidden flares](#hidden-flares).

## Captures
Before is on the left, after on the right, enlarged 2 times. The camera is behind the ship, above it and to its right, so
"left" is on the side turned away from it. "Far" is a hit from directly opposite the camera.

| Hit | Fighter (`quizfigv2`) | Destroyer (`cap20`) |
| --- | --- | --- |
| Left | ![Fighter left](docs/reports/NG2C_assets/fighter-left-before-after.png) | ![Destroyer left](docs/reports/NG2C_assets/capital-left-before-after.png) |
| Right | ![Fighter right](docs/reports/NG2C_assets/fighter-right-before-after.png) | ![Destroyer right](docs/reports/NG2C_assets/capital-right-before-after.png) |
| Far | ![Fighter far](docs/reports/NG2C_assets/fighter-far-before-after.png) | ![Destroyer far](docs/reports/NG2C_assets/capital-far-before-after.png) |

I looked at all six. The flares that showed through the wing, the engine and the fin are gone. The Destroyer's far flare is
still there because it shows above the hull, not through it. The blue cloud in the fighter's far picture is the missile's
explosion, not the flare.

They come from `tools/ng2-shield-flares-proof` (`shape-fighter`, `shape-capital`): a real client window on software GL, and a
loopback server firing real missiles.

## Brightness
Measured with the tool's new `survey` mode: the same renderer, hulls, camera direction and distance, but no explosions or stars
in the picture. Values are 0 to 255 at 90% of the flare's life left. The mean is over the flare's whole area, hidden or not.

| Hit | Peak before | Peak after | Mean before | Mean after | Flare light left visible by the hull |
| --- | --- | --- | --- | --- | --- |
| Fighter, left | 255 | 95 | 102.5 | 2.5 | 4% |
| Fighter, right | 255 | 221 | 102.9 | 63.9 | 100% |
| Fighter, camera's side | 255 | 211 | 102.8 | 18.3 | 29% |
| Fighter, far | 255 | 0 | 102.0 | 0.0 | 0% |
| Destroyer, left | 255 | 9 | 101.2 | 0.1 | 0.1% |
| Destroyer, right | 255 | 222 | 104.1 | 64.3 | 100% |
| Destroyer, camera's side | 255 | 221 | 102.1 | 63.3 | 100% |
| Destroyer, far | 255 | 221 | 103.3 | 63.8 | 99.5% |

An unhidden flare keeps about 62% of its old light, not 50%, because the old double light was cut off at 255. With an even
grey texture that cannot clip, a pixel under one layer drops from exactly 200 to exactly 100.

## Native rules
All paths are under `Allegiance/src/`.

### Depth
| Rule | Native source |
| --- | --- |
| The scene is drawn with a depth buffer | `WinTrek/WinTrek.cpp:3109-3118` |
| The 3D layer turns depth test and depth write on | `engine/context.cpp:1026-1027` |
| The test is less-or-equal | `engine/RasterD3D9.cpp:74` |
| The ship issues its flares before its hull mesh | `effect/thinggeo.cpp:1482-1495` |
| But the flare's `BlendGeo` is only put on a list | `effect/thinggeo.cpp:1292-1301`, `engine/geometry.cpp:1978-1981`, `engine/context.cpp:1903-1927` |
| That list is drawn when the layer ends, after every hull | `engine/context.cpp:1040-1057`, `:1087-1088` |
| It then turns off depth write only | `engine/geometry.cpp:2018-2023` |

### Culling
- The default is `CullModeCCW` (`engine/context.cpp:345`).
- Nothing on the flare's path changes it: not `TextureGeo`, `BlendGeo`, `CopyModeGeo`, `TimedGeo` or `TransformGeo`.
- Trails (`effect/efgeo.cpp:614`), alephs (`effect/alephgeo.cpp:218`) and decals (`engine/context.cpp:2403`) do turn culling off,
  but each runs between `PushState` and `PopState`, which put it back. `ClipPlaneGeo` (`engine/geometry.cpp:923`) is not on the
  flare's path.
- **The exception:** 2D images turn culling off directly on the device (`engine/context.cpp:694`, `:895`), and the tracked state
  does not notice. The sun's lens flare is such an image and is drawn just before the scene (`WinTrek/WinTrek.cpp:3217-3218`).
  The first ship trail drawn puts culling back, and trails are drawn before shield flares (`engine/context.cpp:1087-1088`).
  So native can only add the light twice when the sun is on screen and no trail or aleph is drawn, for example with trails
  switched off. I treat that as a native bug and did not port it.

## Changes
- **`ShieldFlareRenderer.cs`:** depth test on, depth write off, native's cull mode. Both windings are stored, so the other cull
  mode would give the same picture.
- **Flat fallback:** its shared batcher already tested depth without writing it and draws one layer. It did not restore the
  caller's device state; now it does.
- **Tool:** a "far" hit in both shape modes, brightness figures in the receipts, and the `pixels` and `survey` modes.
- **Docs:** the EFX-0023 note (still `implemented`), the `GLOSSARY.md` entry and the renderer's comments.

## Depth buffer on both clients
No order had to change.

| | Desktop | Browser |
| --- | --- | --- |
| Hulls and flares use the same view and projection | yes | yes |
| Clears between hulls and flares | none | none |
| Target switches between them | only the Volumetric explosion pass, which returns to a target that keeps its contents | same, and the Browser asks for a preserved back buffer when that tier is on |

Desktop is confirmed by the captures, without a Volumetric explosion running. Browser, and the Volumetric case, are from
reading the code. A cloaked hull does not write depth, so it does not hide flares.

## Hidden flares
The survey hits each of 179 ship models (one hull per model) from six sides, with the camera looking straight at the hit:

| Flare light still visible | Hits |
| --- | --- |
| 90% or more | 973 |
| 50% to 90% | 35 |
| Under 50% | 66 (51 of them under 5%) |

- **Where:** 40 of the 66 are hits on the front or back. Examples at 0%: Bomber `bom30` right, Interceptor `wc_icint` back,
  Cruiser `cap403` left and right, Troop Transport `utl400` left and right. `survey` prints the full list.
- **Why:** in 36 of the 66, the model is off-centre by more than 5% of its half-size, so it reaches past the shield shape, which
  sits on the ship's origin. In the others it is probably a blunt end or a part that sticks out; I did not check each one.
- **Against native:** native has the same kind of cut, but with the ellipsoid stored in its collision hull
  (`Igc/shieldIGC.cpp:171`), which the client does not have. I cannot say whether native hides the same flares.
- **Flicker:** I saw no z-fighting in the still captures. I did not check it in motion.

As the brief asks, I added no depth bias and changed no sizes. **If these matter, the next step is to load native's collision
ellipsoid** rather than adjust the drawing.

## Also noticed, not changed
- **Fade:** the port fades a flare out over its life. Native's `TimedGeo` only removes it at 0.75 s
  (`engine/geometry.cpp:1102-1108`); I found no fade on that path, only the animated texture. Our comments call the
  fade native, which looks wrong. Colour and life are outside this brief.
- **Flat fallback:** it is placed at the ship's centre, so the hull probably hides most of it. It only appears when the cap
  artwork is missing.

## Tests
| File | Covers |
| --- | --- |
| `NG2CFlarePixelTests.cs` (Desktop, new) | Runs the tool's `pixels` mode on a real GL device, 14 checks: hidden behind a surface, visible in front, depth not written, one layer adds light once, state restored; for the cap and the fallback |
| `tests/_shared/NG2CFlareStateTests.cs` (both clients, new) | Depth and cull settings; culling leaves each of the 54 triangles once from four viewpoints |

With the old renderer, 5 of the 14 pixel checks fail.

## Gate
| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| All 231 tool projects | all built, 0 warnings |
| New and related tests, 3 times | all passed each time: Desktop 42, Browser 49, Core 17, ClientCore 4 |
| One Fast suite | **FAIL**: 18,216 cases with results in 838.7 s; 18,205 passed, 4 failed, 7 not executed; 380 more had no result because a test host crashed |
| Glossary links, parity scorecard | OK |

Everything below was already in `docs/TEST_FLAKES.md`, and none of it is in flare code. I added this run to the ledger.

| Failure | Alone |
| --- | --- |
| `P1091HudOverlapTests`, 2 golden images | not rerun; same wrong hashes as earlier runs |
| `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` | 3 of 3 passed |
| `SideEliminationLiveTests.Destroying_last_restart_station...` | 7 of 8 passed |
| `Allegiance.ClientCore.Tests` host crash (`not connected`, keep-alive thread) | the 380 skipped cases, run in six processes: 379 passed, no crash |
| `P890OwnAimLoopbackTests...(training: False, model: "port")`, the one that failed there | 5 of 5 passed |

Six slow cases also went over the suite's time limit of 14.684 s (14.8 to 33.5 s); none are NG2C tests.

I ran the build command from `tools/build-tools.sh` in six parallel parts to save time, not the script itself.

## Limits
- **No Browser capture:** this machine has no browser.
- **SDK:** `global.json` pins 10.0.405 and `~/.dotnet` has 10.0.404. I used a private copy of 10.0.405 in the git-ignored
  `.scratch/`.
- **Images:** `scripts/publish-guard.sh` will ask for a review of the six new images (about 330 KB) before a push.
