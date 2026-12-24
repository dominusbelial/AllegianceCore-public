# FX4 — better looking weapon shots

New option `visuals.shots.look`: `classic`, `a` **electric** (the default since the owner chose it on 2026-12-24), `b` **plasma**. Change it under Options, Visuals,
"Weapon shots"; with `--visuals shots.look=a`; or in flight with **Alt+O**. Only the picture of a shot changes. Position, speed,
lifetime, hits, simulation, wire and sounds are untouched.

## What a player sees

![Dark red sky](docs/reports/FX4_assets/sheet-red.jpg)
![Blue sky](docs/reports/FX4_assets/sheet-blue.jpg)

Each row is one weapon: near, middle and far, each as classic, A, B.

| Shot | A, electric | B, plasma |
| --- | --- | --- |
| Laser | White-hot line, orange glow, thin tail, small lightning that jumps around it | The same line with two smooth strands winding around it |
| Rings (Utility Cannon, Disruptor 1) | White ring with lightning on it, light running around it, a spark from the middle to the ring | A thick tube of glowing matter that flows around |
| Repair gun (Nanite) | Ring of **three turning pieces**, no light in the middle, no lightning | The same three pieces as glowing matter |
| Round shots | Misty globe, white heart, four lightning arms | Ball with a boiling surface and small flames |
| Heavy shots | The same, larger and up to three times slower | The same |
| Laser cannon rounds (3D) | The model stays and gets a soft glow | As in A |

- A short flash in the shot's colour shows at the gun, for your own ship and others within 700 units.
- A shot flying straight at you is a round light, not a card seen from its edge.
- **Lasers become much easier to see.** The classic Pulse Laser is 0.1 units wide, thinner than a pixel almost everywhere, and
  breaks into dots. The brief asks for at least 1.5 pixels. See "Distance" below for how far this goes.

More pictures: [every type](docs/reports/FX4_assets/gallery.jpg) · [end on](docs/reports/FX4_assets/end-on.jpg) ·
[own guns, chase and cockpit](docs/reports/FX4_assets/own-guns.jpg) · [fight, Classic HUD, bloom on](docs/reports/FX4_assets/fight-classic.jpg) ·
[fight, Modern HUD, bloom off](docs/reports/FX4_assets/fight-modern.jpg) · [800x600 window](docs/reports/FX4_assets/small-window.jpg) ·
[bloom on (top) and off (bottom)](docs/reports/FX4_assets/bloom.jpg) · [Low effects](docs/reports/FX4_assets/low.jpg)

Not in the commit (`.scratch/FX4/`):

| File | Content |
| --- | --- |
| `pass-a.mp4`, `pass-b.mp4` | Adv Fighter fires past the camera, 6 s, 1280x720, about 1 MB |
| `duel-a.mp4`, `duel-b.mp4` | Two ships shoot at each other (Disruptor against Pulse Laser), 6 s, about 0.6 MB |
| `duel-a-slow.mp4`, `duel-b-slow.mp4` | The same at a quarter of normal speed |
| `4k/a-42-22-60.png`, `4k/b-42-22-60.png` | Disruptor ring at 3840x2160 |

## Recommendation: A

- It is the one that fits "all very electric and mechanic" and the new gun sounds.
- The white core keeps a shot readable on both a red and a blue sky.
- It costs the processor less than B in the measurements here.

B looks better on very large shots and in slow close-ups, so it is a good choice for single trailer scenes.

## Distance

"Light" is the sum of what a shot adds to a 1920x1080 picture; "peak" is its brightest pixel (0 to 255).

| Shot, distance | Classic light / peak | A light / peak |
| --- | --- | --- |
| Pulse Laser, 200 | 4.2 / 239 | 281 / 255 |
| Pulse Laser, 900 | 0.2 / 99 | 3.8 / 69 |
| Pulse Laser, 2,500 | 0 / 0 | 0.1 / 7 |
| PW Gat Gun 1, 700 | 3.9 / 183 | 3.6 / 125 |
| PW Gat Gun 1, 2,000 | 0 / 36 | 0.5 / 26 |
| Disruptor 1, 700 | 5.1 / 159 | 39 / 255 |
| Disruptor 1, 2,000 | 0.2 / 25 | 1.9 / 48 |
| Nanite 1, 2,000 | 1.0 / 109 | 1.1 / 43 |
| PW Omega 2, 4,000 | 220 / 240 | 172 / 255 |

The rules for which shots are drawn, how far (5,900 units) and for how long are the same code as before. The new looks fade with
size on the screen, so that far shots end up about as faint as classic. **Two are still brighter than classic at middle distance:
the Pulse Laser and the Disruptor ring.** The laser cannot meet both wishes at once: at least 1.5 pixels wide, and no easier to see
than a line thinner than a pixel. If that is an advantage you do not want, `ShotLookShape.Far` is the one place to change.

## Cost

AMD Ryzen 9 9955HX, 16 threads used by the machine, **software GL (llvmpipe), no graphics card**, 1920x1080, a mix of 14 weapon types.
Other jobs were running, so numbers move by about a third between runs. "Processor" is the time of the drawing calls.

| Shots | Look | Processor, Low | Processor, Medium and High | Draw calls | Memory per frame |
| --- | --- | --- | --- | --- | --- |
| 50 | classic | 0.68 ms | 0.68 ms | 50 | 14 KB |
| | A | 0.25 ms | 0.33 ms | 4 / 7 | 0 |
| | B | 0.25 ms | 1.39 ms | 4 / 7 | 0 |
| 400 | classic | 5.97 ms | 5.97 ms | 400 | 112 KB |
| | A | 0.76 ms | 0.82 ms | 4 / 7 | 0 |
| | B | 0.74 ms | 4.67 ms | 4 / 7 | 0 |
| 1,500 | classic | 18.3 ms | 18.3 ms | 1,500 | 420 KB |
| | A | 2.21 ms | 2.45 ms | 4 / 7 | 0 |
| | B | 2.24 ms | 7.62 ms | 4 / 7 | 0 |

- **Goal "at 400 shots not slower than classic on the processor": met** by both looks, on every detail setting.
  At 50 shots B on Medium was slower than classic (1.39 against 0.68 ms).
- Medium and High draw shots the same way, so they were measured once.
- **Goal "under 0.5 ms on the graphics card at 400 shots": not known.** There is no graphics card here. With software GL the whole
  pass at 400 shots took 11 ms (classic), 14 ms (A) and 21 ms (B); that says little about a real card.
- The first time a weapon type is seen, its picture is read once to find its colour. That moment was not measured.

## Low effects, browser, Android

- **Low:** every shot has the plain form it otherwise has far away: a line, a ring, a round light. No lightning, no surface.
- **Browser:** classic only; no row, no key.
- **Android:** always classic. The row is there but has no effect. Nobody has measured the looks on a phone.
- The ship inspector also keeps the classic pictures.

## The key

Alt+O. My first choice, Alt+U, turned out to be taken in the native key layout (unmount part); the new test found it. If FX3 also
picked Alt+O, one of the two has to move: `InputActionCatalog.ShotLookAction`, and the text of the row in `VisualFlags.cs`.

## Shapes, colours and timings in numbers

One unit of length is the shot's radius from the weapon list below, unless it says "world".

**Laser (streak).** Glow radius 1.25 world units; length = native's: 2 x radius (Pulse Laser 30). Core half width 0.125 at the head,
narrowing to 22 % at the tail; light grows from 0 at the tail to full at the head. Glow falls off as exp(-4.2 r). Core colour 93 % white,
7 % weapon colour, strength 1.25.
A: two lightning paths, up to 0.62 from the core, line half width 0.034, colour 55 % white at strength 1.5; a new path 12 times a
second, faded over the last 65 % of each step. B: two strands at 0.50 from the core, 0.62 radians per unit of length, 15 radians a second.

**Ring.** A: line half width 0.036, glow exp(-9 d), lightning up to 0.17 from the line; two lights run around at 0.8 turns a second;
spark from heart to ring 9 times a second. B: tube of radius 0.215 with a flowing pattern. Heart: glow exp(-4.6 r), white core of
radius 0.12. The ring wobbles by 0.34 (about 19 degrees) at 5 radians a second and never closes further than 0.42 (width to height).
Repair ring: three pieces with 12 % light between them, 0.15 turns a second.

**Ball.** A: heart exp(-r²/0.03), fog exp(-3 r²), misty shell brightest at the edge, four lightnings to points that wander over the
shell, 12 new paths a second. B: three layers of cells that drift at 0.09 to 0.13 pattern lengths a second, white where hottest,
flames outside the edge that end at 1.65.

**Heavy shots.** All movement runs at sqrt(4 / native radius) of normal speed, never below 0.35: Hammer 1.0, A-B Can 0.67 to 0.76,
Omega and Heavy A-B Can 0.35 to 0.37.

**Start and end.** Fades in over 0.03 s, out over the last 0.06 s of its life.

**Flash at the gun.** 0.09 s, light falls with the square of the time left. Strength 0.85, your own 0.40. Radius 1.6 + half the shot's
radius in world units, never more than 1/28 of its distance. Gone closer than 8 units to the eye and beyond 700 units.

**Far away.** No line gets thinner than 1.5 pixels (measured: 1.52). Lightning and surface fade in between 4 and 13 pixels of radius.

**Colours.** Read from the native picture: its strongest hue at full strength, and a second hue at least 60 degrees away if there is
one. A picture whose light is mostly white gives a white shot. For rings, the ring and the middle are read separately.

## The weapons

All 99 projectile types of `PCore001.igc`: 93 with a picture get a new look, 6 are 3D models and keep them.
Native chooses between model and picture in `Allegiance/src/Igc/projectileIGC.cpp:50-80` and draws the picture through
`Allegiance/src/WinTrek/trekigc.cpp:1772-1803`.

| Types | Weapon | Native kind, picture | Look | Main / second colour | Radius (units) |
| --- | --- | --- | --- | --- | --- |
| 1, 3, 4 | PE Gat Gun 1, PE Gat Gun 2, PE Gat Gun 3 | Billboard, `f99` | Ball | `#FF20A8` | 1.50, 2.25, 3.00 |
| 2, 5, 6 | PE Mini-Gun 1, PE Mini-Gun 2, PE Mini-Gun 3 | Billboard, `tf5` | Ball | `#28FF0A` | 0.50, 0.75, 1.00 |
| 7, 8, 9, 64 | PE SkyCap 1, PE SkyCap 2, PE SkyCap 3, (no gun in this core) | Billboard, `tf8` | Ball | `#EDFFF2` / `#FF8225` | 4.00, 4.50, 5.00, 10.00 |
| 10, 11, 12, 47, 60, 61 | PE AutoCan 1, PE AutoCan 2, PE AutoCan 3, PE Mini-AC 1, PE Mini-AC 2, PE Mini-AC 3 | Billboard, `tf3` | Ball | `#0A60FF` | 1.09, 1.25, 1.41 |
| 13, 14 | PE EMP Can 1, PE EMP Can 2 | Billboard, `tf7` | Ball | `#930AFF` | 1.75, 2.19 |
| 15 | PE SkyRip | Billboard, `tf6` | Ball | `#FFDB9E` / `#FF6B0A` | 1.00 |
| 16, 17, 18, 24, 87 | (no gun in this core), EW A-BS Can, EW Seismic Cannon | Billboard, `tf2` | Ball | `#FF860A` / `#FE4191` | 10.00, 15.00, 2.00 |
| 19, 20, 27, 28 | (no gun in this core), EW Hvy A-B Can 1, EW Hvy A-B Can 2 | Billboard, `tf4` | Ball | `#EB0AFF` | 26.25, 39.38, 45.94 |
| 21, 22, 23 | EW A-B Can 1, EW A-B Can 2, EW A-B Can 3 | Billboard, `fx92` | Ball | `#2E10FF` / `#2D0EFF` | 10.50, 12.00, 13.50 |
| 25, 26 | PW A-B Ion Bls 1, PW A-B Ion Bls 2 | Billboard, `dn_ptionbls` | Ball | `#0AFF0A` | 6.00, 9.00 |
| 29, 58, 59 | ER Hvy Nanite, ER Nanite 1, ER Nanite 2 | Billboard, `f44` | Repair ring | `#0DE6FF` | 1.44 |
| 30, 31, 33, 41, 54 | PW Mini-AC 1, PW Mini-AC 2, PW Mini-AC 3, PW Gat Gun 3, PW AutoCan 3 | Billboard, `f24` | Ball | `#FFA83E` / `#FFA230` | 2.50, 1.56 |
| 32, 66 | (no gun in this core), EW Pulse Laser | Directional, `fx95` | Streak | `#FF520A` | glow 1.25, 20 long, glow 1.25, 30 long |
| 34 | EW Utl Can 1 | Billboard, `f26` | Ring | `#0AFFEC` / `#2F7DFF` | 2.24 |
| 35 | EW Utl Can 2 | Billboard, `f27` | Ring | `#0AFFEC` / `#2976FF` | 2.24 |
| 36 | EW Utl Can 3 | Billboard, `f18` | Ring | `#0AFFF3` / `#2571FF` | 3.48 |
| 37, 65 | EW Sniper 1, EW Gauss Gun | Billboard, `f06` | Ball | `#EDFFF2` / `#FF8225` | 2.50, 2.00 |
| 38 | EW Sniper 2 | Billboard, `f16` | Ball | `#1F7EFF` | 2.19 |
| 39, 52 | PW Gat Gun 1, PW AutoCan 1 | Billboard, `f22` | Ball | `#FFA02E` / `#FFA02D` | 1.13 |
| 40, 53 | PW Gat Gun 2, PW AutoCan 2 | Billboard, `f23` | Ball | `#FFA232` / `#FFA12F` | 1.50 |
| 42 | EW Disruptor 1 | Billboard, `f28` | Ring | `#0AFFF8` / `#2B76FE` | 3.48 |
| 43 | EW Disruptor 2 | Billboard, `f19` | Ball | `#0A86FF` | 1.88 |
| 44, 62 | EW Disruptor 3, (no gun in this core) | Billboard, `f20` | Ball | `#510AFF` | 2.00, 20.00 |
| 45, 46 | PW EMP Can 1, PW EMP Can 2 | Billboard, `fx90` | Ball | `#C51BFE` / `#FE894E` | 3.00 |
| 48, 68, 86 | EW Galv Blstr, PW Mini-Dis, EW Stl Galv Blstr | Billboard, `f03` | Ball | `#3481FF` / `#2F7DFF` | 2.50 |
| 49, 50, 51, 67, 69, 70, 89, 90, 200, 201, 202, 203, 204, 205, 1003, 1004, 1005 | PW Mini-Gun 1, PW Mini-Gun 2, PW Mini-Gun 3, EW SkyRip LE, EW SkyRip, PE Striker, Rocket Targeting, (no gun in this core), EW A-B Stinger 1, EW A-B Stinger 2, PW Lancer 1, PW Lancer 2, PW Lancer 3 | Billboard, `f17` | Ball | `#22FFF9` | 1.25, 3.75, 5.00, 2.50 |
| 55 | PW SkyCap 1 | Billboard, `f07` | Ball | `#8178FF` / `#5F4AFF` | 2.13 |
| 56, 57 | PW SkyCap 2, PW SkyCap 3 | Billboard, `f09` | Ball | `#ECEFFF` / `#76BEFF` | 1.97, 2.63 |
| 63 | (no gun in this core) | Model, `dn_fateprplf` | 3D model, unchanged | - | model |
| 71 | PE MassDriver | Model, `bgrnd55` | 3D model, unchanged | - | model |
| 72 | (no gun in this core) | Billboard, `dn_ptlngtom` | Ball | `#FFB30A` | 6.00 |
| 73 | PE Vul Can 1 | Billboard, `dn_ptvulcan1` | Ball | `#B8FE0A` | 1.88 |
| 74 | PE Vul Can 2 | Billboard, `dn_ptvulcan2` | Ball | `#FFFE0A` | 2.50 |
| 75, 79 | EW Lsr Can 1, EW Mini-LC 1 | Model, `dn_ptlascan1` | 3D model + glow | from its skin | model |
| 76, 80 | EW Lsr Can 2, EW Mini-LC 2 | Model, `dn_ptlascan2` | 3D model + glow | from its skin | model |
| 77 | (no gun in this core) | Directional, `dn_ptlasbls1` | Streak | `#FF540A` | glow 1.25, 200 long |
| 78 | (no gun in this core) | Directional, `dn_ptlasbls2` | Streak | `#FF0A0A` | glow 1.25, 250 long |
| 81 | PW A-B Hammer 1 | Billboard, `faohhammer1` | Ball | `#FF6E0A` | 3.75 |
| 82 | PW A-B Hammer 2 | Billboard, `faohhammer2` | Ball | `#FF6B0A` | 4.00 |
| 83 | PW A-B Hammer 3 | Billboard, `faohhammer3` | Ball | `#FF6C0A` | 5.00 |
| 84 | PW A-B Omega 1 | Billboard, `faohomega1` | Ball | `#FF0A0A` | 46.88 |
| 85 | PW A-B Omega 2 | Billboard, `faohomega2` | Ball | `#FF0A0A` | 50.00 |
| 88 | ER Nanite 3 | Billboard, `f49` | Repair ring | `#66C8FF` / `#0F9FFF` | 1.44 |

## Checks

| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| All tool projects | All 287 build, no warnings or errors, but **not through a full run of `tools/build-tools.sh`**: I stopped that script after 96 projects (none failed) because it was slow, and built all 287 in one parallel MSBuild run. Not repeated after the last change, which moved one key to another help group |
| New tests, alone | The final code passes 3 of 3 runs, 201 tests each: FX4, help pages, key bindings, visual options, disposal guard |
| One fast suite | **FAIL**: 21,240 tests, 1,475.5 s, 6 failed, 70 over the 10 s limit. A first start was stopped within seconds, because the temporary player profile was not set |
| - `HelpOverlayTests.ControlsPage_fits_with_two_rows_of_headroom` hlpControls 720 | **FX4's own, fixed**: the new key made the flight help page one row too long. It is now listed under SYSTEM, beside the sound mix. Passes 3 of 3. The suite was not run again after this fix |
| - `P1098SkyTests.Sky_and_both_HUDs_match_through_glimpse_warp_and_resize` black, native, hd | Not FX4: fails 3 of 3 alone, and the unmodified commit `c6c6a3405` gives the same three picture hashes. Cause not looked for |
| - `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` 1920/default Classic and Modern | Known in `docs/TEST_FLAKES.md`; fails 3 of 3 alone |
| - 70 slow tests | The machine was busy (load about 20 to 40). One is FX4's: `Every_look_keeps_the_rules_when_drawn`, 22.7 s there, 4 to 6 s alone. The other 69 were not rerun |
| `fx4-shot-proof check` | PASS: thinnest line 1.52 px, 93 picture types |

Classic against the code before this change: 11 scenes (8 single shots, all types together, a fight of 40 guns) gave the same picture
to the last pixel. Of the fight, one run in each build matched; its other run differed in both builds.

`fx4-shot-proof check` (run by the tests) measures on drawn pictures: line width at 1080, 1440 and 2160 lines, steady light as a far
shot moves by parts of a pixel, a round light end on, a hull hiding what is behind it, no memory per frame, and every type in its own colour.

No bot match was played; the proof tool showed everything needed.

## What still needs a person on a real graphics card

1. The time on the graphics card at 400 shots, 1920x1080, Medium (goal: under 0.5 ms).
2. Whether the flash is comfortable in the cockpit at ten shots a second. It was only judged from single pictures.
3. Whether lasers and Disruptor rings are too easy to see at 200 to 900 units in a real match.
4. The looks in a headset.
5. Whether the lightning feels calm enough in a 200 against 200 battle.

## Notes

- The shader is translated from its source by `tools/fx4-shot-shader/derive.py`, the way AL1 did it, because the shader compiler does
  not run here. `--check` confirms the file.
- The clips were made with a downloaded ffmpeg (from the PyPI package imageio-ffmpeg 0.8.2, checksum compared). It is in `.scratch/`
  only and is not part of the project.
- Found on the way: MonoGame's `Clear` with a depth other than 1 breaks all later drawing with this OpenGL setup. The proof tool works around it.
- Found on the way: many line numbers in `docs/PORT_ADDITIONS.md` that point into `VisualFlags.cs` were already out of date; left alone.
