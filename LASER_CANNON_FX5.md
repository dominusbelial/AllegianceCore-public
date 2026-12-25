# FX5 — a stronger laser cannon bolt for the big ships

New option `visuals.laserCannon.look`: `standard` (exactly the picture before FX5), `a` **electric** (the default: the owner chose it on 2026-12-24), `b` **dense plasma**. Change it
under Options, Visuals, "Laser cannon", or with `--visuals laserCannon.look=a`. It covers four weapons and no others: Lsr Can 1 and 2,
Mini-LC 1 and 2. Only the picture changes. Position, speed, lifetime, hits, simulation, wire and sounds are untouched.

## What a player sees

![All four weapons on a red and a blue sky](docs/reports/FX5_assets/sheet.jpg)

Left half: dark red sky, right half: blue sky. In each half the columns are classic, today, A, B. The rows are the four weapons at 170,
then 600, then 1,500 units. The pictures at 600 and 1,500 are enlarged (2.5 and 4.8 times).

| | Today | A, electric | B, dense plasma |
| --- | --- | --- | --- |
| Body | Thin, evenly coloured rod | White-hot spear in a wide red or orange glow | Thick tongue of glowing matter with white-hot patches |
| Head | Blunt end of the rod | Brightest place, short rounded nose | Broad, white-hot, rounded |
| Tail | As bright as the head | Thins out, cools from white to the weapon's colour | The same, in torn strands |
| Movement | None | Slow swellings, three heavy lightnings around the body, a new path 7 times a second | The surface boils and drags backwards |
| Straight at you | Small star shape | Round white light, single lightnings leap from it | Round glowing disc |

- **Not longer.** The bolt covers the same 250 units as today's model, from the same place to the same place.
- Level 2 is 1.4 times as thick as level 1. The Mini-LC is 0.6 times as thick as the cannon, and only the front 60 % of it burns.
- The muzzle flash is about twice as large as an ordinary one and lasts 0.12 s instead of 0.09 s. On the ship you fly, or whose turret you
  man, it has 35 % of the light and fades out completely closer than 10 units.

![Bolts passing the camera, A above, B below](docs/reports/FX5_assets/past_the_camera.jpg)

More pictures: [end on](docs/reports/FX5_assets/end_on.jpg) · [own guns, chase and cockpit](docs/reports/FX5_assets/own_guns.jpg) ·
[fight, Classic HUD](docs/reports/FX5_assets/fight_classic_hud.jpg) · [fight, Modern HUD](docs/reports/FX5_assets/fight_modern_hud.jpg) ·
[bloom off (left) and on (right)](docs/reports/FX5_assets/bloom_off_on.jpg)

Not for the commit, in `.scratch/FX5/`:

| File | Content |
| --- | --- |
| `laser_cannon_a.mp4`, `laser_cannon_b.mp4` | A cruiser fires Lsr Can 2 past the camera, then at a station. 6 s, 1280x720, 1.3 MB each |
| `laser_cannon_a_4k.jpg`, `laser_cannon_b_4k.jpg` | Close-up at 3840x2160 |
| `quarter_speed.jpg` | Both looks at a quarter of normal speed, as a row of pictures |

## Recommendation: A

- It belongs with shot look A, which you made the default: the same white core and lightning, only heavier.
- The white core separates the bolt from a red sky. B is mostly red there and sinks into it at middle distance.
- B is the better single picture close up and in slow motion. It suits a trailer shot.

You chose A on 2026-12-24. It is the default.

## How well it can be seen

"Light" is the sum of what one bolt adds to a 1920x1080 picture, seen from the side.

| Weapon, distance | Classic | Today | A | B |
| --- | --- | --- | --- | --- |
| Lsr Can 1, 150 | 6,833 | 8,305 | 21,026 | 13,648 |
| Lsr Can 1, 600 | 429 | 476 | 1,305 | 905 |
| Lsr Can 1, 1,000 | 152 | 166 | 363 | 310 |
| Lsr Can 1, 2,000 | 39.7 | 42.8 | 23.5 | 23.6 |
| Lsr Can 1, 5,500 | 4.5 | 4.5 | 4.0 | 4.0 |
| Lsr Can 2, 600 | 707 | 715 | 1,688 | 1,129 |
| Lsr Can 2, 2,000 | 65.6 | 67.1 | 52.6 | 51.3 |
| Mini-LC 1, 600 | 430 | 477 | 499 | 428 |
| Mini-LC 1, 2,000 | 39.3 | 42.5 | 16 | 16 |
| Mini-LC 2, 600 | 708 | 715 | 749 | 506 |
| Mini-LC 2, 2,000 | 63 | 64.4 | 29.7 | 29.7 |

- Which bolts are drawn, and how far, is the same code as before. At the measured distances from 2,000 units on, A and B are fainter than today.
- Between about 200 and 1,000 units a full cannon's bolt is two to three times as bright as today. That is what "stronger" means here, but
  it is also easier to notice there. `ShotLookShape.CannonFar` is the one place to change it.
- These numbers were taken before the last correction (depth of bolts that pass the camera). It does not change a bolt seen from the side.

## Cost

Software GL (llvmpipe), 16 threads, **no graphics card**, 1920x1080. "Processor" is the time of the drawing calls. "All" is the time until the
picture is finished, less the empty picture. Medium and High draw the same.

| Bolts | Effects | Look | Processor ms | All ms | Draw calls | Bytes per picture |
| --- | --- | --- | --- | --- | --- | --- |
| 20 | Low | standard | 0.258 | 0.62 | 21 | 5,600 |
| 20 | Low | A / B | 0.104 / 0.082 | 0.40 / 0.34 | 1 | 0 |
| 20 | Medium, High | standard | 0.265 | 0.63 | 21 | 5,600 |
| 20 | Medium, High | A / B | 0.127 / 0.120 | 0.75 / 0.70 | 2 | 0 |
| 200 | Low | standard | 2.063 | 5.69 | 202 | 56,000 |
| 200 | Low | A / B | 0.489 / 0.477 | 3.75 / 3.68 | 2 | 0 |
| 200 | Medium, High | standard | 2.161 | 6.18 | 203 | 56,000 |
| 200 | Medium, High | A / B | 0.510 / 0.514 | 9.04 / 6.57 | 3 | 0 |

A and B take about a quarter of the processor time with 200 bolts and allocate nothing. They colour more pixels: with 200 bolts on Medium or
High, A took about 50 % longer in all than today, on a processor that does the graphics card's work. To repeat on a real card, from the
repository root: `dotnet run --project tools/fx4-shot-proof -- perf cannons`.

**On a real card** (Arc Pro B50, 1920x1080, three runs that agree within 0.04 ms; `perf cannons` now draws each scene ten times per sample):

| Bolts, Medium and High | Processor ms | All ms |
| --- | --- | --- |
| 20, standard / A / B | 0.05 / 0.01 / 0.01 | 0.06 / 0.06 / 0.05 |
| 200, standard / A / B | 0.30 / 0.07 / 0.07 | 0.34 / 0.49 / 0.32 |

## Numbers for the trailer

R is the outer radius of the glow, in game units. h runs from 0 where the burning part starts to 1 at the head; u is the distance behind the head in R.

| | Lsr Can 1 | Lsr Can 2 | Mini-LC 1 | Mini-LC 2 |
| --- | --- | --- | --- | --- |
| R | 6.0 | 8.4 | 3.6 | 5.04 |
| Length drawn | 250 | 250 | 250 | 250 |
| Burning part | 250 | 250 | 150 | 150 |
| Main colour (0 to 1) | 1, .316, .04 | 1, .103, .04 | 1, .316, .04 | 1, .103, .04 |
| Second colour of the skin | the same | 1, 1, .04 | the same | 1, 1, .04 |
| Speed, units per second | 3,000 | 3,000 | 3,000 | 3,000 |
| Lifetime, s | 0.5 | 0.5 | 0.333 | 0.333 |
| Shots per second and gun | 12 | 12 | 12 | 12 |

- **Outline** (share of the full thickness): (0.12 + 0.88 h^0.75) x (0.42 + 0.58 sqrt(min(1, u / 3.5))).
- **Light along the bolt**: 0.10 + 0.90 h (0.55 + 0.45 h), faded to nothing over the last 10 % of the tail.
- **A**: white core of half width 0.17 R times the outline. Body swells by up to 27 % either way. Three lightnings, up to about 0.6 R from the axis,
  new paths 7 times a second; seen end on, three series of leaps, 5 a second each.
- **B**: body of radius 0.36 R times the outline, its edge moving between about 0.7 and 1.3 of that. The pattern drags backwards.
- **Hot colour**: 60 % of (main colour with 22 % of the second colour) and 40 % of (1, .72, .45); the hottest places go on to (1, .97, .94).
- **Flash**: radius 3 + 1.4 R, at most 1/16 of its distance from the camera (1/28 for your own). Light (1 - t / 0.12 s) squared. A thin ring runs
  outwards from 0.25 to 1.2 radii. None beyond 700 units.

## What was wrong on the way

The first clips showed bolts cut off in mid-air as they passed the camera. A quad that reaches behind the eye got a depth outside the visible
range. That is corrected, and `fx4-shot-proof check` now has a rule for it: it passes now and failed dozens of times when the old depth was put back for a try.

## Checks

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| Default draws the same pixels as before | 388 fixed pictures of every shot type, base against new: identical hashes. Also 6 pictures of the four cannons in the game itself with `shots.look=classic`: identical |
| `fx4-shot-proof check` (also run by `FX4ShotLookTests`) | pass: nothing before the muzzle, head at the model's end, at least 1.5 pixels wide, hidden by a hull, no allocations |
| New tests and their neighbours (116) | pass, 3 of 3 runs alone |
| One fast suite | 21,284 cases, 722 s: 7 failed, none from this work. Five are the known golden mismatches (`P1098SkyTests` three times, `P1091HudOverlapTests` 1920/default twice) with the recorded pictures. `TurretGunnerFireLiveTests` and `MinerDecisionCycleLiveTests.Accepted_return_to_base_slot_cleared_on_dock` failed under load and pass 3 of 3 alone. 25 cases went over the 10 s limit under load, one of them `FX4ShotLookTests.Every_look_keeps_the_rules_when_drawn` (11.7 s); I shortened the new rule in it afterwards, and it takes about 3 s alone. See `docs/TEST_FLAKES.md` |
| Glossary links, port additions, shader translation | pass |

Looked at: both skies, near to far, end on, quarter speed, bloom on and off, Low, own guns in chase and cockpit, a busy fight with the Classic and the
Modern HUD, an 800x600 window. No bot match was run.

## Decisions to know about

- **No key.** Alt+N was free in both layouts, but one more line makes the 720p help page too small to read (text scale 0.50; its test fails).
- Browser and Android as with FX4: the browser has no such row, Android always draws the original.
- `standard` follows "Weapon shots". A and B replace the bolt whatever "Weapon shots" says, also `classic`.

## Found, not changed

- **The model is drawn longer than in native.** Native scales it to the type's radius: `SetRadius` divides by the distance of the farthest corner, 250
  (`engine/geometry.cpp:408-418`, `effect/thinggeo.cpp:1053,1185-1187`; called from `Igc/projectileIGC.cpp:55` through
  `WinTrek/trekigc.cpp:1707-1722`). That gives 125 units for a cannon and 75 for a Mini-LC. The port draws both at 250. `standard` had to
  stay as it is, and A and B follow the drawn 250. If the length is corrected, A and B follow by themselves.
- In every look a bolt disappears for the short moment (about 0.015 s) in which its rear end passes within 140 units beside the camera (`ProjectileCameraCull`).
- Today's glow (FX4) can fill a rectangle of the screen when the camera is exactly inside the beam.

## Needs a person with a real graphics card

1. The cost: the command above, on Medium and High.
2. Whether the flash is comfortable over minutes of firing, in the cockpit and in a turret. The turret seat itself was not pictured; its rule is
   the same as the pilot's.
3. Whether the stronger bolt between 200 and 1,000 units feels fair.
4. A headset: not tried.
5. Decided on 2026-12-24: A is the default.
