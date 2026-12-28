# SK3B: Ember, Tempest and Haven in the game

![Haven behind a station](docs/reports/SK3B_assets/01-haven-behind-a-station.jpg)

The real client at 1920x1080 on software rendering, with the brightness the game uses.

**One decision is needed from the owner: brightness.** At the brightness of the approved stills the planets break the readability limits, so the game shows them at about 40 % of it. [02](docs/reports/SK3B_assets/02-each-world-four-phases.jpg) is what the game shows, [03](docs/reports/SK3B_assets/03-same-at-the-approved-brightness.jpg) the approved brightness. See "Fairness".

## What a player sees

- **How to turn it on:** options menu, Visuals page, **Planets**, or start with `--visuals space.planets=on` or `=off`. It works only with the new sky (`--sky procedural`). **On by default since 2026-12-27**, together with that sky.
- **A real globe** stands where the map puts its planet. It has ground, clouds and air, a day side, a dusk line and a night side. Seen against the light it is a thin crescent.
- **Three worlds.** Haven has seas, clouds and city lights. Tempest is a gas world with drifting bands and lightning on its night side. Ember is dark rock with glowing cracks that show at night.
- **It turns slowly**, once in 40 minutes, and the clouds a little faster. Everybody in a game sees the same side.
- **It covers what is behind it:** stars, clouds and the sun. When the sun goes behind the edge, its glow fades softly with it. In the shipped maps the sun and the planet are too far apart for that to happen.
- **It appears softly**, one to three seconds after you enter a sector on this machine.
- **Without the private planet pack**, or with a damaged one, the map's own planet picture is there instead and the log has one line about it.
- An aleph shows the next sector's sky without its planet, because only the present sector's world is in memory.

| | |
|---|---|
| Each world in daylight, half, crescent and night | [game brightness](docs/reports/SK3B_assets/02-each-world-four-phases.jpg), [approved brightness](docs/reports/SK3B_assets/03-same-at-the-approved-brightness.jpg) |
| Behind a station | [Haven](docs/reports/SK3B_assets/01-haven-behind-a-station.jpg), [Tempest and Ember](docs/reports/SK3B_assets/04-behind-a-station.jpg) |
| From the cockpit | [05](docs/reports/SK3B_assets/05-from-the-cockpit.jpg) |
| An 800x450 window | [06](docs/reports/SK3B_assets/06-small-window.jpg) |
| Original size and two larger ones | [07](docs/reports/SK3B_assets/07-original-and-larger-sizes.jpg) |
| Fighters in front of the present picture, the approved look and the game's look | [08](docs/reports/SK3B_assets/08-fighters-now-approved-game.jpg) |
| Clips, 7 seconds each | `.scratch/clips/haven.mp4`, `tempest.mp4`, `ember.mp4` (not in the repository) |

The clips run faster than the game, or nothing would seem to move: the turn about 24 times, clouds and lightning 3 times.

## How close it comes to the stills

At the approved brightness the globes match the stills in shape, colour and detail. The table gives the average colour of the disc (red / green / blue, 0 to 1). The side-by-side picture is `.scratch/compare/stills-left-game-right.png`; it contains the private stills, so it stays out of the repository.

| | Still, daylight | Game, daylight | Still, half | Game, half |
|---|---|---|---|---|
| Haven | .50 / .59 / .66 | .52 / .59 / .65 | .27 / .29 / .31 | .26 / .28 / .30 |
| Tempest | .65 / .69 / .76 | .65 / .69 / .75 | .30 / .33 / .37 | .29 / .32 / .36 |
| Ember | .27 / .22 / .19 | .28 / .24 / .22 | .20 / .14 / .10 | .20 / .14 / .11 |

**Round 1** found: the sun's colour tinted the globe too much, and the sun's reflection on Haven's sea was a smooth white spot. Fixed: half the tint, and wind ripples on the water.

**Round 2** found: the ripples were blotchy, Ember's haze was too red, thin cracks broke into dots near the edge of the globe, and the picture stalled for a moment when the globe first appeared. Fixed: softer ripples, a corrected colour curve, map detail chosen by viewing angle, and the shader built as soon as the planets start.

**Still weaker than the stills:**
- Lava and city lights have no soft bloom around them.
- Near the sun the night side is not black. The brief puts the sun's glow over the planet, so the glow's brown or blue veil lies on it. In the crescent and night views the disc is clearly brighter than in the stills.
- On Haven's sea the sun's reflection still looks a little like a pale cloud.
- Ember in full daylight is very dark at the game's brightness.

**Better than SK3A's clip:** no lightning on the day and night line, and each patch flashes by itself.

## Which sector gets which world

The original picture decides, by colour and kind. Direction and size are the map's. The table is `PlanetLook.ForPicture`; the five later worlds only change that table.

| World | Original pictures (`nebplntNN`) |
|---|---|
| Haven | 01, 06, 09, 35, 36 |
| Tempest | 02, 16, 19, 25, 29, 30, 31, 33, 37, 55, 56 |
| Ember | 03, 04, 05, 07, 08, 10, 11, 12, 23, 24, 40, 44, 45, 51 to 54, 57 to 63 |
| None | 41, 42, 43 (a nebula and two galaxies), or no picture |

A picture from somebody's own map gets one of the three by its name, the same for everybody.

| Map | Sector: world (width in degrees) |
|---|---|
| m2xspiderw | Ganymede: Tempest (33). Alderan: Haven (30). Bug Nebula: Tempest (29). Tellus: Ember (27). Cirrus: Ember (34). Terra: Ember (34). Aurora: Tempest (33). Rigel: Tempest (14). Plato: Haven (30). Juniper: Haven (34). Gaia: Tempest (14). Organia, Omega: none |
| XXV_simple | Arrokoth: Haven (25). Borasisi: Tempest (26). Ceto: Ember (34). Eris: Ember (27). Farout: Tempest (27). Haumea: Tempest (20). Ixion: Tempest (11). Makemake: Ember (31). Orcus: Ember (27). Quaoar: Ember (34). Varda: Ember (25). Sedna: Haven (30). Deucalion: none |
| training_1, 3, 5, 6 | Neptune: Tempest (32). Mars, Enemy: none |
| training_nan | Both sectors: Haven (34) |

The angle between the sun's direction and the viewer's side is 36° in all of m2xspiderw. So players there see planets nearly in full daylight, never as a crescent.

**Size.** Native draws a planet as a square of half-width "radius" at distance 400 (`Allegiance/src/effect/efimage.cpp:515-525`, `Allegiance/src/engine/geometry.cpp:563-583`; values set in `Allegiance/src/Igc/clusterIGC.cpp:45-58`). The usual radius of 125 is about 34° wide. **The planet picture in our old skies is about 2.8 times too small.** I left that alone, because it is outside this task, but it is why the globes look so large next to it.

**Larger planets.** `PlanetLook.Sizes` holds a factor per sector and is empty, so every planet has its original size. [07](docs/reports/SK3B_assets/07-original-and-larger-sizes.jpg) shows Ganymede, Alderan and Terra at the original size and about 1.6 and 2 times that. My advice is to keep the original size: it already fills two thirds of the picture's height.

## Fairness

SK1's tool and limits, with sky, sun and sky light all on.

**The approved look breaks the limits**, so each planet is dimmed as a whole. Nothing is repainted. All three factors are in one place, `PlanetNumbers` in `PlanetLook.cs`. Measured inside the globe in the daylight and half views, worst value of the two:

| | Limit | Approved: Haven, Tempest, Ember | Game: Haven, Tempest, Ember |
|---|---|---|---|
| Brightest place | at most .13 | **.79, .77, .75** | .10, .10, .12 |
| Contrast of a sunlit hull | at least 1.35 | 2.93, 3.05, **1.20** | 1.36, 1.36, 2.61 |
| Colour distance to HUD markers | at least .15 | **.01, .01, .05** | .22, .20, .21 |
| How far red leads | at most .30 | .22, .04, **.46** | .08, .02, .19 |
| Brightness factor | | 1 | .37, .38, .42 |

Bold = breaks the limit. In the crescent and night views the sun itself stands beside the globe and its glow lies over it, so those pixels are SU1's and are not counted here.

**One fighter in front of the planet.** Each cell is the brightness contrast of its clearest tenth / its typical contrast (1 = none), for the worst-placed ship.

| | Distance | Present picture: day, line, night | Approved: day, line, night | Game: day, line, night |
|---|---|---|---|---|
| Haven | 250 m | 3.0 / 2.00, 4.3 / 2.30, 5.2 / 3.36 | 5.6 / 2.62, 2.0 / 1.18, 4.3 / 1.56 | 1.7 / 1.29, 2.3 / 1.31, 4.2 / 1.55 |
| | 800 m | 2.6 / 1.86, 4.4 / 2.46, 4.7 / 3.09 | 6.1 / 3.81, 1.6 / 1.18, 4.5 / 1.58 | 1.6 / 1.28, 1.9 / 1.24, 4.8 / 1.65 |
| | 2000 m | 3.1 / 1.67, 4.3 / 2.81, 3.7 / 3.13 | 6.2 / 5.31, 2.6 / 1.30, 2.4 / 1.59 | 1.6 / 1.34, 3.1 / 1.44, 2.4 / 1.59 |
| Tempest | 250 m | 3.5 / 1.71, 4.0 / 1.70, 4.0 / 1.69 | 5.8 / 3.10, 2.7 / 1.26, 4.1 / 1.55 | 1.8 / 1.28, 2.2 / 1.24, 4.3 / 1.55 |
| | 800 m | 2.3 / 1.52, 2.4 / 1.19, 4.3 / 1.58 | 5.2 / 3.23, 1.8 / 1.23, 4.5 / 1.57 | 1.7 / 1.27, 1.9 / 1.19, 4.5 / 1.58 |
| | 2000 m | 2.1 / 1.65, 1.8 / 1.18, 3.0 / 1.95 | 4.6 / 2.07, 2.3 / 1.47, 2.4 / 1.55 | 1.6 / 1.27, 2.0 / 1.24, 2.4 / 1.57 |
| Ember | 250 m | 3.9 / 2.02, 3.9 / 2.05, 3.7 / 1.94 | 1.6 / 1.24, 4.6 / 1.47, 4.5 / 1.55 | 2.0 / 1.23, 2.2 / 1.31, 4.2 / 1.55 |
| | 800 m | 3.6 / 1.61, 3.3 / 1.77, 3.4 / 1.92 | 1.6 / 1.22, 1.7 / 1.22, 4.5 / 1.58 | 2.0 / 1.26, 1.9 / 1.27, 4.5 / 1.58 |
| | 2000 m | 3.3 / 1.81, 2.6 / 1.57, 3.6 / 1.76 | 1.6 / 1.24, 3.0 / 1.44, 2.4 / 1.58 | 2.0 / 1.16, 3.2 / 1.56, 2.4 / 1.59 |

- **A fighter in front of the day side is harder to see than in front of the present picture**, and the globe covers more sky than that picture. It is about as visible as in front of the brightest cloud SK2 was accepted with (1.56 to 1.68 / 1.33 to 1.40).
- **The brighter Haven and Tempest would show ships better**, as dark shapes on a bright globe. But they are too bright for the limits, and the HUD markers get lost in front of them. For Ember, brightness makes little difference.
- **In front of the night side** the clearest parts stand out about as much as before; the typical contrast is lower.
- **No false contacts.** City lights reach a brightness of .10 and lightning .034, while the brightest stars reach .50.
- The HUD is drawn afterwards, so the ship contrast is the same in Classic and Modern.

## Cost

1920x1080, the globe fills a third of the picture. **These times are from software drawing on a busy machine**, where every texture read is slow. Use them only to compare. The middle frame time of two runs each:

| | Flag off | Flag on | Off, effects Low | On, effects Low |
|---|---|---|---|---|
| Haven | 16 to 23 ms | 81 to 114 ms | 18 ms | 65 ms |
| Ember | 16 to 19 ms | 84 to 141 ms | 14 ms | 69 ms |
| Tempest | 14 to 25 ms | 113 to 180 ms | 14 ms | 96 ms |

- **So in software the planet costs about 4 to 5 times as much as the rest of the frame**, and over 6 times for Tempest. A real card does this kind of work far faster; that has not been measured.
- **Texture memory:** 28.0 to 29.5 MiB for the present world, nothing without one. No allocation per frame.
- **Loading:** ready 0.9 to 2.7 s after entering a sector, with the files read in the background. Then it fades in.
- **One longer frame, about 110 to 330 ms here,** when the planets are switched on or the first sector loads. That is the shader being built. It does not come back in later sectors.

| Texture reads per pixel, at most | High | Low |
|---|---|---|
| Haven | 27 | 12 |
| Ember | 26 | 11 |
| Tempest (its moving bands are read twice) | 50 | 20 |

A pixel also takes 14 calculation steps through the air, without texture reads. Pixels outside the globe and its air cost next to nothing.

**First thing to drop on a weak card:** the long shadows of mountains and clouds, 15 of the reads. Effects **Low** already does it, and the picture hardly changes.

**The pack** is 86.5 MiB on disk: Ember 28.0, Tempest 29.5, Haven 29.0. `tools/planet-pack/make_pack.py MAPS_ROOT REMODEL_PACK_ROOT` makes it in about 35 seconds and refuses to write into the repository. Only one world is in memory at a time.

- **Height is stored in 8 bits.** On Haven's plains in low light, 1.1 % of the pixels differ from 16 bits by more than 2 of 255 steps and I could not see a difference. With 16 bits the pack would be 122.5 MiB.
- **sRGB and cube edges, checked on DesktopGL:** colours are decoded as sRGB, and the edges between cube faces are blended.

## Browser and Android

Neither has this yet; both keep their present sky. They would need:
- the computed sky first, since the planet belongs to it;
- the pack in formats a phone can read (ASTC or ETC2 instead of BC), about 10 to 15 MB per world at half size;
- a translation of the shader for OpenGL ES / WebGL 2, without the long shadows from the start;
- a way to deliver the private pack.

## How it is built

- **Look:** `Rendering/Sky/PlanetLook.cs`, part of SK1's one description of a sector, so the light comes from the same place as on the hulls.
- **Drawing and loading:** `PlanetRenderer.cs` and `PlanetPack.cs`. Files are read off the main thread and sent to the card in pieces. Leaving a sector frees the world.
- **Order:** stars and clouds, sun disc, planet, sun glow, dust, scene.
- **Shader:** `Shaders/Planet.fx`, a port of `planet.osl`. The usual shader compiler is not on this machine, so `tools/planet-shader/derive.py` translates the file; `--check` proves that the compiled file belongs to the source. **Run it after every edit.**
- **Native, for comparison:** an unlit picture that faces the camera and never turns (`Allegiance/src/effect/efimage.cpp:528-565`). Map maker names: `Allegiance/src/Igc/mapmakerigc.cpp:43-70`.
- **The plan** `docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no task for planets, so the brief was followed.
- Before this task the computed sky drew no planet at all. "The present planet" as the fallback is therefore the picture the older skies draw.

## Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 269 built, 0 warnings |
| New tests (24), 3 times alone | 24 of 24 each time |
| Neighbours: sun, sky and hull light tests (56) | pass |
| Fast suite, once | 20,586 tests, 2 failed |
| Glossary links, parity tables, `derive.py --check` | pass |

- **The two failures** are the known ones of `P1091HudOverlapTests` (letters are drawn slightly differently on this machine). They are in `docs/TEST_FLAKES.md` with the same values as in earlier runs.
- **55 slow executions** went over the time limit on the busy machine. Two were from this task: they start the real client and take 20 to 45 seconds. After the suite I moved them to the Live tier, and they passed again there.
- **What the new tests check:** off is pixel-identical to a client that never had it on; a missing or damaged pack falls back; the lit side agrees with the light on the hulls in 28 of the 29 shipped sectors with a planet (in the last one the sun is straight behind the viewer, so there is no side to compare); the planet covers the sun; no allocation per frame; old maps are freed.
- **One new test failed once** while I was testing. The fault was in the test, not in the game; it is fixed and noted in the same file.
- **Fixed at the end:** the clouds would have jumped once every 40 minutes, when the globe had gone round. There is a test for it. The pictures and clips were made before this fix and are not affected by it.

## What still needs a person

1. **Brightness:** keep the dimmed planets, or allow more than the limits (compare 02, 03 and 08).
2. **Size:** original, or larger in some sectors (07).
3. **A real graphics card:** time per frame, the first appearance, and smooth movement. Everything here was drawn by software.
4. **The table of worlds:** does each world suit its sector?
5. **The pack** has to be made once in the real remodel pack folder. I only made test copies outside the repository and did not touch any existing pack.
6. **The old skies' planet picture** is about 2.8 times smaller than native. Fix it as a task of its own?
