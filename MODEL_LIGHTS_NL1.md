# NL1 — the ships' own blinking lights, smoking probes, and two new looks

Every ship, probe and station now shows the lights its original model has. Damaged probes smoke. This is on for everyone.
A new option, `visuals.modelLights.look`, changes how the lights are drawn: `classic` (default until you choose), `a`, `b`.

## What a player sees

![Red sky](docs/reports/NL1_assets/sheet-red-sky.jpg)
![Blue sky](docs/reports/NL1_assets/sheet-blue-sky.jpg)

Each row is one ship, probe or station: near, middle, far, each as today, classic, A, B, at the peak of a flash. "r" is the
distance in radii of the object. The far pictures are enlarged. These use the original models, not the remodels.

- **Before:** every ship had the same three lights: red, green, white. On many hulls they hung beside the ship.
- **Now:** each hull has its own lights, on wing tips, nose, tail and engines. The carrier in the pictures has 82, the first Adv Fighter 4.
- Hulls without lights in the original show none, among them some fighters and scouts.
- Probes with lights blink. A probe at 90 % hull or less smokes, more with more damage, and stops when repaired
  ([picture](docs/reports/NL1_assets/probe-smoke.jpg)).
- Lights vanish when the object is less than 32 pixels in radius, as in the original.

| Look | What it is |
| --- | --- |
| `classic` | The original's flat round spot that grows and shrinks |
| `a` | A small lamp with a bright centre and a soft halo. It glows out after the flash and lights the hull around it |
| `b` | The same with a wider glow, a longer fade and a thin sideways glint up close |

More pictures: [one flash, step by step](docs/reports/NL1_assets/flash-over-time.jpg) ·
[remodelled scout and cruiser](docs/reports/NL1_assets/remodelled-hulls.jpg) ·
[fight, Classic HUD](docs/reports/NL1_assets/fight-classic-hud.jpg) · [fight, Modern HUD](docs/reports/NL1_assets/fight-modern-hud.jpg)

Not in the commit (`.scratch/NL1/deliver/`):

| File | Content |
| --- | --- |
| `pass-classic.mp4`, `pass-a.mp4`, `pass-b.mp4` | A slow pass along the ships, 6 s, 1280x720, about 1.1 MB each |
| `a-close.png`, `b-close.png` | Close-up at 3840x2160 |

## Recommendation: A for playing, B for the trailer

- **A** looks like a real lamp and stays calm. On a fighter 20 radii away it adds less light than classic, so enemies are not easier to find.
- **B** is made for close-ups. In a crowd it adds more than four times the light of classic, which is too much for a big fight.

Light added to a 1280x720 picture, as an average over one blink / at the peak:

| Scene | Classic | A | B |
| --- | --- | --- | --- |
| Fighter at 20 radii | 0.6 / 11.4 | 0.4 / 6.2 | 0.7 / 11.6 |
| Fighter at 12 radii | 1.5 / 30.8 | 2.2 / 34.3 | 4.3 / 63.4 |
| 300 ships in view | 40.7 / 812 | 83.0 / 1,252 | 182.7 / 2,400 |

At 12 radii A is slightly brighter than classic, and in the crowd it adds twice as much. Judge that in a real fight.

## The questions in the brief

**Do two ships of one type blink in step?** Yes, and so does every other type. The original has one clock per model file, shared by
all who use it (`effect/efapp.cpp:672`, `:691`, `:715-743`; `engine/modeler.cpp:2590-2612`; `WinTrek/trekigc.cpp:1848-1851`), and
every light in the core has the same timing. The whole sector flashes together, 0.15 s in every 1.25 s. The port does the same.

**Do the lights fit the remodels?** I measured each light's distance to the remodelled hull, on remodels built here.
**The shipped pack is not on this machine and was not checked.**

- Ships fit. Only `raincarr` stands out: 5 of 47 lights float, by at most 1.44 model units. On the original hull 39 float, by up to 1.52.
- Stations fit less well. Their lights were already drawn this way and I did not change that. "Buried" is more than 0.25 model
  units inside the hull, "floating" more than 0.5 outside. The worst:

| Station model | Lights off | Farthest (model units) |
| --- | --- | --- |
| `ss105` | 41 buried | 13.85 |
| `faohbssy` | 18 floating | 6.74 |
| `dgsup` | 41 floating | 6.72 |
| `rainop` | 6 floating | 6.16 |
| `faohbssup` | 34 floating | 5.10 |
| `faohbstac` | 34 floating | 2.64 |
| `dgexp` | 13 floating | 2.37 |

`ss305`, `dn_faphbssup`, `ss21a`, `ss24a`, `cap05`, `utl06` and `ss103` are off by 2.3 or less.

**Cloak and fog.** A ship or probe the player may not see has no lights and no smoke, because both are added only where the body is
drawn (native: `effect/thinggeo.cpp:1595-1650`, `WinTrek/WinTrek.cpp:7969-8045`). On a cloaked ship you can still see, the lights fade
with the hull. The original has no cloak fade; this follows the port's. In cockpit view your own lights are hidden with your hull (`WinTrek/WinTrek.cpp:7297-7300`).

**Desktop and browser** use the same rules. The browser and Android always draw `classic`.

**Native rules used:** place, size and pulse `effect/efapp.cpp:99-235`; cutoff `effect/thinggeo.cpp:1618-1630`; probe damage and repair
`Igc/probeigc.h:143`, `:107`; smoke `effect/thinggeo.cpp:699-755`, `:1358-1395`.

## Cost

**On a real card** (Arc Pro B50, 1920x1080), all milliseconds, Medium and High effects:

| Lights in view | Classic | A | B |
| --- | --- | --- | --- |
| 50 | under 0.05 | 0.05 | 0.12 |
| 400 | 0.05 | 0.36 | 0.48 |
| 1,500 | 0.03 | 0.87 | 1.27 |

The software figures from the first measurement follow.

These numbers are from software drawing on the processor, at 1920x1080, so only the
comparison between columns means something. Milliseconds per frame, all / processor part. No case allocates memory per frame.

| Lights in view | Classic | Low effects (A and B) | A | B |
| --- | --- | --- | --- | --- |
| 50 | 0.27 / 0.05 | 0.31 / 0.05 | 2.84 / 0.11 | 4.20 / 0.13 |
| 400 | 0.92 / 0.27 | 0.82 / 0.32 | 8.89 / 0.99 | 15.76 / 1.07 |
| 1,500 | 3.07 / 1.12 | 3.19 / 1.35 | 36.75 / 3.26 | 63.60 / 3.94 |

Classic and Low take one draw call, A and B two.

## Needs a person with a real graphics card

1. The cost. From the repository root, after a build:
   `dotnet run --project tools/nl1-lights-proof -- perf` (each sample draws the scene ten times).
2. Fly past ships with A and B: does anything flicker or pop while the camera moves? I checked clips and single pictures only.
3. A 200v200 fight with A: is it calm enough?
4. The shipped remodel pack, mainly the stations above.
5. A quick look in the browser client; I ran its tests but did not open it.

## Numbers for the Blender scene

**U** is half the width of the original's spot at its peak: 0.5 × model scale. That is about 0.78 units on a fighter and 18 to 33 on
capital ships. Colours come from the model: nearly all pure red, green or white, a few violet (0.74, 0.45, 1.00). Each has its own strength (alpha), 0.5 or 1.0; multiply the strengths below by it.
`dotnet run --project tools/nl1-lights-proof -- table` prints place, colour and scale for every type.

**Rhythm (all looks):** 1.25 s period; rises for 0.1 s, falls for 0.05 s, dark for 1.1 s. In A and B the rise and fall are smoothed.

| | A | B | Low |
| --- | --- | --- | --- |
| Bright centre: half width, strength | 0.135 U, 3.4 | 0.16 U, 4.2 | 0.135 U, 3.0 |
| Coloured body: half width, strength | 0.30 U, 0.75 | 0.36 U, 0.9 | 0.30 U, 0.75 |
| Halo: radius, strength | 1.25 U, 0.36 | 1.9 U, 0.50 | 0.95 U, 0.30 |
| Halo fall-off at distance d (0 to 1) | (1−d)² / (1+16d²) | (1−d)² / (1+22d²) | (1−d)² / (1+12d²) |
| Afterglow t seconds after the peak | 0.50·e^(−t/0.11)·(1−(t/0.45)²), gone at 0.45 s | 0.60·e^(−t/0.20)·(1−(t/0.75)²), gone at 0.75 s | as the look chosen |
| Glint, only during the flash | none | 2.7 U to each side, 0.040 U thin, strength 1.35 | none |
| Light on the hull: radius, strength | 3.2 U, 1.7 | 4.2 U, 2.1 | none |

- The centre is the light's colour mixed with 82 % white. Centre and body are soft (Gaussian) discs.
- Light adds up as 1 − e^(−light), so it never clips hard.
- Lamps fade in between 32 and 44 pixels of hull radius, the afterglow between 50 and 130, so nothing pops at the cutoff.
- The light on the hull needs the Volumetric effects setting. Hulls hide lamps at every setting.

## Checks

| Check | Result |
| --- | --- |
| Whole solution | 0 warnings, 0 errors |
| Tools that use the changed code (5) | build, 0 warnings, 0 errors. I did not build the other tools |
| New tests, option tests and disposal guard, three times alone | 50 of 50 pass each time |
| Fast suite, once | 21,317 cases: 21,303 pass, 5 fail, 9 skipped |
| Shader file, glossary links, list of port additions | pass |
| Parity score table | runs with the three new rows |
| Search of the changed files for home paths, addresses and emails | nothing found. `publish-guard.sh` only checks commits, so run it after committing |

The five failures are known and listed in `docs/TEST_FLAKES.md`, with the same picture hashes: `P1098SkyTests` (black, native, hd) and
`P1091HudOverlapTests` (1920, Classic and Modern). I did not run them again. The suite also names 24 tests over its time limit, none
of them from NL1; the computer was busy with another task.

## Decisions for you

- Which look becomes the default?
- Is it right that a cloaked ship's lights fade with its hull? It hides cloaked ships better than native would.

## Also found, not changed

- The original gives each probe a random orientation (`Igc/probeigc.cpp:125-128`); the port draws all probes upright.
- The original's damage loop opens one smoke vent more than the table the port uses for ships, stations and now probes.
- The rows in `docs/parity/effect-matrix.csv` are `EFX-0041` to `EFX-0043`; `EFX-0040` is BP1's.
