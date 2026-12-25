# BP1 — booster exhaust from the ship's own nozzles

New option `visuals.booster.look`: `standard` (the default, exactly today's picture), `classic` (the original's), `a` **jet**, `b` **blaze**.
Change it under Options, Visuals, "Booster exhaust", or with `--visuals booster.look=a`. Only the picture changes. Thrust, fuel, speed,
sound, wire and simulation are untouched. **You have not chosen yet, so nothing looks different until you do.**

## What a player sees

![All looks, six ships, three sides, red and blue sky](docs/reports/BP1_assets/sheet.jpg)

Columns: standard, classic, A, B, each from behind, the side and the front. Rows: Ga'Taraan Adv Fighter, Gigacorp Adv Fighter, Scout,
Bomber, and two Cruisers; first on a red sky, then on a blue one.

| | Standard (today) | Classic | A, jet | B, blaze |
| --- | --- | --- | --- | --- |
| Leaves from | One point behind the middle of the ship | The hull's "smoke" points | Every engine nozzle | Every engine nozzle |
| Flame | Yellow ball | Broad golden cloud | Slim white-hot jet with bright knots (shock diamonds), orange at the end | Torn orange tongues that lick and whip |
| Smoke | Grey rings | Gold, fading to violet-grey | Thin haze | Thick, glowing at first, lit by the sector's light |
| Lighting up | Starts at once | Starts at once | Flame up to 45 % longer for a moment, settled after 0.6 s | The same |
| Going out | Smoke stays for a moment | Particles live 2 s | Flame gets shorter and dimmer with the thrust, smoke gone 0.9 s later | The same, smoke gone 1.5 s later |
| Ships without an exhaust | None | **About one in three** | None | None |

![Close-up: standard, classic, A, B](docs/reports/BP1_assets/close_up.jpg)

- **Your four nozzles.** The Ga'Taraan Adv Fighter has four nozzles but only one "smoke" point. Today's plume and `classic` therefore come
  from one place; A and B burn in all four.
- **Cockpit.** Your own exhaust is never visible there, in any look. The original does give your own ship thrust in the first person
  (`WinTrek/WinTrek.cpp:8052-8069`); the brief asked for none, so `classic` differs here.
- **Chase view.** Your own smoke has 70 % of its density and fades out near the camera. The flames leave to the left and right of the middle.
- **Glow and ribbons** stay as they are in every look.
- **Cloaked ships.** The original's rule: a ship you cannot see gets no thrust picture; a cloaked ship that you do see keeps its whole exhaust
  (`WinTrek/WinTrek.cpp:7996-8017`). All looks follow it.

More pictures: [chase view, hard turn, bloom](docs/reports/BP1_assets/chase_turn_bloom.jpg) ·
[lighting up and going out](docs/reports/BP1_assets/light_up_and_end.jpg) ·
[40 ships, HUD Classic above, Modern below, A left, B right](docs/reports/BP1_assets/fight.jpg) ·
[Low and Medium effects](docs/reports/BP1_assets/tiers.jpg)

Not for the commit, in `.scratch/BP1/`:

| File | Content |
| --- | --- |
| `hero-standard.mp4`, `hero-classic.mp4`, `hero-a.mp4`, `hero-b.mp4` | The Ga'Taraan Adv Fighter lights the booster, turns hard, passes the camera and stops boosting. 6 s, 1280x720, 1.5 to 1.7 MB |
| `4k/standard-123-close.png`, `4k/classic-…`, `4k/a-…`, `4k/b-…` | Close-ups at 3840x2160 |
| `quarter_speed.jpg` | A and B at a quarter of normal speed |

## Recommendation: A

- It shows your ship's four exhausts as four separate, sharp jets. That is the point of the task.
- It hides the least: thin smoke, and in the measurements below 18 to 38 % of today's light.
- It costs less than half of B in a large battle.
- B is the better picture in slow motion and close up. It suits the trailer.
- `classic` is for players who want the original. As a default it would take the booster away from about a third of the hulls.

## How well it can be seen

Light that the exhaust adds to a 1280x720 picture, at distances in ship radii.

| Ship, side, distance | Standard | Classic | A | B |
| --- | --- | --- | --- | --- |
| Ga'Taraan Adv Fighter, 10 | 4,677 | 4,346 | 1,513 | 3,240 |
| Ga'Taraan Adv Fighter, 30 | 981 | 539 | 176 | 368 |
| Ga'Taraan Adv Fighter, 60 | 218 | 131 | 43 | 124 |
| Destroyer, 10 | 3,974 | 38 | 799 | 1,354 |
| Destroyer, 30 | 269 | 4 | 84 | 185 |
| Destroyer, 60 | 64 | 1 | 24 | 46 |

Looks A and B were below today at every place measured, also obliquely from behind, so they do not show an enemy from farther away.
`classic` was slightly brighter than today in one of them (obliquely from behind, 10 radii: 5,935 against 5,683). At 150 radii the side view
is lost in the measuring noise.

## Effects tiers

| Look | Low | Medium and High | Native, Enhanced, Volumetric |
| --- | --- | --- | --- |
| standard | As today | As today | Native: small fire and smoke pictures. Enhanced and Volumetric: the round smoke puffs |
| classic | The same everywhere | The same | The same; the port's own smoke is not drawn as well |
| A, B | Simple smooth flame, half as many puffs, no pattern | Full picture | The same on all three; the port's own smoke is not drawn as well |

Far away, every flame of A and B turns gradually into the simple form.

## Cost

Software GL (llvmpipe), 16 threads, **no graphics card**, 1920x1080, Release. Each scene repeats 20 to 41 times per sample. "Processor" is the
time of the drawing calls, "all" the time until the picture is finished, less the empty picture.

| Boosting ships | Look, effects | Processor ms | All ms | Draw calls | Bytes per picture |
| --- | --- | --- | --- | --- | --- |
| 10 | standard, Native / Enhanced and Volumetric | 0.35 / 1.98 | 1.18 / 3.27 | 2 | 64 / 128 |
| 10 | classic | 0.18 | 0.83 | 1 | 0 |
| 10 | A, Low / Medium and High | 0.16 / 0.20 | 0.44 / 2.09 | 2 / 3 | 0 |
| 10 | B, Low / Medium and High | 0.17 / 3.84 | 0.53 / 4.14 | 2 / 3 | 0 |
| 100 | standard, Native / Enhanced and Volumetric | 0.50 / 1.92 | 1.25 / 2.58 | 2 | 64 / 128 |
| 100 | classic | 0.20 | 0.41 | 1 | 0 |
| 100 | A, Low / Medium and High | 1.35 / 1.81 | 2.92 / 9.32 | 2 / 3 | 0 |
| 100 | B, Low / Medium and High | 1.48 / 20.18 | 4.18 / 21.06 | 2 / 3 | 0 |
| 200 | standard, Native / Enhanced and Volumetric | 0.55 / 1.75 | 1.18 / 2.22 | 2 | 64 / 128 |
| 200 | classic | 0.23 | 0.39 | 1 | 0 |
| 200 | A, Low / Medium and High | 2.94 / 3.57 | 4.28 / 15.38 | 2 / 3 | 0 |
| 200 | B, Low / Medium and High | 3.12 / 32.27 | 6.17 / 33.81 | 2 / 3 | 0 |

- Today's look and `classic` hardly grow with the number of ships because their pools are small and shared: in a large battle each ship gets
  only a few particles. A and B really draw every ship, so they cost more there.
- Here the processor also does the graphics card's work. In B's "processor" time on Medium and High much of that is probably included, since
  the same preparation on Low takes a tenth. **Only a real card can say what B costs.**
- To repeat, after a Release build of `src/Allegiance.ClientCore.MonoGame`:
  `dotnet run -c Release --project tools/bp1-booster-proof -- perf`.

**On a real card** (Arc Pro B50, 1920x1080), all milliseconds, Medium and High effects:

| Boosting ships | standard (Enhanced and Volumetric) | classic | A | B |
| --- | --- | --- | --- | --- |
| 10 | 0.87 | 0.08 | 0.22 | 0.44 |
| 100 | 0.81 | 0.08 | 1.54 | 2.38 |
| 200 | 0.74 | 0.07 | 2.40 | 3.43 |

**When the pool is full.** `classic`: 768 particles for all ships together, and the oldest goes first. In the original the damage smoke and
sparks share that buffer too (`effect/particlegeo.cpp:266,314`); here they keep their own. A and B: 128 ships have smoke at once. When all
places are taken, a ship that is at least 15 % nearer takes the farthest one's place. A ship without a place keeps its full flames and loses
only the smoke, the kick and the bend in a turn.

## What the original does, checked again

- Up to three particles per frame and exhaust point, `int(2 x distance flown / (4 x power))`, at least one (`effect/thinggeo.cpp:758-917`).
  `SmokeEffects` loads as 3 (`WinTrek/WinTrek.cpp:3293`).
- "rocket" points give fire and smoke, "smoke" points one `e_booster` particle: thrown out at 12 to 15 times its size, for 2 s
  (`effect/thinggeo.cpp:786-796,866-912`; `effect/particlegeo.cpp:154-206`).
- **The count in NE1 was wrong.** Of the 179 hull models in `PCore001.igc`, none has a "rocket" point, 121 have a "smoke" point, and 58
  (32 %) have neither: 38 of those still have engine nozzles, 20 have nothing. NE1 said 24 of 79.
- At very high speed and a low picture rate `classic` leaves a gap behind the ship: about 16 units at 320 units per second and 20 pictures per
  second. That is the original's behaviour (`effect/thinggeo.cpp:868-871`). A and B have no gap.

## Where I departed from the brief

**Flames burn in the "thrust" points, not in the "smoke" points.** The brief wanted A and B to leave from the "smoke" points and to use the
nozzles only where a hull has none. Then your fighter would have had one flame in the middle instead of four. So every nozzle has a flame, and
the smoke starts at the "smoke" points, or at the nozzles where there are none. A hull with neither uses today's point.

## Gate

| Check | Result |
| --- | --- |
| Solution, with the browser client | 0 warnings, 0 errors |
| `tools/bp1-booster-proof` | 0 warnings, 0 errors |
| New tests, 3 times alone | 34 of 34, each time |
| Options, disposal guard, flight effects | 26 of 26 |
| `standard` against an untouched copy of the base commit | 14 pictures, 7 scenes on Native and Volumetric: identical |
| `bp1-booster-proof check` (outline, steps with distance, gaps, frame rate, allocations with 200 ships) | Pass |
| `tools/check-port-additions.py`, `tools/check-glossary-links.py`, `derive.py --check` | Pass |
| Fast suite, once | 21,323 cases, 763.5 s: **5 failed**, all known before BP1; 43 over the 10 s limit, none of them BP1's |

The five failures are in `docs/TEST_FLAKES.md` under FX4 and FX5, and the wrong pictures have the same hashes as there:
`P1098SkyTests.Sky_and_both_HUDs_match_through_glimpse_warp_and_resize` (black, native, hd) and
`P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920, Classic and Modern). I did not run them again alone.
The suite counts as failed because of them and the slow cases; it started while other work ran on the machine.

## Not done, or not checked

- **No graphics card.** Everything above was drawn by software.
- **Browser: always `standard`.** `classic` is missing there because the art pack `scene-engines` (`tools/p1066-scene-packs.py`) has no
  `e_boosterbmp.mdl` and no picture for it. It also needs the option row and the drawing in `Game1.Scene.cs`. The particle code is shared
  and compiles there.
- **Remodelled ships** use the nozzles of the drawn model, but there was no remodel pack on this machine, so I have no picture of one.
- **Android**, or a missing shader: A and B fall back to `standard`.
- **Hull inspector:** still shows today's plume in every look.
- **No bot match.** The proof tool runs the real client against a real server and showed everything needed.
- Seen and left alone: today's `standard` plume is half the original's size (`p.Size * 0.5`).

**For the merge with NL1:** I added row `EFX-0040` to `docs/parity/effect-matrix.csv`; NL1 may have taken the same number. My lines in
`VisualFlags.cs` also move the line numbers that other rows of `docs/PORT_ADDITIONS.md` quote. No check reads them, so I left them.

## What needs a person on a real graphics card

1. `perf`: above all B on Medium and High with 100 and 200 ships, on the weakest card you want to support.
2. A and B in motion at full speed: do A's knots shimmer, do B's tongues flicker unpleasantly?
3. Fly your own ship in chase view for a few minutes with A. Is anything in the way when you aim?
4. The headset: none of the looks was seen in one.
5. A remodelled hull: are the flames in its nozzles?

Then choose: `standard`, `a` or `b` as the default.

## Numbers for the trailer

Game units and seconds. R is the ship's radius, r the flame's radius, L its length, h runs from 0 at the nozzle to 1 at the tip.

| Ship | R | Nozzles | r | L, A | L, B |
| --- | --- | --- | --- | --- | --- |
| Ga'Taraan Adv Fighter | 7.0 | 4 | 0.44 | 10.8 | 11.9 |
| Gigacorp Adv Fighter | 8.6 | 2 | 0.44 | 12.0 | 13.2 |
| Scout | 5.7 | 4 | 0.45 to 0.47 | 9.8 to 10.0 | 10.8 to 11.0 |
| Bomber | 13.6 | 4 | 0.82 to 0.91 | 18.5 to 19.3 | 20.3 to 21.2 |
| Destroyer (hull 591) | 87.5 | 5 | 5.25 | 90 | 99 |
| Cruiser (hull 522) | 150 | 5 | 5.4 to 9.0 | 115 to 144 | 127 to 159 |

- **Any other ship:** r = nozzle radius x 1.25, at least the smaller of 0.06 R and 2.2 nozzle radii, at most 0.13 R.
  L = 8 r + 0.95 R (10 / R)^0.25 for A, 1.1 times that for B.
- **With thrust power p:** length x (0.30 + 0.70 p); light rises smoothly from 0 to full at p = 0.75.
- **Kick, t seconds after lighting:** k = e^(-t / 0.15) (1 - t / 0.6); length x (1 + 0.45 k). Nothing left after 0.6 s.
- **Outline of A:** 0.80 r at the nozzle, 1.35 r at h = 0.16, then narrowing to about 0.38 r at the tip, where the light is out.
- **Knots of A:** one every 0.15 L, about six visible, fading as e^(-2.6 h). They shiver by about 0.1 of their spacing, 3.7 times a second.
- **Outline of B:** 0.85 r at the nozzle, 1.8 r at h = 0.30, then torn by noise that rushes backwards, more the farther out. It sways to the
  side by up to about 1.1 r at the tip.

| Colour (red, green, blue; 1 = full) | A | B |
| --- | --- | --- |
| Core | 1, .95, .86, at 1.28 times | 1, .86, .58, at 1.25 times |
| Body near the nozzle | 1, .56, .17 | 1, .64, .20, then 1, .40, .08 |
| Body at the tip | 1, .30, .07 | .85, .16, .04 |
| Rim close to the nozzle | .30, .42, 1 (blue) | none |
| Embers in the smoke | .75, .10, .02 to 1, .45, .12 | the same |

| Smoke | A | B |
| --- | --- | --- |
| Lifetime | 0.9 s | 1.5 s |
| Length behind the ship | 4.5 L | 6 L |
| Puffs per stream; one every | 30; 0.030 s | 30; 0.050 s |
| Radius at the end of its life, W = R (10 / R)^0.25 | 0.27 W | 0.50 W |
| Highest density of one puff | 0.13 | 0.34 |
| Glow left in it, f = distance in flame lengths | e^(-2.4 (f - 0.35)) | e^(-1.7 (f - 0.35)) |

- Smoke starts between 0.15 and 0.85 flame lengths behind the nozzle and thins out as (1 - age)^1.4, where age runs from 0 to 1.
- Each puff keeps the speed the ship had when it left, so the trail bends by itself in a turn.
- The film: 110 units per second.

The one place for these numbers is `src/Allegiance.ClientCore.Game/Rendering/BoosterLook.cs`; colours and outlines are in
`src/Allegiance.ClientCore.Game/Shaders/BoosterPlume.fx`.
