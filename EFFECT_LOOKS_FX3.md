# FX3 — better looking shield hits and mining beam

Two new looks for each effect, beside the original one. **Look A of both is the default:** the owner chose it on 2026-12-24. B and `classic` stay to choose.

## What a player sees

**Shield hit.** Today: a small white smudge. New: the shield itself shows for a moment around the point of impact, as a curved
patch on the ship's shield shape, bright where the shot landed, with a ring that runs outwards and fades.

- **A, cells:** a net of glowing hexagons; the ring lights cell after cell.
- **B, ripples:** soft rings as on water, with thin threads of energy running out of the hit.

![Shield hits, red sky](docs/reports/FX3_assets/shield-red.jpg)
![Shield hits, blue sky](docs/reports/FX3_assets/shield-blue.jpg)

**Mining beam.** Today: a jagged line four pixels wide that ends 100 units ahead of the ship, even in the middle of the rock. New: a
bright beam with a soft glow and moving threads, from the tip of the miner's nose to the place where it really meets the rock. There
the rock glows, sparks fly and a little dust drifts off, also for a moment after the miner stops. If the line passes the rock, there
is no contact and the beam fades out.

- **A, blue arc:** native's blue, with four writhing threads.
- **B, golden drill:** a warm beam with pulses that travel to the rock and two threads that wind around it.

![Mining beam, red sky](docs/reports/FX3_assets/beam-red.jpg)
![Mining beam, blue sky](docs/reports/FX3_assets/beam-blue.jpg)

Close up, cut from 3840x2160 pictures:

| A | B |
|---|---|
| ![](docs/reports/FX3_assets/closeup-shield-a.jpg) | ![](docs/reports/FX3_assets/closeup-shield-b.jpg) |
| ![](docs/reports/FX3_assets/closeup-beam-a.jpg) | ![](docs/reports/FX3_assets/closeup-beam-b.jpg) |

**Clips** (4 s, 1280x720, under 1 MB each; not part of the change), in `.scratch/FX3/clips/`: `shield-a.mp4`, `shield-b.mp4`, `beam-a.mp4`,
`beam-b.mp4`, and each again as `…-quarter-speed.mp4`. **Whole 4K close-ups**, one per look, in `.scratch/FX3/closeups/`.

### How to switch

| | Shield hits | Mining beam |
|---|---|---|
| In flight | **Alt+H** | **Alt+D** |
| Options, Visuals | row "Shield hits" | row "Mining beam" |
| Start line | `--visuals shieldHits.look=a` | `--visuals miningBeam.look=a` |

Alt+B would have suited the beam, but the native key layout uses it for the scoreboard.

## Recommendation

**Shield: A (cells). Beam: A (blue arc).**

- Cells say "shield" at once and look like nothing else in the game. Ripples are prettier in slow motion, but in a fight they are
  closer to smoke or engine glow. Four hits stay easier to tell apart as cells.
- The blue arc keeps native's colour, so players know it, and it is the brighter of the two at 1,500 units.
- The case for B on the beam: gold stands out better against blue rocks and blue skies. If the trailer shows the miner in front of
  a blue rock, compare the two clips before deciding.

## What stays native, and what does not

| | Native | New looks |
|---|---|---|
| When a hit shows, for how long | 0.75 s (`Allegiance/src/effect/thinggeo.cpp:1290-1304`) | the same |
| Hits a ship | four at most (`Allegiance/src/WinTrek/trekigc.cpp:1626`) | the same pool decides |
| Shield shape | ellipsoid (`Allegiance/src/effect/thinggeo.cpp:1252-1289`) | the same ellipsoid |
| Hull hides what is behind it | `Allegiance/src/engine/context.cpp:1026-1027` | the same |
| When a beam shows | while the ship mines (`Allegiance/src/WinTrek/WinTrek.cpp:8008-8013`) | the same start; it comes up in 0.12 s and **goes out over 0.18 s after the end** |
| Beam's ends | a quarter of the length ahead of the middle, to 100 units past it (`Allegiance/src/WinTrek/trekigc.cpp:2272-2277`) | the drawn nose, to the drawn rock on the same line |
| Dimmer when small on the screen | `Allegiance/src/effect/efgeo.cpp:926-933` | full to 3,500 units, gone at 9,000 |

- **Size of a hit by damage: not possible.** The message about a shield hit carries the ship, the sector and the place, but neither
  damage nor weapon. So all hits have one size and one colour (pale ice). Changing that would mean a change on the wire.
- **A far miner is easier to see than today.** Classic's beam is nearly gone at 1,500 units and invisible at 3,000; the new ones are a short
  bright line there. The brief asks for it, but it is a small advantage for whoever turns it on. Only miners that are drawn anyway
  have a beam, and rocks and ships hide it.
- **Your own ship:** its hits have 55 % of the light in the chase view, and nothing is drawn in the cockpit view.

## Where it works

| | Shield hits | Mining beam |
|---|---|---|
| High | full; edges fade softly into the hull | full: 4 threads (A) or 2 (B), 30 to 36 sparks, 14 puffs of dust |
| Medium | the same | 3 or 2 threads, 16 to 22 sparks, 8 puffs |
| Low | classic | simple: one thread, no sparks or dust |
| Browser | classic only | classic only |
| Android | can be chosen, **never tried on a device** | the same |

The soft edge at the hull needs the *Volumetric* effects setting, the default on the desktop. On *Enhanced*, on *Native* and in a VR
headset the hull cuts the light with a sharp line, as native does.

## Seen in a fight

HUD Modern and Classic with A; the same with B in `fight-modern-b.jpg` and `fight-classic-b.jpg`.

![Modern HUD](docs/reports/FX3_assets/fight-modern-a.jpg)
![Classic HUD](docs/reports/FX3_assets/fight-classic-a.jpg)

An 800x600 window (the crowded HUD text there is not new), all ten native miners, and the remodelled ones (the test pack lacked one,
number 3, which is native here):

![Small window](docs/reports/FX3_assets/small-window.jpg)
![Native miners](docs/reports/FX3_assets/miners-native-a.jpg)
![Remodelled miners](docs/reports/FX3_assets/miners-remodelled-b.jpg)

## Checked for the trailer

At 3840x2160 and close, at a quarter of the speed, with bloom on and off. This found and fixed: a hard line where the shield met the
hull, corners in the shield's outline, kinks in the blue threads, a straight edge in the glow on the rock, and a beam that switched on
and off within one picture. The clips and close-ups show the result. For soft shield edges, film with effects on High and Volumetric.

## Numbers for a Blender scene

Units are game units; *r* is half the ship's length, colours are RGB from 0 to 1.

**Both shield looks.** Surface: the ship's shield ellipsoid. Patch: a cap around the hit with a half angle of 66° for r up to 10, down to 34° for r from 160. Life
0.75 s; *t* runs from 0 to 1 over it.
- Colour (0.40, 0.74, 1.00), towards white where it is bright. Light on light like the *Screen* mode, never beyond white.
- Ring: its place, in half angles, is 1.05 · (1 − (1 − t)^1.8). It is past half way after 0.24 s.
- Flash: a spot of about a sixth of the half angle, fading with (1 − t)^1.5, in a wider glow that is nearly gone after 0.25 s.
- Everything fades over the outer 30 % of the patch, over the last quarter of the life, and within 7 % of r where the shield dips into the hull. It is up
  to twice as bright towards the outline, and soft on it.
- Several hits on one ship: each has 1 / (1 + 0.16 · (n − 1)) of its light.

**A, cells.** Hexagons 1 / 6.5 of the half angle across; their lines come up over the outer 15 %, brightest on the edge. The ring is 0.15 half angles wide. Cells behind it
flicker at random.
**B, ripples.** Three rings, 0.24 and 0.46 behind the first, at 100 %, 62 % and 36 %, each 0.05 to 0.1 wide and bent by soft noise.

**Both beams.** Unit width *u* = 0.045 · r, between 0.6 and 2.0. Never thinner than 1.5 pixels at 1080 lines (3 at 2160). Up in 0.12 s, out in 0.18 s.

| | A, blue arc | B, golden drill |
|---|---|---|
| Core colour, width | (0.80, 0.93, 1.00), 0.85 u | (1.00, 0.94, 0.74), 1.15 u |
| Glow colour, width | (0.22, 0.50, 1.00), 7 u | (1.00, 0.58, 0.14), 8 u |
| Threads | 4, 0.42 u wide, up to 0.20 r away, writhing at about 1 to 4 Hz | 2, 0.42 u wide, 0.11 r away, one turn in 29 units, 1.2 turns a second |
| Movement of the core | bends by up to 0.55 u, 2 to 3 Hz | straight; pulses every 39 units, 2 a second |
| Heat on the rock | (1.00, 0.62, 0.30), 7 u | (1.00, 0.50, 0.16), 8.5 u |

- Sparks: 0.35 to 1.05 s long, thrown at 16 to 58 u a second in a wide cone off the rock, braking quickly; white-hot, then orange (1.00, 0.62, 0.22), then dark
  red (0.55, 0.10, 0.02).
- Dust: 2.2 to 3.8 s, 3 to 6.5 u a second, growing from 2.4 to 9 u, from warm (0.88, 0.62, 0.42) to grey (0.42, 0.39, 0.36), at most 44 % dense (B: 55 %).

## Cost

**On a real card** (Intel Arc Pro B50, 1920x1080, High, measured at the review; milliseconds, drawing finished): **classic / A / B**.

| | |
|---|---|
| 1 hit | 0.02 / 0.04 / 0.04 |
| 4 hits on one ship, close | 0.05 / 0.08 / 0.09 |
| 40 hits on 10 ships | 0.09 / 0.13 / 0.15 |
| 1 miner | 0.03 / 0.24 / 0.14 |
| 12 miners | 0.04 / 1.08 (best round 0.27) / 0.18 |

The beam's cost is processor time. Measure in a window: the offscreen video driver keeps a small picture and cuts the rest off.

The numbers below are from the build machine, without a graphics card.

This machine has no graphics card: a program draws the pictures on the processor (llvmpipe, 4 threads),
and another job was running beside it. That says little about a real card, where such surfaces are usually far cheaper. Read the table as
"how much more than classic". Even classic measured between one and two times as long as on an earlier run, so small differences mean nothing.

Milliseconds for the effect alone at 1920x1080, Release build, middle of 25 rounds: **classic / A / B**.

| | Low | Medium | High |
|---|---|---|---|
| 1 hit | 0.30 / 0.25 / 0.30 | 0.29 / 5.90 / 5.70 | 0.25 / 4.49 / 5.74 |
| 40 hits (10 ships) | 1.37 / 1.24 / 1.14 | 1.61 / 7.59 / 9.37 | 0.99 / 4.74 / 5.69 |
| 1 hit filling the screen | 1.55 / 2.04 / 1.78 | 2.71 / 14.21 / 19.01 | 1.04 / 12.55 / 18.30 |
| 1 miner | 0.10 / 0.73 / 0.86 | 0.11 / 1.58 / 1.45 | 0.09 / 2.85 / 2.02 |
| 12 miners | 0.30 / 0.78 / 0.73 | 0.27 / 1.69 / 1.43 | 0.24 / 1.79 / 1.64 |
| 1 miner filling the screen | 0.15 / 1.69 / 1.48 | 0.15 / 2.95 / 2.69 | 0.22 / 3.25 / 2.16 |

- The new looks allocate nothing per frame. (Classic does: 64 bytes a beam and about 2 KB a hit; not touched.)
- 40 hits cost 3 to 5 ms of *processor* time here, most of it inside the software driver. On a real card this should shrink to a small part, but it is
  the first number to look at.
- The soft edge uses the depth picture the game already makes on Volumetric; it adds no pass.

## Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx`, last code | 0 warnings, 0 errors |
| Tool projects | 286 of 286 build, but **not in one run of `tools/build-tools.sh`**: it builds one after the other and hit the time limit here after 87, so the rest were built five at a time. This was before the trailer polish; the two proof tools were built again after it, and nothing else uses the new code |
| New tests (`FX3EffectLookTests`, 20 cases) | pass, 3 of 3 runs alone |
| Fast suite, once | 21,208 passed, 6 failed, 9 not run |
| Classic unchanged | 7 pictures (3 with shield hits, 4 with mining) are bit for bit those of the base commit |
| `check-port-additions.py`, `check-glossary-links.py`, `parity-scorecard.py`, `derive.py --check` | ok |
| `publish-guard.sh` | not run: it reads commits, and there is none. A search of the changed files for home paths, addresses and emails found nothing |

The six failures of the suite:

- `HelpOverlayTests.ControlsPage_fits_with_two_rows_of_headroom` (hlpControls, 720): **mine, fixed.** Two more keys made the text of the first controls page
  too small. They now stand under SYSTEM on the second page. That test and 197 around it pass; the whole suite was not run again.
- `P1091HudOverlapTests` 1920/default, Classic and Modern: known, with the hashes recorded in `docs/TEST_FLAKES.md`.
- `P1098SkyTests.Sky_and_both_HUDs_match…` black, native, hd: **not from this change, and not in the list as open.** The native case was run on the base commit
  `5c0918b8f` and fails there with the same picture value (`FDBCAA02…`). The other two were not tried there. Somebody should look at it.

No bot match was run; the proof tools could show everything.

## Still needs a person with a real graphics card

1. Done for the drawing alone (see Cost). Still open: the frame time in a full battle.
2. Done: A was chosen for both.
3. Watch the thin hexagon lines while moving, at 1080p without antialiasing; clips from here cannot settle shimmer.
4. Try a phone before the looks are offered on Android; try a VR headset.

## Notes beside the task

- The shader file was made by `tools/fx3-shield-shader/derive.py`, because `mgfxc` is not available here. After a change of `ShieldHit.fx`, run it again.
- On the *Enhanced* setting the game's depth picture holds the sideways position instead of the depth (known, `LinearDepth.DepthWorldView`);
  correcting it would give the soft edge there too, but would change the smoke.

## Where the code is

`Game1.EffectLooks.cs` (keys, order), `Rendering/ShieldHitRenderer.cs` with `Shaders/ShieldHit.fx`, `Rendering/MiningBeam.cs` and `MiningBeamRenderer.cs`,
`Rendering/RayMesh.cs` (the point on the rock), `Rendering/ShipNose.cs`, all under `src/Allegiance.ClientCore.Game/`. Pictures:
`tools/ng2-shield-flares-proof` and `tools/mining-bolt-proof`, mode `looks`. Tests: `FX3EffectLookTests.cs`.
