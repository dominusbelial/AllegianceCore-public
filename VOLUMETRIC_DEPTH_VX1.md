# VX1 — Volumetric explosions hidden by hulls in front of their centre

On the Volumetric tier, at Medium or High detail, a blast against a station or rock now shows its front half in
front of the hull, and a blast wholly behind a hull stays hidden. This holds for both techniques, at full and half
resolution. Native and Enhanced frames are byte-identical.

**One case is not fixed:** at **Low** detail, large raymarched blasts still show through hulls. See "Decisions for you".

The brief's diagnosis was one of five causes. Removing the hardware depth test alone would not have fixed it.

## What was wrong

| # | Cause | Effect | Fix |
| --- | --- | --- | --- |
| 1 | The raymarch quad lies through the blast's centre and is depth-tested there (the brief's finding) | Every pixel with the hull nearer than the centre is lost, at full resolution | The quad is pulled towards the eye, in front of the sphere. Pixels and view rays stay the same |
| 2 | The shader's soft fade also uses the quad's depth | The same cut-out at every resolution, including half and quarter, which have no hardware test | Same change as 1 |
| 3 | **The "linear depth" target held sideways position, not depth** | The march clamp the brief relies on compared distance with view-space x, so blasts vanished or were cut depending on where they were on screen | The z column is uploaded where the compiled shader reads it |
| 4 | Drawing straight to the backbuffer, the depth lookup was upside down | A hull at the top of the screen hid the blast at the bottom | Mirrored lookup when no render target is bound |
| 5 | The displaced technique set each volume's parameters after the only `Apply()` | All blasts drew at one place: the last sub-volume of the last blast, one frame late | `Apply()` per volume |

Cause 3 comes from the shader toolchain. `LinearDepth.fx` uses only the z of `mul(pos, WorldView)`. MojoShader keeps
that one register (`vs_c6` becomes `vs_uniforms_vec4[4]`), and MonoGame fills it with the matrix's first column.
Across a rock 376 units away, the target read 192 to 103 from left to right, which matches −x. P834b met the same
packing in a pixel shader. `SoftParticle.fx` and `Volumetric.fx` have it too.

No `.fx` or compiled shader changed, because this machine has no shader compiler. The upload fix also works if the
shaders are recompiled to keep the whole matrix.

## Scope items

1. **Raymarch:** fixed (causes 1–4). The quad never goes nearer than the near plane, so a camera inside a volume still
   draws it. The brief's alternative was used, so the hardware test stays on but can no longer cut the sphere.
2. **Displaced sphere:** the depth state and geometry are correct: opaque, depth read and write, displaced ±22 % about
   the radius, drawn at full resolution with no composite. It was affected by cause 5 instead.
3. **Ejecta and smoke:** a blast behind a rock with ejecta on changes at most 1 pixel on the rock, the same as before.
   Ejecta smoke uses the corrected depth on this tier.
4. **Half/quarter composite:** it only adds a finished image and does not bring the bug back. Upsampling blurs the
   hull edge by about one low-resolution pixel.

## Captures

Fighter blast, 0.8 s, centre 0.3 r behind the surface. Top row before, bottom row after.

Raymarched — rock at half resolution, rock at full resolution, station at half resolution:

![](docs/reports/VX1_assets/raymarch-inside.png)

Displaced — rock, station:

![](docs/reports/VX1_assets/displaced-inside.png)

Blast fully behind the rock, after — raymarched half, raymarched full, displaced:

![](docs/reports/VX1_assets/behind-after.png)

Raymarched with ejecta on, after — in front, behind:

![](docs/reports/VX1_assets/ejecta-after.png)

The raymarched blast looks flat against a hull because the shader spends the same number of steps on a shorter path.
That is existing shading, and the look was out of scope. The hulls are stand-ins, as there is no game artwork here.

## Measurements

Pixels the blast changed on the hull at 0.3 / 0.8 / 1.5 s (960×540, Medium). The hull mask is ray-cast on the CPU, so it
does not depend on the depth target under test.

| Scene | Before | After |
| --- | --- | --- |
| Raymarched, rock, half | 0 / 0 / 0 | 2622 / 11820 / 15503 |
| Raymarched, rock, full | 0 / 0 / 0 | 2556 / 11597 / 15425 |
| Raymarched, station, half | 0 / 0 / 0 | 2470 / 6934 / 7624 |
| Raymarched, station, full | 0 / 0 / 0 | 2465 / 6885 / 7539 |
| Raymarched, rock, capital ship | 0 / 0 / 0 | 2622 / 11819 / 15502 |
| Displaced, rock | 0 / 284 / 864 | 3071 / 13272 / 17677 |
| Displaced, station | 154 / 54 / 2092 | 2970 / 7849 / 10574 |
| Fully behind: raymarched rock (half, full, capital) and station; displaced rock and station | 0 | 0 |

| Unchanged | Result |
| --- | --- |
| Native (rock, station) and Enhanced (rock, station, behind, High) | 18 of 18 frames byte-identical |
| Raymarched in open space | Same picture; colour differs by at most 2 of 255 from rounding |

Backbuffer mirroring was checked in a separate probe, since the game draws these scenes through a render target: a wall
over the top half hid the bottom half of the blast before, and hides the top half now.

**Scene GPU time**, open space, mean of 168 frames. This is software rendering (no GPU here), so read it as relative.

| | 1 blast, before → after | 20 blasts, before → after |
| --- | --- | --- |
| Raymarched | 11.4 → 12.9 ms | 27.6 → 24.0 ms |
| Displaced | 4.2 → 4.3 ms | 14.7 → 12.2 ms |

The differences go both ways, so they are noise. Blasts against hulls will cost more than before, because they now draw.
Quarter resolution uses the same code as half but no capture here reached it.

## Gate

| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| New tests (`VolumetricDepthTests`), 3× alone | 12 of 12 each time |
| Tool projects | 222 of 222 build, 0 warnings (same command as `tools/build-tools.sh`, six at a time) |
| Glossary links | OK |
| Fast suite, once | **FAIL**: 18,148 cases, 5 failed, 6 not executed, 20 over the time limit; see below |

None of the five failures traces to this change:

| Test | Cause | Evidence |
| --- | --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows…` 1920 Classic and Modern | Ledgered image-hash mismatch | Same hashes as the ledger |
| `P1047CompileBoundaryTests.Evaluated_browser_compile_set…` | Hits the SDK pin in the worktree | Passes with this change in a copy without `global.json` |
| `WarpTransitServerTests.ShipInsideWarp…` | Ledgered server flake | Passes 3 of 3 alone |
| `P693TeamLimitsLiveTests…(combat)` | Bot spawn refused; server and bot test, not in the ledger before | Passes 3 of 3 alone |

The machine was busy during the run (load about 30 on 16 cores, limit raised to 16.2 s). Two of the 20 slow tests are
client rendering tests, and together they take 7 s alone. The other 18 are bot, server and tooling tests, which I did not re-time.

The displaced `Apply()` fix is guarded by a source-order test only; the rest of its proof is the captures.

SDK 10.0.405 is pinned and only 10.0.404 is installed, so everything ran through a wrapper outside the repository.

## Decisions for you

1. **Low detail (also `--soft off`, VR and the browser).** These have no depth target. Full-resolution volumes keep the
   old centre-plane cut-out. Half-resolution volumes have no occlusion at all and show through hulls (4417 pixels on the
   rock at 0.8 s, same before and after). The fix is to run the depth pass while a raymarched blast is live. That adds a
   geometry pass to the cheapest setting, so I left it.
2. **Enhanced tier.** Causes 3 and 4 also affect Enhanced smoke, whose soft edges fade against the wrong depth. The brief
   asked for identical frames, so I left it. To fix it, make `trueDepth` true in `Game1.Rendering.cs` for every tier,
   then review how the smoke looks.
3. **Displaced blasts look bigger.** Every sub-volume now draws, where before they were stacked on one spot. In open
   space at 2 s a fighter blast lights 44,850 pixels, up from 9,697. Size and timing constants are unchanged, but it is
   worth a look before release.

Also on this tier, lens-flare occlusion reads the same target and now gets real depth. I did not capture it. Separately,
the placeholder rock used when artwork is missing renders inside out; I left that alone.

## Reproduce

From the repository root after a solution build, with `SDL_VIDEODRIVER=offscreen ALSOFT_DRIVERS=null`:

```
dotnet build tools/fx1-ejecta-proof/fx1-ejecta-proof.csproj
P=tools/fx1-ejecta-proof/bin/Debug/net10.0/fx1-ejecta-proof.dll
dotnet $P occlude raymarch rock inside 3 auto out      # or displaced|native|enhanced, station, behind, full
dotnet $P occlude raymarch rock behind 3 auto out on   # ejecta on; add a detail level (Low|Medium|High) after it
```
