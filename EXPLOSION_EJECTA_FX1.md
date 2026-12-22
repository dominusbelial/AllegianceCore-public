# FX1 — Explosion ejecta: sparks, smoke and debris on the Volumetric tier

Explosions on the Volumetric tier can now throw out sparks, smoke streamers and tumbling, partly burning
debris, with both techniques. The feature is behind `visuals.explosions.ejecta`, **default off**. The fireball,
shock ring, timing and size are unchanged. Turn it on with `--visuals explosions.ejecta=on` or **J** on
Options → Visuals.

## What it looks like

Medium detail (the default), 960×540, at 0.1 / 0.3 / 0.8 / 2 / 4 s after the blast. The fighter is 260 units
away and the capital ship 1300. The player's own ship and its red engine glow are at the centre.

| | Flag on | Flag off |
| --- | --- | --- |
| Raymarched, fighter | ![](docs/reports/FX1_assets/raymarch-fighter-on-strip.jpg) | ![](docs/reports/FX1_assets/raymarch-fighter-off-strip.jpg) |
| Raymarched, capital | ![](docs/reports/FX1_assets/raymarch-capital-on-strip.jpg) | ![](docs/reports/FX1_assets/raymarch-capital-off-strip.jpg) |
| Displaced, fighter | ![](docs/reports/FX1_assets/displaced-fighter-on-strip.jpg) | ![](docs/reports/FX1_assets/displaced-fighter-off-strip.jpg) |
| Displaced, capital | ![](docs/reports/FX1_assets/displaced-capital-on-strip.jpg) | ![](docs/reports/FX1_assets/displaced-capital-off-strip.jpg) |

Full-size stills: [capital, raymarched, 0.8 s](docs/reports/FX1_assets/raymarch-capital-on-0.8s.png) and
[fighter, displaced, 2 s](docs/reports/FX1_assets/displaced-fighter-on-2.0s.png).

What I see in them:

- **0.1–0.3 s:** a clear radial burst of white-to-orange streaks, well outside the fireball. The first puffs
  are lit orange by the fire.
- **0.8 s:** smoke leaves in several streamers. Burning chunks lead short ember and smoke trails.
  Grey plates are visible on the capital ship and small on the fighter.
- **2 s:** the smoke has cooled to dark grey and spread; a couple of chunks still burn.
- **4 s:** only faint smoke remains around the fireball.

Weak points:

- Individual puffs are still recognisable inside a streamer, mostly on the displaced technique, where no
  glowing volume hides them.
- Smoke is dark against black space, because it uses the sector light.
- Smoke is cut off in a straight line near the top of the frame and dimmed near the bottom. Those are the
  benchmark mode's text bars, which the capture tool runs under; the flag-off frames have them too.

## How it works

- `Rendering/ExplosionEjecta.cs` stores one *burst* per blast. Each particle is computed from the burst's seed,
  its index and the blast's age, so nothing depends on frame rate. The seed comes from the blast's category,
  position and velocity (explosions have no id on the wire).
- Particles inherit the blast's velocity. Bursts outlive the explosion entity, since smoke outlasts the fireball.
- `Rendering/ExplosionEjectaRenderer.cs` draws smoke beyond the blast centre before the fireball, and everything
  else after it.
- `Game1.ExplosionEjecta.cs` applies the flag and tier rule. With the flag off no ejecta object exists.

High-detail counts per blast (Medium ×0.6, Low ×0.3). Speeds scale with the length scale.

| Category | Length scale | Sparks | Smoke | Debris | Of which burning |
| --- | --- | --- | --- | --- | --- |
| Missile | 5 | 16 | – | – | – |
| Mine | 25 | 36 | – | – | – |
| Fighter | 35 | 110 | 36 | 18 | 4 |
| Asteroid | 150 | 40 | 40 | 36 | – |
| Capital ship | 165 | 170 | 54 | 30 | 7 |
| Small station | 180 | 210 | 64 | 38 | 9 |
| Large station | 350 | 260 | 78 | 50 | 12 |

Hard per-frame caps at High are 1200 sparks, 300 smoke puffs and 400 debris, scaled the same way. When a cap
bites, every visible blast is thinned by the same share.

## Verification

| Check | Result |
| --- | --- |
| Flag off vs the base commit | 20 of 20 frames byte-identical (2 techniques × 2 ships × 5 ages) |
| Flag on, same scene twice | 5 of 5 frames byte-identical (raymarched fighter) |
| Solution build | 0 warnings, 0 errors |
| New tests, 3× alone | 17 of 17 each time |
| Tool projects | 222 of 222 build, 0 warnings |
| Fast suite, once | **FAIL**: 18,102 cases, 5 failed, 7 not executed, 8 over the time limit; see below |

The tests cover counts per category, caps with 100 and 3000 blasts, determinism, inherited velocity, burst
lifetime, sector and range limits, and flag off creating nothing.

### Fast suite failures

| Test | Cause | Status |
| --- | --- | --- |
| `RendererDisposalGuardTests.Every_disposable_renderer_field…` | Mine: the new renderer was disposed but not listed in the guard's registry | Fixed, passes |
| `P1047CompileBoundaryTests.Evaluated_browser_compile_set…` | Runs `dotnet msbuild` in the worktree, which hits the SDK pin | Passes through the wrapper |
| `P1091HudOverlapTests.Painted_mount_rows…` 1920 Classic and Modern | Ledgered image-hash mismatch, same hashes as the ledger | Also fails on the base commit |
| `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` | Server mining test; FX1 changes only client code | Ledgered flake; passes 3 of 3 alone |

The suite was run once, as the brief asks, so it has not been repeated since the registry fix. After that fix I
reran the affected client tests (46 of 46). The eight tests over the 11.9 s limit are server, bot and loadout
tests that this change does not touch.

### Frame time

**These are software-rendered numbers** (llvmpipe; this machine has no GPU). They show relative cost, not what a
player will see. Source: the client's perf CSV, 960×540, Medium detail, 168 frames per row (two runs of 84,
covering the first 4.2 s). One blast in ten is a capital ship, the rest are fighters.

| Technique | Blasts | Mean off → on (ms) | p95 off → on (ms) | Added mean |
| --- | --- | --- | --- | --- |
| Raymarched | 1 | 10.68 → 11.24 | 15.01 → 16.36 | +0.56 |
| Raymarched | 20 | 20.18 → 21.34 | 24.78 → 26.28 | +1.16 |
| Raymarched | 100 | 21.97 → 24.33 | 27.03 → 30.68 | +2.36 |
| Displaced | 1 | 2.69 → 3.16 | 3.71 → 3.99 | +0.47 |
| Displaced | 20 | 11.31 → 13.01 | 16.19 → 17.19 | +1.70 |
| Displaced | 100 | 11.13 → 13.09 | 17.60 → 19.34 | +1.96 |

Going from 20 to 100 blasts adds little, because the caps hold. Ejecta add up to about 105 draw calls,
mostly smoke, which needs one call per animation frame in use.

## Things to know

- **SDK pin.** `global.json` pins SDK 10.0.405 and only 10.0.404 is installed in `~/.dotnet`. I built and tested
  with 10.0.404 through a scratch wrapper outside the repo that starts `~/.dotnet/dotnet` from another directory.
  Nothing was installed and `global.json` is untouched. CI will be the first run on the pinned SDK.
- **Tools build.** I stopped `tools/build-tools.sh` after 34 projects and built the other 188 with the same
  command, six at a time, to save time.
- **Probes.** The brief asks for sparks only. A probe shares the fighter's category on the wire (`igc.h:40-41`),
  but this server sends no probe explosion. If it ever does, a probe would get the full fighter ejecta.
- **`ParticleDensityBudget` is not a hard cap by itself.** When full, `TryAdmit` returns true and expects the
  caller to drop an older particle. `EnhancedSmokeField` does not, so its 320-puff limit is not enforced today.
  The ejecta refuse new particles when full instead. I left the existing behaviour alone.
- **Shared code touched**, with unchanged defaults: `EnhancedSmokeField` accepts another smoke film and a
  per-puff glow, `ParticleBillboardBatcher.DrawAxisQuads` accepts a blend state, and the
  `ALLEGIANCE_VOL_PROOF` hook now reuses its explosion objects.
- **Browser client.** It shares the flag table, so the flag can be set there but has no effect.

## Reproduce

From the repository root after a solution build, with `SDL_VIDEODRIVER=offscreen ALSOFT_DRIVERS=null`:

```
dotnet build tools/fx1-ejecta-proof/fx1-ejecta-proof.csproj
P=tools/fx1-ejecta-proof/bin/Debug/net10.0/fx1-ejecta-proof.dll
dotnet $P capture raymarch 3 260 on out     # category 3 = fighter, 4 = capital; or "displaced", "off"
dotnet $P perf displaced 100 on perf.csv
```
