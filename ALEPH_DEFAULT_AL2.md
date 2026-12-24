# AL2: look A is the standard aleph

## What a player sees

Alephs are now the deep blue funnel (look A), unless the player chose another look.

- **Near, up to 1,000 units:** exactly the pictures the owner approved.
- **Further out:** the same shape, threads and colour with half the light at 1,500 units. The white ring of the Classic HUD reads again.
- **In a small window** the aleph can now be found at 5,000 units. Before, it had almost disappeared there (see "Dimming").
- **Alt+Y** and the row "Aleph look" work as before. `classic`, B and C are still there and are unchanged.

![Old sky, Classic HUD: classic, A before, A now; 300, 800, 1,500, 3,000 and 5,000 units](docs/reports/AL2_assets/old-sky-classic.jpg)

All sheets have the same order. Rows: classic, A before, A now. Columns: 300, 800, 1,500, 3,000 and 5,000 units (the small windows start at 800).
I looked at every one.

| Sky | HUD Classic | HUD Modern |
| --- | --- | --- |
| Old (HD nebula), 1920x1080 | [sheet](docs/reports/AL2_assets/old-sky-classic.jpg) | [sheet](docs/reports/AL2_assets/old-sky-modern.jpg) |
| New sky, sun and sky light on, 1920x1080 | [sheet](docs/reports/AL2_assets/new-sky-classic.jpg) | [sheet](docs/reports/AL2_assets/new-sky-modern.jpg) |
| Old, window of 960x540 | [sheet](docs/reports/AL2_assets/small-window.jpg) | [sheet](docs/reports/AL2_assets/small-window-modern.jpg) |
| Old, simple form (Low effects) | [sheet](docs/reports/AL2_assets/simple-form.jpg) | |

The pictures were taken with all clocks stopped at one moment, when classic has about half of its average light.

## Brightness

Light the aleph adds to the picture, per area of its rim, from the front on a black sky at 1920x1080. Average of ten moments, one second apart; in
brackets the darkest and the brightest.

| Distance | classic | A before | A now | A now / classic | Simple form before | Simple form now |
| --- | --- | --- | --- | --- | --- | --- |
| 800 | 36 (7 to 71) | 71 | 71 | 1.97 | 76 | 76 |
| 1,500 | 32 (7 to 63) | 68 | 34 (29 to 44) | 1.06 | 72 | 37 |
| 3,000 | 31 (7 to 61) | 56 | 35 (30 to 45) | 1.11 | 58 | 36 |
| 5,000 | 29 (6 to 58) | 32 | 32 (28 to 42) | 1.10 | 33 | 33 |

**AL1's table was too low for classic.** It says "7 to 21" at 1,500 units. Classic's texture runs through a ten-second cycle
(native `effect/alephgeo.cpp:128`), and its light changes by a factor of nine on the way. Over the whole cycle it reaches 63. So A was about twice as bright as
classic, not five to fourteen times.

### Dimming

- Only the light goes down: nothing up to 4 rim radii (1,000 units), half from 6 (1,500 units). My first version also made the matter more
  transparent; on a red nebula that turned the blue to grey, so I dropped it. A ship behind the aleph is therefore as hard to see as before.
- At 5,000 units AL1's own fade already did enough, so nothing more is taken there.
- **One more change:** AL1's fade went by size in pixels, so a small window saw a much weaker aleph than a large one. A now fades by distance, as
  a 1080p window showed it. At 1080p nothing changes; small windows see more than before, larger screens a little less.
- The shader file is unchanged.

## The default, and what a stored profile can tell

- **A profile without `aleph.look` gets A.** That is everybody who has not saved a visual option since AL1.
- **A stored `classic` stays, and it is not always a real choice.** Until now, saving any visual option wrote all of them, so a player who changed only the dust since AL1 (in the tree since 2026-12-24)
  has `"aleph.look": "classic"` too. The file cannot tell the two apart. I keep classic: overriding a real choice is worse than
  missing the new look, and Alt+Y is one key away.
- **From now on the difference is stored:** the look is written only after the player chose one.
- An unknown name in the profile counts as never chosen and gives A. An unknown name after `--visuals` gives a warning and changes nothing.

I used a **named default** (`DefaultChoice: "a"`) and left the order alone. The order is also the order of the enum, the options row and Alt+Y. From A, the first
press goes to B, then C, then classic. The browser and Android use the same table and profile code; a test covers the browser's reader. Android was only
read, not run.

## Cost

**No graphics card here; these are not GPU times.** Whole-frame times of software rendering at 1280x720, median of 60 frames, machine busy with other work.

| ms per frame | Low: classic | Low: A | Medium: classic | Medium: A | High: classic | High: A |
| --- | --- | --- | --- | --- | --- | --- |
| One filling the screen | 13 | 15 | 14 | 64 | 29 | 78 |
| Six in view | 12 | 17 | 12 | 49 | 26 | 60 |

- **Low uses the simple form** and costs 2 to 5 ms more than classic here.
- Medium and High use the shader, about 35 to 50 ms more here. A real card does this work far faster, but nobody has measured it. If it is too slow on a weak card, the
  Low setting is the way out.
- No memory is allocated per draw, in either form.

The times were taken just before the fade was changed to go by distance. That changes one number per aleph and no drawing.

## Reference values changed, and why

| Where | Change | Why |
| --- | --- | --- |
| `VisualFlagsTests`, line of all flags | `aleph.look=classic` is now `a` | the new default |
| `AL1AlephLookTests`, default and unknown values | classic is now A | the new default |

No picture hash or golden value was changed. These proof tools compare with native or older classic pictures and now ask for `classic` by name:
`warp-visual-proof`, `warp-sampler-proof`, `p979-visual-proof`, `hd2-proof` (atlas), `p1123-aleph-proof` and `p1098-sky-proof`. The browser glimpse proof (`p1110-browser-atlas`) now draws the same look as its glimpse.

`al1-aleph-proof check` skipped its colour test unless the artwork path was an environment variable. It now finds the artwork as every other tool does. The same tool got
`t=` (a clock per picture) and `join` (sheets from two builds).

Corrected documents: `docs/PORT_ADDITIONS.md` (approved by the owner 2026-12-24), `docs/VISUAL_OPTIONS.md`, `GLOSSARY.md`, and two rows in `docs/parity` that
described the classic funnel as what a player sees. AL1's report is left as it was.

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| All 269 tool projects | 0 warnings, 0 errors, in **one parallel MSBuild run** in place of `tools/build-tools.sh`. The script builds the same projects one by one; I stopped it after 63, because it would have taken about half an hour more |
| New and changed tests, 3 times alone | pass each time (225 client tests in the four classes, 2 browser tests) |
| One fast suite | **Failed:** 20,522 tests, 1,350 s, 7 failures; 61 over the time limit, none of them new here |
| Shader, port additions, glossary links, parity tables | pass |
| `docker compose config` | not run, no Docker here; nothing it covers was changed |
| `scripts/publish-guard.sh` | not run, it only checks commits. I searched the new and changed files for home paths, addresses and emails: none |

The seven failures:

- **Three were mine:** `P1098SkyTests`, black, native and HD sky. Their recorded frames hold the glimpse through an aleph, and its disc follows the look. The untouched
  commit passes. The proof (`p1098-sky-proof`) now asks for `classic` by name, and **the recorded values pass unchanged**, 3 of 3. The suite was not repeated, as the brief
  allows only one.
- `P1091HudOverlapTests`, two cases: known, with the same two hashes as in `docs/TEST_FLAKES.md`. They fail alone too.
- `TeammatePositionBroadcastTests` (commanded movement) and `NpcAutoLaunchLiveTests` (docked miner): known flakes, pass 3 of 3 alone.

The training gate was not run: no lesson was changed.

## What still needs a person

1. **Speed on a real graphics card**, above all a weak one, with an aleph filling the screen on Medium and High.
2. The way in from 1,500 to 1,000 units: the light doubles over 500 units. The tests find no step; whether it feels natural is for the eye.
3. Players who saved an option since AL1 stay on classic. If you want them on A as well, that is a decision for you.
4. A headset and an Android device.

## Notes

- `AL2_BRIEF.md` lies untracked in the tree; keep it out of the commit. `scripts/publish-guard.sh` will ask for a review of the new pictures.
- A few captures showed a red flash over the whole screen, in the old build too and with classic. I did not look for the cause; I took those pictures again.
