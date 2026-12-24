# SU1: a new sun for each sector

![A view like the target](docs/reports/SU1_assets/01-view-like-the-target.jpg)

The real client at 1920x1080 with a remodelled fighter, station and rocks, on software rendering.

## What a player sees

- **How to turn it on:** options menu, Visuals page, **New sun**, or start with `--visuals space.sun=on`. It works with the new sky (`--sky procedural`) and the black sky. **It is off by default.** With it off, nothing changes.
- **A real sun.** It has a burning core and a wide, soft glow in the colour of the sector's light, instead of a small white dot.
- **Things can hide it.** When a station, a rock, another ship or your own ship moves in front, the glow shrinks with the covered part and comes back at the edge.
- **Bright edges.** Ships, stations and rocks between you and the sun get a thin bright rim. This needs HD lighting; the classic models do not get it.
- **Every sector has its own sun:** large and gold, small and blue-white, warm white, or dim and red. Everybody sees the same one. It stands where the light on the ships comes from, as before.
- **Sun glare** on the same page: **off** (the disc only), **low** or **normal**. Turning towards the sun never flashes the whole screen.
- **Aiming at the sun:** a soft dark spot appears behind the crosshair, target box and markers, so they stay readable.

| | |
|---|---|
| **Clip, 7 seconds:** a slow turn past the sun, a rock passes in front | [13](docs/reports/SU1_assets/13-turn-past-the-sun.mp4) |
| The four agreed views, new sun off and on | [02](docs/reports/SU1_assets/02-four-views-off-and-on.jpg) |
| Four different suns | [03](docs/reports/SU1_assets/03-four-suns.jpg) |
| Outside the picture, at its edge, in the middle | [04](docs/reports/SU1_assets/04-outside-edge-middle.jpg) |
| A station covers the sun in four steps | [05](docs/reports/SU1_assets/05-station-covers-the-sun.jpg) |
| Asteroids against the light | [06](docs/reports/SU1_assets/06-asteroids-against-the-light.jpg) |
| The HUD over the sun | [Classic](docs/reports/SU1_assets/07-hud-classic.jpg), [Modern](docs/reports/SU1_assets/08-hud-modern.jpg) |
| HDR scene on and off | [09](docs/reports/SU1_assets/09-hdr-on-and-off.jpg) |
| The three glare settings | [10](docs/reports/SU1_assets/10-glare-setting.jpg) |
| The black sky with the new sun | [11](docs/reports/SU1_assets/11-black-sky.jpg) |
| An 800x600 window | [12](docs/reports/SU1_assets/12-small-window.jpg) |

**Next to the target:** the core, the size of the glow and the way it fades to black on the far side are close. Still different: our glow is a little browner and more even, there are far fewer small rocks, and the shaded sides of ships and stations are bluer, because native lights them with a blue second light.

## Can you still see an enemy?

One fighter, golden sun, new sky, 1920x1080. Each cell is **old sun → new sun**. The first number is the brightness contrast of the fighter's clearest tenth (1 = none). The second is the typical colour difference from what is behind it (0 = none).

| Angle from the sun | 250 m | 800 m | 2000 m |
|---|---|---|---|
| 0° | 15.3 / 0.13 → 17.0 / 0.72 | 16.3 / 0.74 → 16.7 / 0.72 | 16.6 / 0.75 → 16.4 / 0.75 |
| 3° | 1.3 / 0.10 → 13.3 / 0.54 | 1.2 / 0.09 → 10.9 / 0.56 | 1.2 / 0.09 → 10.4 / 0.58 |
| 6° | 1.3 / 0.22 → 2.0 / 0.16 | 1.3 / 0.21 → 2.1 / 0.17 | 1.2 / 0.20 → 2.1 / 0.19 |
| 12° | 1.3 / 0.22 → **1.6 / 0.08** | 1.3 / 0.21 → **1.6 / 0.09** | 1.2 / 0.21 → **1.3 / 0.09** |
| 25° | 1.3 / 0.23 → **1.3 / 0.05** | 1.3 / 0.22 → **1.3 / 0.06** | 1.2 / 0.21 → **1.6 / 0.06** |

- **Close to the sun a fighter is easier to see than before.** It is a dark shape in front of a bright glow.
- **Between about 12° and 25° it is harder.** Its clearest parts stand out as much as before, but the shaded body differs less from the glow behind it. This is the small advantage of attacking out of the sun. Glare **low** halves the glow and **off** removes it.
- The table holds for Classic and Modern: the HUD is drawn afterwards and does not change the ship.

**HUD marks within 10° of the sun**, colour difference from what is around them:

| | Weakest tenth | Weakest quarter | Typical |
|---|---|---|---|
| Classic, old → new | 0.19 → 0.11 | 0.25 → 0.15 | 0.41 → 0.27 |
| Modern, old → new | 0.13 → 0.06 | 0.18 → 0.09 | 0.32 → 0.19 |

All marks can still be seen, but less strongly than on black. The weakest are the faded name labels of far ships in Modern.

**Limits, checked for every sector of the shipped maps:** the core is at most 3° in radius, the light over the scene adds at most 7% and a rim is at most 65% bright. From 12° outward, sky and sun together stay inside SK1's readability limits.

**Cloaked ships** get no rim, and the glow does not shrink behind them, so the sun never shows that something invisible is there. The server does not send ships you cannot detect. A cloaked ship that you *can* detect stands out more in front of the glow than on black, as in front of any bright background.

Drawing only: detection, targeting and bots are unchanged.

## How it works

1. **Which sun.** `SunLook` reads only SK1's sector description. The light colour decides which kinds fit (a red light never gets a blue sun); the sector's seed picks among those and sets the size.
2. **In the sky:** core, halo and wide glow. The core is 8 times brighter than white, so the output curve gives it a soft edge. Without HDR it is cut to white and the halo carries the colour.
3. **What covers it.** Whatever is near the line to the sun is drawn as a black shape into a 32x32 picture. The graphics card averages that to one texel, and the glow is multiplied by it. Nothing is read back, so nothing waits. The value follows changes in about 0.1 s, so small rocks do not make it flicker.
4. **Over the scene:** a weak veil of light, only when the cover test ran.
5. **Rims:** `NativePbrSun.fx`. The strength depends on angles only, so near and far models get the same. Full within 15° of the sun, gone at 45°.

**Where the test is missing** (no linear-depth shader), the disc is still covered by what is drawn over it. The halo and wide glow stay in the sky behind the objects, and the veil is left out so that no light shines through a station.

**Cheaper form** (browser, and **Effects detail** Low): disc and halo only, without wide glow, veil, cover test or rims.

**Aleph glimpse:** shows the destination's sun with its halo only, faded out before the edge of the opening. The flag and the glare setting are part of the cache signature.

Native sources: light direction `Allegiance/src/WinTrek/WinTrek.cpp:3614-3617, 3639`; light colour `Allegiance/src/Igc/clusterIGC.h:311`; ambient light `clusterIGC.h:326-334`. The native flare is eight additive pictures (`Allegiance/src/effect/efimage.cpp:600-613`), shown whenever the light's direction is inside the view, with no test of what covers it (`efimage.cpp:704-749`).

## Rejected on the way

| Tried | Why not |
|---|---|
| Core 2.4 times white, strongly coloured | A flat yellow plate: the output curve keeps the hue. Now 8 times and nearly white |
| "Screen" blending for the glow in the sky | Turned the middle cyan over an HDR core. Now added; "screen" is used only for the veil |
| Core tint 0.22 and 0.65 | A greyish halo, and the plate again. Now 0.35 |
| Wide glow 0.27 | Too bright behind hulls. Now 0.21 at most, and weaker in sectors with dim light |
| Rims up to 40° away, narrow and weaker | Hardly visible |
| Dark spot behind the HUD marks: larger, stronger, drawn after the marks | Dimmed the marks too |
| No dark spot | The white Classic crosshair vanished on the core: Classic adds its marks to the picture, as native does |
| Streaks and lens ghosts | Not in the target, and they cover the view |
| Hiding by occlusion query or depth readback | Yes-or-no answers that come late, or waiting for the card |

**A bug found in the last round:** the strength of the wide glow depended on the frame rate. At 60 frames a second it would have been about half as strong, and it would have flickered with the frame time. It showed as a jump between the first two pictures of the clip. It is fixed, the OpenGL check now covers 15 to 240 frames a second, and all pictures and contrast numbers here were taken again afterwards.

## Cost

Median time of a whole frame with the sun in the middle of the view. **This is software rendering, so the numbers only compare.** Two runs each, other work was running on the machine.

| | New sun off | New sun on |
|---|---|---|
| 1920x1080, sky and sun | 9.1 and 15.9 ms | 17.2 and 17.8 ms |
| 3840x2160, sky and sun | 27.4 and 35.0 ms | 65.9 and 71.9 ms |
| 1920x1080, 200 ships in view | 690 and 700 ms | 715 and 729 ms |
| 3840x2160, 200 ships in view | 784 and 934 ms | 783 and 946 ms |

The extra cost is mostly the glow, which fills the screen; that is what a software renderer is slowest at. With 200 ships, the difference at 4K is smaller than the noise. Turning the sun on allocates nothing per frame.

**Light shafts** would not be cheap with this. The cover test gives one number for the whole sun. Shafts need to know for every pixel what stands between it and the sun: a mask of the scene and a blur towards the sun over the full screen.

## Checks

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| All 264 tool projects | 0 warnings, 0 errors. Built as **one generated solution** instead of with `tools/build-tools.sh`, which builds them one after the other and was stopped after 75 projects to save time; none had failed |
| New tests (`SunTests`), three times alone | 17 of 17 each time |
| Fast suite, once | 20,250 tests; **the runner reports FAIL**: 5 failed tests, listed below, and 51 slower than its 10 s limit (load 90 to 105 on 16 cores; not rerun) |
| OpenGL check, software renderer (`sun check`) and all sector limits | pass |
| SK1's own check with the real client | pass |
| Glossary links, port additions, parity table, both derived shaders | pass |
| `publish-guard.sh` | not run: it reads commits and there are none. Its patterns for secrets, emails and home paths were searched for in the changed files: nothing found |

The failed tests:

| Test | Alone | |
|---|---|---|
| `P1091HudOverlapTests`, 1920 Classic and Modern | not rerun | Known: same picture hashes as in `docs/TEST_FLAKES.md` |
| `Hud12bReviewFixTests.HUD_formatted_readouts_allocate_nothing_in_steady_state` | passes 3 of 3 | Known under load |
| `ProbeCombatLiveTests.Lethal_hit_kills_probe...` | passes 3 of 3 | Known under load |
| `P1100RenderSnapshotTests` classic | passes 3 of 3 | Known test, but a **new message** (the recorded HUD commands differ). Added to the ledger |

One quarantined test (`CrossSideCombatVisibilityLiveTests`) failed and passed on the automatic retry.

## Differences from the brief

- `docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no entry for SU1; the brief was followed.
- Rims exist only on the HD lighting path. The classic models are drawn by a fixed MonoGame effect without room for them.
- Flag off was compared with a build of the unchanged base. Black, native and HD: 0 pixels differ. New sky: 0 pixels in 7 of 8 views. The eighth view contains rocks the server places at random; two runs of the base differ there just as much.
- The cockpit interior does not count as a cover, and the veil lies behind it.

## What still needs a person

1. **Judge the look and decide about the default.** It stays off until then.
2. **Frame times on a real graphics card,** at 3840x2160 and with bloom and antialiasing.
3. **12° to 25° from the sun:** play a few fights and decide whether the small disadvantage is acceptable.
4. **Android, the browser and a VR headset** were not looked at. The browser code compiles and has its boundary test; VR draws no dark spots behind the marks.
