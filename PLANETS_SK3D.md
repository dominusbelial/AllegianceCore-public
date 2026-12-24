# SK3D: Rust and Shatter in the game

![Shatter behind a station](docs/reports/SK3D_assets/01-shatter-behind-a-station.jpg)

The real client at 1920x1080 on software rendering, at the brightness the game uses.

**All five worlds are in the game.** Ember, Tempest and Haven have not changed by a single pixel. The main weakness is Shatter's cost: in software it takes about twice Haven's time. Nobody has tried it on a real graphics card yet.

## What a player sees

- **How to turn it on:** as before, Visuals page, **Planets**, or `--visuals space.planets=on`, together with `--sky procedural`. **Off by default**; off, nothing changes.
- **Rust** is a sea that dried out: white salt with old shore lines, brown and violet rock, canyons, thin dusty air. One dust storm stands on it like a wall and throws a shadow. On the night side a few of its clouds light up from inside. The salt shines a little toward the sun.
- **Shatter** has no air. Every ridge throws a hard black shadow, and the night side is black. A blow left a deep basin with a dark glass floor that mirrors the sun. Basin and cracks show in the outline.
- **Shatter's ring** of rubble passes behind the planet and in front of it, and turns slowly. The planet's shadow cuts a dark piece out of the ring, and the ring throws a thin shadow on the ground.
- **Neighbouring sectors look more different.** Nine sectors on the two big maps got one of the new worlds.
- **With an older planet pack** that has only three worlds, those sectors show the world they had before.

| | |
|---|---|
| Both worlds in daylight, half, crescent, night | [game brightness](docs/reports/SK3D_assets/02-both-worlds-four-phases.jpg), [approved brightness, with a close view](docs/reports/SK3D_assets/03-same-at-the-approved-brightness.jpg) |
| Behind a station and from the cockpit | [04](docs/reports/SK3D_assets/04-rust-station-and-cockpits.jpg) |
| Terra, Tellus, Rigel and Juniper as a player finds them | [05](docs/reports/SK3D_assets/05-sectors-as-they-are.jpg) |
| An 800x450 window | [06](docs/reports/SK3D_assets/06-small-window.jpg) |
| Shatter's height in 16 bits (left) and 8 bits (right) | [07](docs/reports/SK3D_assets/07-height-in-16-and-8-bits.jpg) |
| Fighters without the ring, and in front of it at 250 m and 800 m | [08](docs/reports/SK3D_assets/08-fighters-before-the-ring.jpg) |
| Clips, 7 seconds each | `.scratch/clips/rust.mp4`, `shatter.mp4` (not in the repository) |

The clips run faster than the game: the turn 24 times, clouds and lightning 3 times. Most pictures use the small version of the sky behind the planet, because the full one takes a minute per picture on this machine. The planet itself is the same.

## Can a ship reach the ring?

**No.** The planet and its ring are part of the sky. As in native, only the direction of the camera counts, not its position (`Allegiance/src/effect/efimage.cpp:515-565`). However far a ship flies, planet and ring stay the same size, so it never passes through them. Even at the largest radius a map can hold (255), the viewer stands 1.9 planet radii from the centre and the ring ends at 1.74.

## How close it comes to the stills

Average colour of the disc at the approved brightness (red / green / blue, 0 to 1):

| | Still, daylight | Game, daylight | Still, half | Game, half |
|---|---|---|---|---|
| Rust | .58 / .50 / .50 | .62 / .56 / .57 | .27 / .22 / .22 | .27 / .23 / .23 |
| Shatter | .59 / .59 / .57 | .62 / .61 / .58 | .20 / .20 / .19 | .19 / .19 / .17 |

The side-by-side pictures are in `.scratch/compare/`. They contain the private stills, so they stay out of the repository.

**Round 1** found: light wisps along Shatter's edge, blocky relief shadows, thin ridges breaking into dots. Fixed: more and longer steps along the edge, a softer shadow edge.

**Round 2** tried two samples per pixel on Shatter to smooth its edges. It doubled the cost and removed only a fifth of the hard steps, so it is out again. A wider shadow edge made no visible difference and is out too.

**Still weaker than the stills:**
- Shatter's edges **inside** the globe, black shadow against bright rock, are one pixel hard. The outline itself is smooth.
- Rust in daylight is a little paler, with more haze over the ground.
- Fewer of Rust's flashes are lit at the same moment.
- In crescent and night views the sun's glow lies over the night side, so it is not black. This is the same as in SK3B.
- The game's viewer is closer to the planet than the stills' camera. So crescents are thinner, and the ring crosses lower on the globe.
- In the planet's shadow the ring shows as a thin dark band against a bright nebula. That is correct, but it looks odd at first.

## Which sector gets which world

The original picture still decides (`PlanetLook.ForPicture`). Where a picture fits two worlds, I took the one that differs from its neighbours.

| World | Original pictures (`nebplntNN`) |
|---|---|
| Rust | 03, 04, 24, 35, 36, 40, 62 (deserts, the yellow moon, bare brown rock) |
| Shatter | 02, 08, 12, 19, 54, 55, 57, 60 (broken or cracked moons, small globes with a thin ring) |
| Haven, Tempest, Ember | the rest, as in SK3B |

| Map | Changed | Unchanged |
|---|---|---|
| m2xspiderw | Tellus: Ember to **Shatter**. Terra: Ember to **Rust**. Rigel: Tempest to **Shatter**. Juniper: Haven to **Rust**. Gaia: Tempest to **Shatter** | **Alderan** (Haven), **Ganymede** (Tempest), **Organia** (none), Bug Nebula, Aurora (Tempest), Cirrus (Ember), Plato (Haven), Omega (none) |
| XXV_simple | Borasisi, Ixion: Tempest to **Shatter**. Makemake: Ember to **Shatter**. Quaoar, Varda: Ember to **Rust** | Arrokoth, Sedna (Haven), Ceto, Eris, Orcus (Ember), Farout, Haumea (Tempest), Deucalion (none) |
| training_1, 3, 5, 6, nan | none | all |

- **Neighbours that still look alike:** on m2xspiderw Ganymede and Bug Nebula, Alderan and Plato. Both pairs include a sector you asked to keep. On XXV_simple there are none.
- **training_nan** has the same picture in both of its sectors, so both stay Haven.
- **A picture from somebody's own map** now gets one of the five worlds by its name, so such a map can change once.

## Fairness

SK1's tool and limits, with sky, sun and sky light on. Worst value of daylight and half:

| | Limit | Approved: Rust, Shatter | Game: Rust, Shatter |
|---|---|---|---|
| Brightest place | at most .13 | **.77, .76** | .11, .10 |
| Contrast of a sunlit hull | at least 1.35 | 2.16, 2.41 | 1.38, 1.37 |
| Colour distance to HUD markers | at least .15 | **.01, .02** | .20, .21 |
| How far red leads | at most .30 | .19, .05 | .08, .02 |
| Brightness factor | | 1 | .41, .39 |

Bold = breaks the limit. So both are dimmed like the first three, at the largest factor that stays inside.

**Fighters in front of them.** Each cell is the contrast of the clearest tenth / the typical contrast (1 = none), for the worst-placed ship.

| | Distance | Present picture: day, line, night | Approved: day, line, night | Game: day, line, night |
|---|---|---|---|---|
| Rust | 250 m | 3.6 / 2.18, 5.2 / 2.18, 7.1 / 2.46 | 6.3 / 4.57, 2.7 / 1.30, 4.2 / 1.55 | 1.8 / 1.37, 2.1 / 1.22, 4.2 / 1.55 |
| | 800 m | 2.9 / 2.18, 2.0 / 1.40, 3.4 / 1.69 | 6.4 / 4.27, 1.6 / 1.27, 4.5 / 1.58 | 1.8 / 1.30, 1.8 / 1.17, 4.5 / 1.58 |
| | 2000 m | 2.9 / 1.82, 1.8 / 1.28, 2.0 / 1.51 | 5.7 / 4.09, 2.1 / 1.59, 2.4 / 1.59 | 1.6 / 1.37, 1.8 / 1.34, 2.4 / 1.59 |
| Shatter | 250 m | 7.6 / 3.43, 9.2 / 4.36, 9.7 / 4.46 | 5.9 / 1.43, 2.7 / 1.40, 4.2 / 1.55 | 1.9 / 1.26, 2.4 / 1.39, 4.2 / 1.55 |
| | 800 m | 3.4 / 2.03, 5.2 / 2.58, 4.5 / 2.96 | 1.9 / 1.32, 2.1 / 1.38, 4.5 / 1.58 | 2.0 / 1.27, 2.1 / 1.33, 4.8 / 1.64 |
| | 2000 m | 3.1 / 1.85, 3.7 / 2.44, 4.6 / 3.26 | 1.8 / 1.48, 3.3 / 2.04, 2.4 / 1.59 | 2.1 / 1.11, 2.3 / 1.36, 2.4 / 1.54 |

| Shatter's ring | Distance | Same places, empty sky: left bend, before the night side, right bend | With the ring, game brightness |
|---|---|---|---|
| | 250 m | 2.3 / 1.35, 2.7 / 1.41, 3.5 / 1.37 | 2.2 / 1.23, 2.5 / 1.35, 3.2 / 1.37 |
| | 800 m | 2.3 / 1.35, 3.3 / 1.49, 3.4 / 1.36 | 1.8 / 1.22, 2.6 / 1.47, 2.8 / 1.40 |
| | 2000 m | 2.3 / 1.37, 2.6 / 1.41, 3.4 / 1.39 | 1.6 / 1.39, 2.3 / 1.53, 2.9 / 1.47 |

- **Against the globes** a fighter is about as visible as against the first three worlds. The weakest cell is Shatter's day side at 2000 m (1.11 typical).
- **In front of the ring a fighter is harder to pick out by eye.** The contrast drops only a little, but at 800 m a ship is about as large as a rock ([08](docs/reports/SK3D_assets/08-fighters-before-the-ring.jpg)). This matters only without a HUD marker on the ship.
- **Do the rocks look like contacts?** By brightness, no. In front of dark sky the ring never passes .09. Only 20 of its pixels are brighter than .108, up to .38, and each of them has a star shining through. The brightest star beside the ring has .89. The rocks also move together, all along the band.
- **Rust's lightning** reaches .09 on dark ground of about .01. That is more than Tempest's .034, but still under the limit of .13 and far under the stars. The flashes are soft patches, not points.
- The HUD is drawn afterwards, so ship contrast is the same in Classic and Modern.

## Cost

Software drawing on a busy machine: good only to compare worlds. Processor time for one frame of the planet alone, 1920x1080, a third of the picture, all cores together:

| | Effects High | Effects Low |
|---|---|---|
| Haven | 819 ms | 705 ms |
| Ember | 771 ms | 652 ms |
| **Rust** | 742 ms | 636 ms |
| Tempest | 1276 ms | 1103 ms |
| **Shatter with its ring** | **1702 ms** | **1627 ms** |

- **Rust costs a little less than Haven.**
- **Shatter costs 2.1 times Haven here.** Most of it is one single read of the colour map; without it Shatter's time falls by more than half. Unpacking such a texture is slow in software, and cards do it in hardware. Why this read is dearer than the same one in Haven I did not find out. On average a pixel takes only 6 steps down to the ground and 5 toward the sun.
- **The whole client**, middle frame time with the machine nearly idle, two runs each:

| | Flag off | Flag on | Off, effects Low | On, effects Low |
|---|---|---|---|---|
| Haven | 10 to 11 ms | 62 to 68 ms | 8 ms | 52 ms |
| Rust | 9 ms | 59 to 65 ms | 8 ms | 46 ms |
| Shatter | 10 ms | 129 to 138 ms | 9 ms | 124 ms |

- **First thing to drop on a weak card:** the steps of the relief shadows, 34 to 10. Effects **Low** already does it, but it saves only 4 % here. If Shatter is too slow on a real card, drawing the planet at half resolution would be the next step; that is not built.
- **Memory:** Rust 33.0 MiB, Shatter 30.7 MiB, only while you are in such a sector. No allocation per frame.

**The pack** is 150.2 MiB on disk for five worlds (86.5 before): Ember 28.0, Tempest 29.5, Haven 29.0, Rust 33.0, Shatter 30.7. `tools/planet-pack/make_pack.py` made it in about 37 seconds. The files of the first three worlds came out identical to before.

**Shatter's height needs 16 bits.** I made it both ways and compared, on the smoothest quarter of the ground:

| | Error of the slope | Error of the light with the sun 5° high |
|---|---|---|
| 16 bits | none | none |
| 8 bits (BC4), read exactly | .036 | 29 % |
| 8 bits (BC4), as software drawing reads it | .080 | 65 % |

In the picture the 8-bit version shows grain on the floor and frays the edges of ridges in low light. 16 bits cost 12 MiB more. The other worlds keep 8 bits.

## How it is built

- **Rust** is `Planet.fx` built a second time with a switch (`PlanetRust.fx`). So the shader file of the first three worlds stays byte for byte the same.
- **Shatter** has its own shader (`PlanetShatter.fx`) and `ShatterRenderer.cs`. A globe of triangles lies just above the height map (`ShatterMesh.cs`); each pixel then walks down to the exact ground, and from there toward the sun.
- **The ring** is drawn in two parts: the far half before the globe, the near half after it.
- **Order:** stars, sun disc, planet with ring, sun glow, dust, scene. The globe uses the depth buffer for a moment and clears it, so it can never hide a ship.
- **Flicker:** the ring map has smaller versions for distant views, and each pixel averages four places along the view. In a 480x270 window with the turn 24 times too fast, a ring pixel changes by 1.3 of 255 steps per picture on average. The brightness of the whole ring stays within 0.2 %.
- **The browser client** leaves these files out, as it does the other planets.
- **The plan** `docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no task for planets, so the brief was followed.

## Proof that the old worlds are the same

- `planet same` draws 24 views of Ember, Tempest and Haven (four phases, High and Low, two sides) and prints a checksum of every exact picture. **All 24 equal those of the base commit.**
- Flag off after on: 0 pixels differ from a client that never had it on.

## Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 279 built, 0 warnings |
| Planet and shader tests (48), 3 times alone | 48 of 48 each time |
| Fast suite, once | 20,910 tests, 2 failed, 9 not executed |
| Glossary links, parity tables, `derive.py --check` | pass |
| `publish-guard.sh` | not run: it only reads commits, and there are none. A search of the changed text files for home paths, private addresses, mail and keys found nothing |

- **The two failures** are the known ones of `P1091HudOverlapTests` (letters are drawn slightly differently on this machine), with the same values as in `docs/TEST_FLAKES.md`.
- **26 slow executions** went over the time limit; none is from this task.
- **What the new tests check:** the ring lies in the planet's shadow, and the ground in the ring's shadow, exactly where the sun's direction says (at most 1 pixel off per view); nothing drawn after Shatter is hidden by it; no allocation per frame for both worlds; packs with three worlds or with damaged files show the older world; Shatter's globe is nowhere below its ground and has no gaps; the ring never jumps; Alderan, Ganymede and Organia keep what they had.
- **One new check failed in 2 of its first 3 runs.** The fault was in the check: it could read a picture that was still fading in. Fixed and noted in the same file; the 3 runs in the table came after that.

## What still needs a person

1. **A real graphics card:** Shatter's time per frame above all, then smooth movement and the ring at a distance.
2. **The table of worlds:** does each new world suit its sector?
3. **The ring in a fight:** is it acceptable that a distant ship without a marker is hard to pick out there?
4. **Brightness:** all five are dimmed to stay in the limits. The question from SK3B is still open.
5. **The pack** has to be made again in the real remodel pack folder. I only made test copies outside the repository.
