# AL1: three new looks for the aleph

## What a player sees

Today's aleph is a few thin blue smears around a star. Seen from the side it is a bow tie, and at some moments of its cycle it is hardly there.
There are now three other looks to choose from. All of them are blue whirlpools that turn and flow inwards, with the same star in the centre.
None is on until you pick it.

![All four, same camera and light](docs/reports/AL1_assets/compare.jpg)

- **A, deep well.** A funnel of glowing threads around a dark eye. You look down into it, and from the side you see the whole funnel: wide mouth, long tail.
- **B, spiral.** Two broad arms of gas and dark dust, like a small hurricane, sinking into the middle.
- **C, bent space.** A black hole in the sky. The nebula bends around it, and a few bright streams fall in.

**I would choose A.** It is the original's own idea, one funnel, made properly. It is the only one that says "aleph" from the front, the side and
behind without explanation, and it stays clear at 1,500 units. It costs less than half of B with one filling the screen. C has the most beautiful front view, but it
is the least like the original and has the weakest side view. B is the softest and fits a nebula best, but it costs the most and its side view is a vague bank of gas.

If A is chosen, I would turn its light down a little first. It is clearly brighter than today's aleph between about 1,500 and 5,000 units,
and it competes with the thin white ring of the Classic HUD.

### Switching

- In flight: **Alt+Y** goes classic, A, B, C and round again. The name shows for two seconds, and the choice is saved.
- Options, Visuals, row "Aleph look", in both HUD styles.
- At start: `--visuals aleph.look=a` (`classic`, `a`, `b`, `c`).

## Pictures and clips

All in `docs/reports/AL1_assets/`, taken from the real flight window with software rendering. I looked at every sheet, and at 12 frames of each clip.

| What | File |
| --- | --- |
| One sheet per direction, 300 to 5,000 units, with ship, station and rocks | [look-a](docs/reports/AL1_assets/look-a.jpg), [look-b](docs/reports/AL1_assets/look-b.jpg), [look-c](docs/reports/AL1_assets/look-c.jpg) |
| 8-second clips: rest, round to the side, fly through | [A](docs/reports/AL1_assets/a-tour.gif), [B](docs/reports/AL1_assets/b-tour.gif), [C](docs/reports/AL1_assets/c-tour.gif) |
| Bomb countdown at 20, 60 and 95 %, and the collapse | [bomb](docs/reports/AL1_assets/bomb.jpg) |
| Flying in, chase and cockpit | [chase](docs/reports/AL1_assets/dive-chase.jpg), [cockpit](docs/reports/AL1_assets/dive-cockpit.jpg) |
| Glimpse of the next sector | [glimpse](docs/reports/AL1_assets/glimpse.jpg) |
| Ships in front and behind | [ship](docs/reports/AL1_assets/ship.jpg) |
| HUD Classic, HUD Modern, small window | [classic](docs/reports/AL1_assets/hud-classic.jpg), [modern](docs/reports/AL1_assets/hud-modern.jpg), [small](docs/reports/AL1_assets/small-window.jpg) |
| Six in view, the simple form, the grey home aleph | [six](docs/reports/AL1_assets/six.jpg), [simple](docs/reports/AL1_assets/simple-form.jpg), [home](docs/reports/AL1_assets/type-homealeph.jpg) |

The clips are GIFs because this machine has no video encoder: 10 pictures a second and few colours. Judge smoothness in the game, not in the clips.

### Before and after, look A

| First version | Now |
| --- | --- |
| ![before](docs/reports/AL1_assets/a-before.jpg) | ![after](docs/reports/AL1_assets/a-after.jpg) |

The first version was too white and milky. Its threads melted together, and the side view was a pale solid cone that looked like plastic. Now only the brightest threads turn white, there
are dark gaps between the threads, the blue is close to today's, and light falls off with distance. The bigger repairs were in the others: C's first bending trick
cut its streams apart and drew a neon hoop, and B showed stripes from the side.

## The three directions

All three are drawn from noise and formulas; no picture was downloaded or copied. The flow has no start and no end, so there is no loop to notice.
Star, bomb countdown, type colours, position and direction are shared code, the same as today's.

| | A, deep well | B, spiral | C, bent space |
| --- | --- | --- | --- |
| Idea | Native's single funnel with a real throat | Arms of gas and dust that bend into the throat | Little matter; the sky itself bends |
| How | Two sheets: a wall of threads and a faster mist over it; both turn faster near the middle | A ray walks through a thick, curved cloud; dust absorbs light | A ray is bent by a mass behind the star, and looks up the sky where it ends |
| From far away | 20 instead of 34 steps | 24 instead of 44 steps | same steps, few pixels |

One flat square per aleph faces the camera, and the shape is worked out per pixel. Ships, rocks and stations in front of it cover it correctly.

### Cost

**There is no graphics card in this machine. These are not GPU times.** They are whole-frame times of software rendering at 1280x720 (best tenth of the
frames, machine busy with other work). Use them only to compare the looks with each other.

| ms per frame | today | A | B | C |
| --- | --- | --- | --- | --- |
| One filling the screen | 19.3 | 55.6 | 138.5 | 61.8 |
| Six in view | 23.6 | 30.5 | 41.7 | 32.0 |
| Simple form, one filling the screen | 13.1 | 17.1 | 21.9 | 11.8 |
| Simple form, six in view | 13.2 | 20.8 | 18.1 | 14.4 |

- No look allocates memory while drawing: 0 bytes per draw, both forms.
- The **simple form** draws the same shapes as plain meshes. It is used at the Low effects setting, in the browser, and when the shader cannot be loaded.
- C also keeps a picture of the whole sky (six faces of 1024x1024, one face redrawn every 1.5 seconds).

### Weak points

- **A:** brightest of the three; HUD marks over its threads are harder to read than today. The threads are a little regular when it fills the screen.
- **B:** by far the most expensive. From the side it is a soft bank with slight grain. Its dark dust arms show well on a bright nebula and vanish on black sky.
- **C:** from the side it looks like a funnel leaning on a faint dark ball. On a black sky there is nothing to bend, so only the streams remain.
  The simple form cannot bend the sky and shows a thin grey ring instead.
- **All:** from the front they look fuller than today's aleph (see the measurement).

## Is the entrance honest?

The area that takes a ship through is unchanged. It is a disc of the warp's radius with a cone behind it (native `Allegiance/src/Igc/modelIGC.cpp:127-130`,
`Allegiance/src/_Utility/HitTest.cpp:254-283`). The aleph is drawn at 2.5 times that radius, so the entrance is 0.4 of the drawn rim.

- In every look, the wall of the throat crosses the aleph's plane exactly at 0.4: **the mouth of the dark throat is the entrance.** A test checks this.
- The visible outline does get bigger. At 900 units today's reaches 0.56 to 0.76 of the rim, depending on the moment; the new looks reach 0.67 to 0.79 (taken before the last colour change).
- 95 % of the light, rim = 1:

| | A | B | C |
| --- | --- | --- | --- |
| Front | 0.70 | 0.73 | 0.67 |
| Side | 0.56 | 0.60 | 0.58 |

So the outer limit stays about where today's aleph has it at its fullest, but the new ones are always that full. As today, a pilot who aims at the outer
arms flies past.

## Fair play

- **Range:** the same distance and visibility rules apply to all looks. Beyond 10,000 units none is brighter than today's aleph at its own brightest.
  **Between 1,500 and 5,000 units they are brighter than today.** Light added, seen from the front (measured before the last colour change, which lowered it by 5 to 10 %):

| Distance | today | A | B | C |
| --- | --- | --- | --- | --- |
| 1,500 | 7 to 21 | 99 | 51 | 58 |
| 5,000 | 5 to 15 | 48 | 23 | 31 |
| 10,000 | 4 to 12 | 8.4 | 5.1 | 6.4 |
| 20,000 | 5 to 9 | 5.7 | 3.8 | 4.5 |

- **Ships in front** are never covered, and stand out as dark or lit shapes.
- **Ships behind** are harder to see than today. All three have a dark throat, and C's hides a ship completely. Today's thin aleph shows nearly everything
  behind it. This is a real change for someone lurking behind an aleph; everybody with the same look gets it, but a pilot on classic sees more.
- Shots, glows and engine trails behind an aleph are drawn over it, as today.
- **HUD:** numbers, gauges and target marks stay readable in Classic and Modern. The thin white ring of the Classic HUD partly disappears over A.

## Flying through

No cut from the near plane and no full-screen flash. Average picture brightness (0 to 255) rises from about 55 to 93 in A, 88 in C and 75 in B, against 64
today, and falls back on arrival. An early version of C turned the whole screen black; its dark now opens as you come close.

## Classic is unchanged

I compared the untouched build with this one: nine scenes in two settings, clocks stopped, same picture hashes. Two scenes cannot be compared by hash, because
the old build does not repeat itself there either: a spinning rock, and the bomb in one of the settings (where the new picture equals one of the old
build's two). The comparison was made before the last colour and shader changes to the new looks, which do not touch classic code.

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors, repeated after the last change |
| `tools/build-tools.sh` | all 264 built |
| New tests, 3 times alone | 20 of 20 each time, repeated after the last change |
| One fast suite | **Failed:** 20,164 cases, 9 failures; 50 over the time limit (19.8 s) |
| Shader, port additions, glossary links | pass |
| `scripts/publish-guard.sh` | not run, it only checks commits. I searched the new text files for home paths, addresses and emails: none |

The nine failures:

- **One was mine, and it was a rule, not a wrong picture.** `BB1CameraFacingTests` forbids reading camera axes from the view matrix's rows. My renderer did
  so to find the eye. It now uses `CameraAxes`; the test passes 3 of 3. The suite was not repeated, as the brief allows only one.
- `P1091HudOverlapTests`, two cases: known, with the same two hashes as in `docs/TEST_FLAKES.md`. They fail alone too.
- `ChaffTests` (probe launcher) and `LiveCombatWireTests` (kill credit): known flakes, pass 3 of 3 alone.
- Not in the list before; all pass 3 of 3 alone: `P1124HudInfoTests` (allocation), `ShipAsteroidCollisionTests` (connection time-out), `P899PublisherTests`,
  `MA043HitLocationTests` (tick hash). This work changes no server or HUD-model code. They are now in the list.

After the suite I also shortened the options label, so that it fits a small window, and renamed a method in the proof tool. I then drew all three looks again.

One of the new tests, the one that draws every look, is over the limit: 25 s in the suite, 7 to 11 s alone. It needs its own graphics process.

## What a person must look at in flight

1. **Speed on a real graphics card**, with an aleph filling the screen, above all B. Nobody has measured this yet.
2. Whether the movement is calm at a normal frame rate, for a minute at rest.
3. An enemy flying out towards you, and a ship waiting behind the aleph, with each look.
4. The Classic HUD ring over A.
5. C in a sector with a bright nebula and in one with a black sky.
6. A real bomb countdown. The pictures were made with a set clock.

## Notes

- **Not judged against SK1's new sky.** It is not in this base. I used the three existing skies.
- The plan counts 19 visual flags (`docs/plans/MODERN_ALLEGIANCE_PLAN.md:259`); the table now has 31 with this one. The rule it states, new looks off first, is followed.
- Seen in today's aleph and left alone, because classic must stay identical: its clock runs faster when more alephs are in view; its glimpse is
  a hard-edged square; and a station behind it is painted over it.
- The shader could not be compiled the normal way here (no `mgfxc`). `tools/al1-aleph-shader/derive.py` writes it, and `--check` confirms it.
- The Visuals options page has more rows than a 960x540 window can show, so the top rows run off the screen and over the title. It did so
  before; this adds one row. I saw the page at that size only.
- Pictures can be made again with `tools/al1-aleph-proof`; its options are at the top of `Program.cs`.
- `AL1_BRIEF.md` lies untracked in the tree, and `scripts/publish-guard.sh` refuses briefs, so keep it out of the commit. The guard also asks for the
  new pictures to be reviewed (`ALLOW_MEDIA=1`).
