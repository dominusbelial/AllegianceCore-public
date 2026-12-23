# FX2 — Explosion ejecta tuned to the reference, and sharper close blasts

With `visuals.explosions.ejecta` on, a blast now throws long white-hot streaks and a dense spray of orange embers, and
billows lit smoke. Raymarched fireballs have real depth instead of looking like stacked flat discs. With the flag off,
frames are byte-identical to the base. At 100 blasts the cost is the same or lower than FX1.

**Two limits to know about:**

- **Close blasts are at full resolution only part of the time at 1080p and above.** See "Close-range detail" and
  decision 1.
- **The new shader was not compiled from its source.** This machine has no shader compiler. See decision 2.

## What it looks like

Medium detail, 960×540, at 0.1 / 0.3 / 0.8 / 2 / 4 s. "Near" means the blast covers about half the frame height. The
player's ship and its red engine glow are at the centre.

| | Before (FX1 + VX1) | After |
| --- | --- | --- |
| Raymarched fighter, near | ![](docs/reports/FX2_assets/raymarch-fighter-near-before.jpg) | ![](docs/reports/FX2_assets/raymarch-fighter-near-after.jpg) |
| Raymarched capital, near | ![](docs/reports/FX2_assets/raymarch-capital-near-before.jpg) | ![](docs/reports/FX2_assets/raymarch-capital-near-after.jpg) |
| Displaced fighter, near | ![](docs/reports/FX2_assets/displaced-fighter-near-before.jpg) | ![](docs/reports/FX2_assets/displaced-fighter-near-after.jpg) |
| Displaced capital, near | ![](docs/reports/FX2_assets/displaced-capital-near-before.jpg) | ![](docs/reports/FX2_assets/displaced-capital-near-after.jpg) |
| Raymarched fighter, 260 units | ![](docs/reports/FX2_assets/raymarch-fighter-far-before.jpg) | ![](docs/reports/FX2_assets/raymarch-fighter-far-after.jpg) |
| Raymarched capital, 1300 units | ![](docs/reports/FX2_assets/raymarch-capital-far-before.jpg) | ![](docs/reports/FX2_assets/raymarch-capital-far-after.jpg) |
| Displaced fighter, 260 units | ![](docs/reports/FX2_assets/displaced-fighter-far-before.jpg) | ![](docs/reports/FX2_assets/displaced-fighter-far-after.jpg) |
| Displaced capital, 1300 units | ![](docs/reports/FX2_assets/displaced-capital-far-before.jpg) | ![](docs/reports/FX2_assets/displaced-capital-far-after.jpg) |

Capital ship, near, 0.3 s, before and after:

![](docs/reports/FX2_assets/capital-near-0.3s-before.png)
![](docs/reports/FX2_assets/capital-near-0.3s-after.png)

A blast against a rock, 0.8 s, before and after. This is the flat look VX1 noted:

![](docs/reports/FX2_assets/hull-before.png)
![](docs/reports/FX2_assets/hull-after.png)

I had the brief's description of the reference, not the images. Against that description:

| Reference | What I see now |
| --- | --- |
| Dozens of long, fast, hot streaks, several hull lengths out | Yes at 0.1 s: white-hot heads fading to orange tails, the longest crossing a quarter of the screen. By 0.3 s they are shorter and orange |
| Dense spray of small orange embers | Yes, densest at 0.3–0.8 s, with some still drifting at 2 s |
| Dense, lit, billowing smoke right after the flash | Yes from 0.1 s, with ragged edges and no visible discs. It is orange-brown near the fire and grey further out |
| Embers flying through the smoke | Yes at 0.3–0.8 s |

Weak points:

- Smoke is still fairly dark against black space, and faint by 4 s.
- On the displaced technique the fireball is an opaque ball that hides much of the smoke, and it stays bright at 4 s.
  FX2 does not change that fireball.
- A streak passing close to the camera is a wide soft blur.
- The straight cuts near the top and bottom are the benchmark mode's text bars, as in FX1.

## What changed

1. **Streaks.** They start at 5–34 hull radii per second and drag stops the fastest about 14 radii out. Each is as long
   as the path it flew in 0.085 s. They are drawn at 2.2× brightness, so they clip to white now and exceed 1 on the HDR target.
2. **Embers.** This is a new population, 260 for a fighter and 400 for a capital ship at High. They live 1–3 s, sway and
   flicker. Streaks, embers and debris trails share the existing cap of 1200.
3. **Smoke.** A fighter has 72 puffs at High (was 36), and the cap is still 300. Three in five form a ball born with the
   flash; the rest follow jets. The four generated puff shapes have noise-eaten edges. Each corner is lit warm towards the
   blast and in the sector's colour elsewhere. All puffs share one texture, so draw calls at 100 blasts drop from about 220 to 120.
4. **Fireball depth (raymarched).** The stock shader spends a fixed opacity per step, so any ray turns opaque within a
   few steps, however short its path. The new `VolumetricNear.fx` makes light and opacity follow the path length. It also
   takes heat from depth and noise, and lets the ball thin out over its smoke tail instead of vanishing at the end.
   Sizes and timing are the same.
5. **Detail policy (raymarched).** Bigger volumes now get more steps, and only the total cost is capped.

## Close-range detail

The old policy measured blasts at twice their real size and gave the largest the least detail. This is what one blast
gets at its first and its busiest stage, worked out from the plan rather than captured:

| One blast | Old, every resolution | New at 540p | New at 1080p, 1440p, 4K |
| --- | --- | --- | --- |
| Half the screen, 0.8 s | half | full | full |
| Half the screen, 2 s | half | full | half |
| Fills the screen, 0.8 s | quarter | full | half |
| Fills the screen, 2 s | quarter | half | quarter |

So close blasts are never at lower resolution than before, and the flash is sharper everywhere. The later stage is not
sharper at 1080p and above, although the new shading still applies. At 2 s nine volumes overlap, and full resolution
would cost about three times the budget.

The displaced technique already draws at full resolution, so nothing changed there.

## Frame time

**Software rendering, no GPU here**, so read these as relative. 960×540, Medium, flag on, 84 frames per run over the
first 4.2 s. Before and after runs alternated. Another job was loading the machine, so "best" takes each frame's fastest
time across the runs.

| Technique | Blasts | Mean before → after (ms) | Best before → after (ms) | Runs each |
| --- | --- | --- | --- | --- |
| Raymarched | 1 | 11.98 → 8.15 | 11.32 → 6.68 | 2 |
| Raymarched | 20 | 27.21 → 26.64 | 24.61 → 23.87 | 4 |
| Raymarched | 100 | 27.98 → 25.95 (**−2.0**) | 26.71 → 24.71 | 2 |
| Displaced | 1 | 3.51 → 3.51 | 2.80 → 3.05 | 2 |
| Displaced | 20 | 22.75 → 22.34 | 20.19 → 16.72 | 2 |
| Displaced | 100 | 15.08 → 15.08 (**0.0**) | 14.64 → 14.21 | 2 |
| Raymarched, one blast filling the screen | 1 | 9.74 → 27.96 (**+18.2**) | 8.73 → 26.20 | 2 |

The limit was +1 ms at 100 blasts, and both techniques meet it. The last row is the price of the extra close-range
detail: a lone blast may spend twice the budget of a crowded scene, fading to the normal budget at five blasts. The
existing frame-time controller still lowers the budget on slow machines. Nothing here says what this costs on a real GPU.

After these runs I changed the budget to count blasts instead of volumes, because 20 blasts had come out 11 ms slower.
The raymarched 20-blast row was measured after that change. The rows with one blast get the same budget either way, and
100 blasts get the same or less, so I did not repeat them.

## Verification

| Check | Result |
| --- | --- |
| Flag off vs base | 20 of 20 frames byte-identical (2 techniques × 2 ships × 5 ages) |
| Flag on, all scenes twice | 40 of 40 frames byte-identical |
| Blast fully behind a rock or station, flag on | At most 5 pixels change on the hull |
| Solution build | 0 warnings, 0 errors |
| New and changed test classes, 3× alone | 36 of 36 each time |
| Tool projects | 223 of 223 build, 0 warnings (same command as `tools/build-tools.sh`, six at a time) |
| Glossary links, `derive.py --check` | OK |
| Fast suite, once | **FAIL**: 18,172 cases, 4 failed, 7 not executed, 10 over the time limit; see below |

New tests cover streak reach and length, ember count and lifetime, smoke density, growth and lighting, puff edges, the
detail policy and its budget, and the shader's constants.

None of the four Fast failures traces to this change:

| Test | Cause | Evidence |
| --- | --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows…` 1920 Classic and Modern | Ledgered image-hash mismatch | Same hashes as the ledger |
| `P1047CompileBoundaryTests.Evaluated_browser_compile_set…` | Hits the SDK pin in the worktree | Passes with this change in a copy without `global.json` |
| `ShopLauncherMountNumberingLiveTests.ShopBuyOrder…` | Ledgered launcher-receipt flake | Passes 3 of 3 alone |

The ten slow tests are bot, server and asteroid-data tests that this change does not touch; I did not re-time them. SDK
10.0.405 is pinned and only 10.0.404 is installed, so everything ran through a wrapper outside the repository.

## Decisions for you

1. **How much a close blast may cost.** `LoneBlastFactor` in `VolumetricNearQuality.cs` is 2. About 5 to 6 would keep a
   half-screen blast at full resolution for its whole life at 1080p and above, for up to three times the raymarch work.
   I kept 2 because I cannot measure a real GPU here. Try it on yours before raising it.
2. **Rebuild the shader where `mgfxc` is installed.** `tools/fx2-near-shader/derive.py` made the compiled file by
   rewriting the matching lines in the stock compiled shader. The `.fx` source has never been through a compiler. Run
   `scripts/build-shaders.sh`, then compare a capture with the ones here. It rebuilds every shader, so keep only
   `VolumetricNear.*` if the others change.

## Reproduce

From the repository root after a solution build, with `SDL_VIDEODRIVER=offscreen ALSOFT_DRIVERS=null`:

```
dotnet build tools/fx1-ejecta-proof/fx1-ejecta-proof.csproj
P=tools/fx1-ejecta-proof/bin/Debug/net10.0/fx1-ejecta-proof.dll
dotnet $P capture raymarch 3 near on out      # 3 = fighter, 4 = capital; or a distance; or "displaced", "off"
dotnet $P perf raymarch 1 on perf.csv near    # one blast filling the screen
dotnet $P occlude raymarch rock inside 3 auto out on
```

Captures reset the frame-time controller every frame, so they show what a machine holding its frame rate would draw.
