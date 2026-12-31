# Custom Shaders — toolchain & usage (P547)

The game ships two custom effects (plus the linear-depth pass that powers soft
particles), compiled from `.fx` sources with MonoGame's official `mgfxc`, and
loaded at RUNTIME from committed bytecode — so building AND running the game
never needs a shader compiler.

| Shader | Purpose |
|---|---|
| `Bloom.fx` | Thresholded bloom: bright-pass → separable Gaussian → additive composite. |
| `SoftParticle.fx` | Depth-fade for the ENHANCED smoke (P546): fade each puff where it meets the scene's linear depth. |
| `VolumetricNear.fx` | Raymarched explosions with the ejecta flag on (FX2): light and extinction by path length; its noise is a texture (HX1). |
| `SmokeUpscale.fx` | Brings screen-filling explosion smoke, drawn at a quarter of the resolution, back to the full picture along the scene's depth (HX1). |
| `TonemapGrain.fx` | The output pass `Tonemap.fx` plus still, fine grain against banding; used with `--sky procedural` only (SK1). |
| `AlephLook.fx` | The aleph looks A, B and C (AL1): one camera-facing quad, the shape traced per pixel. |
| `ShotLook.fx` | The shot looks A and B (FX4): one quad per shot, the streak, ring or ball traced per pixel in the shot's own space. Also the laser cannon's bolt and flash (FX5). |
| `BoosterPlume.fx` | The booster looks A and B (BP1): the flame in each nozzle, walked along the view ray through a six-sided tube, and the smoke behind it on cards lit by the sector's light. One technique per look, one simple flame for Low effects and small flames. |
| `ModelLamp.fx` | The looks A and B for the lights of ships, probes and stations (NL1): technique `Lamps` draws one quad per light, `Pool` the light it throws on the hull behind it. |
| `ShieldHit.fx` | The shield hit looks A and B (FX3): a curved patch on the ship's shield shape, one technique per look; it reads the scene's depth, so that the light fades where the shield dips into the hull. |
| `NativePbrSun.fx` | The `NativePbr.fx` techniques plus a bright rim on surfaces seen against the sun; used with the new sun only (SU1). |
| `Planet.fx` | The sector's planet (SK3B): ground, water, night glow, clouds with shadow and air along the view ray, one technique per world. |
| `SkyRock.fx` | The large rocks that circle a planet in the sky, with craters from a cube map the client makes itself (`PlanetGroup.cs`, `SkyRockGround.cs`). |
| `PlanetRust.fx` | `Planet.fx` built for Rust (SK3D): its storm's lightning, thin dust and the glint of salt, which the first three worlds do not have. |
| `PlanetShatter.fx` | Shatter (SK3D): ground without air, walked through the height map, with relief shadows; and its ring, in two parts. |
| `LinearDepth.fx` | Renders opaque scene geometry (ships/asteroids/stations) into an RGBA8 linear-depth target the soft-particle shader samples. |

Sources: `src/Allegiance.ClientCore.Game/Shaders/*.fx` (documentation / the
rebuild input).
Compiled bytecode: `src/Allegiance.ClientCore.MonoGame/Content/Shaders/*.ogl.mgfxo`
(committed, shipped with DesktopGL and Android).

---

## Build / rebuild the shaders

```
scripts/build-shaders.sh
```

This compiles every `*.fx` in `src/Allegiance.ClientCore.Game/Shaders/` to a
`.ogl.mgfxo` in `src/Allegiance.ClientCore.MonoGame/Content/Shaders/` using the
OpenGL profile (serves **DesktopGL AND Android**), and writes a
`<stem>.fx.sha256` source-hash record next to each bytecode file.

Requirements (fail-fast with pointers to the setup below):

1. **`mgfxc`** — `dotnet tool install -g dotnet-mgfxc`
2. **`MGFXC_WINE_PATH`** — the Wine prefix holding the Windows .NET SDK +
   `d3dcompiler_47` (see "The Wine toolchain").
3. Wine 10+ (mgfxc shells out to `wine64 dotnet c:\fxccs.dll`).

Run `scripts/build-shaders.sh` and it prints each `fx -> mgfxo` with a byte
count, or fails with a clear "point at the setup steps" message.

### Without a shader compiler

`VolumetricNear.ogl.mgfxo` (FX2) was not compiled from its `.fx`. An OpenGL `.mgfxo` contains GLSL
text, so `tools/fx2-near-shader/derive.py` rewrites the few differing expressions in the committed
`Volumetric.ogl.mgfxo`. `derive.py --check` confirms the committed file. Running
`scripts/build-shaders.sh` where `mgfxc` is installed replaces it with a normal build.

The worn techniques of `NativePbr.ogl.mgfxo` (DW1) were not compiled from `NativePbr.fx` either.
`tools/dw1-worn-shader/derive.py` translates that section to GLSL and appends it; the stock techniques stay
byte-identical, and `--check` confirms the file. The browser's `NativePbr.xnb` does not have the worn
techniques yet, so the browser draws no damage wear.

`TonemapGrain.ogl.mgfxo` (SK1) is `Tonemap.ogl.mgfxo` with the grain added to its GLSL by
`tools/sk1-grain-shader/derive.py` (`--check` confirms the file).
`AlephLook.ogl.mgfxo` (AL1) was not compiled from its `.fx`. `tools/al1-aleph-shader/derive.py` translates the source to GLSL
and writes the container; `--check` confirms the file. There is no browser form: the browser draws the simple meshes.
`ShotLook.ogl.mgfxo` (FX4) is made the same way by `tools/fx4-shot-shader/derive.py`, also with `--check`. There is no browser form.
`BoosterPlume.ogl.mgfxo` (BP1) is made the same way by `tools/bp1-booster-shader/derive.py`, also with `--check`. There is no browser form.
`ModelLamp.ogl.mgfxo` (NL1) is made the same way by `tools/nl1-lamp-shader/derive.py`, also with `--check`. There is no browser form: the browser draws the classic spot.
`ShieldHit.ogl.mgfxo` (FX3) is made the same way by `tools/fx3-shield-shader/derive.py` (`--check` confirms the file); its vertex
shader is written in the script by hand. There is no browser form: the browser draws the classic flash.

`NativePbrSun.ogl.mgfxo` (SU1) is made from the GLSL in `NativePbr.ogl.mgfxo` by `tools/su1-rim-shader/derive.py`; `--check`
confirms the file. Run it again after every change of `NativePbr.ogl.mgfxo`. The stock file is not touched.

`NativePbrSky.ogl.mgfxo` (SK2) is made the same way by `tools/sk2-sky-shader/derive.py`. It holds the sun shader's hull lighting
with the `#ifdef SKY_LIGHT` lines of `NativePbr.fx` switched on; the stock and sun shaders are built without them. Run it again after
every change of `NativePbr.ogl.mgfxo` or `NativePbrSun.fx`.

`Planet.ogl.mgfxo` (SK3B) was not compiled from its `.fx`. `tools/planet-shader/derive.py` translates the source to GLSL and writes
the container; `--check` confirms the file. It reads cube maps at a chosen mip level: `GL_ARB_shader_texture_lod` on the desktop,
`GL_EXT_shader_texture_lod` in OpenGL ES. There is no browser form.
The script makes `PlanetRust.ogl.mgfxo` and `PlanetShatter.ogl.mgfxo` (SK3D) too, and follows their `#include` and `#ifdef` lines.
`PlanetShown.fxh` holds the tone curve they share. The staleness record covers the `.fx` only; `--check` also covers what it includes.

An effect's cache key is bytes 6–9 of the file. A modified copy needs a new key, or MonoGame returns the
effect it already loaded.

### Staleness guard

Each committed `.mgfxo` must match its `.fx` source hash (or be rebuilt). This
is enforced by the unit test
`P547ShaderTests.Mgfxo_staleness_each_committed_shader_matches_its_source_hash`:
if you EDIT a `.fx` and don't rebuild, the committed `.fx.sha256` no longer
matches and CI fails. (Hash-based rather than mtime-based because a fresh git
checkout collapses all mtimes to checkout time.)

---

## The Wine toolchain (Domingo's workstation)

Installed on 2026-10-05 by Domingo. Wine 10 + MonoGame's official
`net8_mgfxc_wine_setup.sh`, prefix `~/.winemonogame`.

Verified working commands (both DesktopGL and Android use `/Profile:OpenGL`):

```
MGFXC_WINE_PATH=$HOME/.winemonogame WINEDEBUG=-all \
  ~/.dotnet/tools/mgfxc Bloom.fx Bloom.ogl.mgfxo /Profile:OpenGL
```

The prefix needs the Windows .NET SDK (`8.0.401`) and `d3dcompiler_47.dll`,
which the setup script provisions. `MGFXC_WINE_PATH` is also exported in
`~/.profile`.

For KNI's browser shader compiler, build the runner with Linux .NET and run
the resulting assembly under Windows .NET in Wine; running the .NET build CLI
under Wine crashes on the measured workstation. The complete recipe and
matrix are in `tools/p1083-kni-shaders/README.md` and
`docs/reports/BROWSER_SHADERS_KNI_P1083B.md`.

## GL / MojoShader limits (why the OpenGL profile, why set every parameter)

- DesktopGL and Android both execute the OpenGL profile through **MojoShader**,
  which is limited to `vs_3_0`/`ps_3_0` — no SM4/5. The `.fx` files declare
  `#define VS_SHADERMODEL vs_3_0` / `PS_SHADERMODEL ps_3_0`.
- **A matrix read only by one column is misread.** If a shader uses only the z of
  `mul(pos, WorldView)`, MojoShader keeps one register and MonoGame fills it with the
  matrix's FIRST column, so the shader gets view x. Upload it through
  `LinearDepth.DepthWorldView(..., trueDepth: true)` (VX1). `LinearDepth.fx`, `SoftParticle.fx`
  and `Volumetric.fx` are all affected.
- **`VPOS` is `gl_FragCoord`.** On the backbuffer it counts rows from the bottom, in a render
  target from the top. Use `DepthTextureBinding.InvViewport` / `WrapDepthSampler` (VX1).
- **Effect parameter defaults do not work on GL.** Every parameter must be set
  from code each frame. The renderers do this explicitly:
  - `SoftParticleRenderer` sets `WorldView, WorldViewProj, InvViewportSize,
    Near, InvRange, SoftnessInv, Texture, DepthTexture`;
  - the depth pass (`AsteroidRenderer/StationRenderer/ShipRenderer.DrawDepth`)
    sets `WorldView, WorldViewProj, Near, InvRange`;
  - `BloomPostProcessor` sets `TexelSize, Threshold, BloomScale, Direction,
    SceneTexture`.
  A unit test (`P547ShaderTests.Every_effect_parameter_is_set_from_code`)
  parses each `.fx`'s declared top-level uniforms and asserts they exactly
  match what the renderers set, so nobody can slip in a parameter the code
  forgets to set.
- The backbuffer's depth buffer cannot be sampled on OpenGL, so the scene's
  linear depth is rendered into its **own RGBA8 RenderTarget2D** (`LinearDepth
  .fx`) — `SurfaceFormat.Color` is universally supported on GLES/Android,
  whereas `Single`/`HalfSingle` targets are not guaranteed. Linear depth is
  packed into 32 bits with the Valve float-RGBA encoding (see
  `Rendering/LinearDepth.cs`, self-consistent with the shaders).

## Shipping & runtime loading

- DesktopGL: the MonoGame csproj copies `Content/Shaders/*` (the `.ogl.mgfxo`
  bytecode + the `.fx.sha256` staleness records) into the output `Content/`.
- Android: `scripts/pack-android-assets.sh` copies the compiled DesktopGL
  `Content/` (including `Content/Shaders/`) into `Assets/Content/`, so the same
  `TitleContainer` path resolves inside the APK.
- Runtime: `Rendering.ShaderAssetCache` loads a committed `.mgfxo` via
  `TitleContainer.OpenStream → new Effect(gd, bytes)`, caches the result (incl.
  null), and logs a failure exactly once so callers degrade gracefully:
  soft particles → near-fade-only; bloom → off. It never throws.
- `Rendering.VfxPostProcessor` owns the depth/scene render targets and the
  soft-particle + bloom effects; its `SetSize` keeps targets in step with the
  window on resize.

## Toggles

- Soft particles: default ON in Enhanced; `--soft off` disables; absent in
  Native. Falls back to near-fade-only if the shader/target is unavailable.
- Bloom: default OFF; `--bloom on` enables (a look toggle; thresholded so dense
  combat stays ≤ ~20% blown-out). HUD/SpriteBatch UI draws AFTER the bloom
  composite so it never blooms.

See `docs/reports/P547_SHADERS_SOFT_PARTICLES_BLOOM.md` for the design, the
headless proof numbers, cost, and the Android result.
