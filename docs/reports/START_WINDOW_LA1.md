# LA1: the start window

The desktop game now opens with one window for the choices a player wants before playing. It has no settings of its own: every row changes a value that the
options menu, the Ctrl+F6 panel or Alt+L already change, through the same functions.

## What it holds

- **Normal:** Play, Experience (Modern or Classic), Quality (Best, High, Medium, Low, Your own), Window (in a window, borderless, full screen), Resolution,
  Monitor (with more than one), five volumes, mouse sensitivity and inversion, "Do not show this window again", safe settings, Quit.
- **Advanced:** four lists (pictures and effects, graphics and HUD, sound, game and chat). The lines come from the options menu and the Ctrl+F6 panel, so a new
  flag appears by itself. Screens of their own (keys, remodelled ships) stay in the options.
- **Experience** is the whole-look switch. Without a remodel pack it works too, for everything but the hulls; Alt+L still needs a pack.
- **A new window** asks "Keep this window?" and goes back by itself after 15 seconds. Only an accepted window is saved.
- Keys, mouse and gamepad work. Below 1280x720 a list scrolls; above it the window grows with the picture.

## When it is shown

At every start without arguments, until "Do not show this window again". Any argument, a join link, and any `ALLEGIANCE_*` variable that does not just name a path, a
settings file or a player's preference skip it, as do VR, benchmarks and captures. An unknown variable counts as a test. Programs that create `Game1` themselves
do not get it unless they ask. `--start-window` always shows it; `--safe-settings` goes back to 1280x720 and quality Low and shows it.

An existing profile is not changed by the first start: the three new keys (`Window`, `OwnQuality`, `SkipStartWindow`) appear in `player.json` only once used.

## The presets

| Quality | What differs from Best | 1920x1080 | 3840x2160 |
| --- | --- | --- | --- |
| Best | nothing; the defaults of a new player | 2.2 to 2.5 ms | 2.6 to 4.0 ms |
| High | distant ships as sprites or simpler meshes | -0.44 ms | -0.08 ms (nothing measurable) |
| Medium | as High, effects detail Low, 512 MB for detailed textures | -0.72 ms | -0.75 ms |
| Low | as Medium, no detailed textures | -0.94 ms | -0.88 ms |

Single settings against Best, same scene:

| Setting | 1920x1080 | 3840x2160 |
| --- | --- | --- |
| Effects detail Low | -0.54 ms | -0.57 ms |
| Simple distant ships | -0.48 ms | 0.00 ms |
| No detailed textures | -0.20 ms | -0.10 ms |
| HD lighting on (not in any preset) | +0.30 ms | +1.42 ms |

**How:** `ma019-look-proof fleet OUT 1920x1080 pbr modern-hud 36 cost`, and with `single` at the end. Intel Arc Pro B50, Mesa, 36 remodelled ships in view, Modern
HUD, hidden window. Each number is the difference of two medians, each over three rounds of 90 frames, Best and the other setting in turn; the clock stops when the
card has finished.

**What the numbers do not say:**

- The scene has no explosions, shots or visible sky, where effects detail should matter more. That was not measured.
- One fast card on a computer in use. The first 4K run (High) was noisy: Best took 2.9 to 4.0 ms there. No frame rates for slower cards follow from this.
- The 512 MB limit never applied: the scene kept about 335 MiB of detailed textures at 1080p and 414 at 4K. With HD lighting it is 1120 MiB, where it would.
- Turning detailed textures off does not free the loaded ones at once (the scene still held them).

Best has antialiasing and HD lighting **off**, because that is today's default. A first draft gave High a fixed 1024 MB for textures; it saved nothing and could have been
more than the automatic limit under Best on a small card.

"Your own" is any other mix. It is kept while the presets are tried. A benchmark result the player took over is applied again at every start, so a preset is
written there too; otherwise it would be gone at the next start.

## Proof

- `LA1StartWindowTests`: Modern and Best against the definitions, preset contents, old profiles, which starts show the window, window sizes and
  monitors, scrolling and pointer, the 15 seconds.
- `tools/la1-start-proof check` drives the real client: every row by keys, pointer and pad, every advanced line, values against the options and the files,
  the question (kept, refused, unanswered), the next start, a benchmark result, safe settings. It passes with and without a remodel pack.
- The desktop program itself, started hidden in seven ways: plain, `--window`, an unknown `ALLEGIANCE_*` variable, switched off, `--start-window`, `--safe-settings` and
  the plain start after it. The window came where it should, and a plain start wrote none of the new keys.
- Full MonoGame suite: 9,656 passed, 4 skipped, 0 failed. Browser tests 1,035 and 69, updater tests 103, packaging tests 25, all passed.
- `tools/la1-start-proof pictures OUT 1280x720,1920x1080,5120x2160`: pictures of both tabs, the Classic side and the question.

The hidden screen driver keeps its first 800x480 surface, so the picture tool draws the frame into a texture and the cost tool makes the first surface large.

## Not verified

- **A visible window.** Everything ran on SDL's hidden driver with one made-up monitor. Real full screen, a changed screen mode, borderless placement and the desktop's
  own rules (Wayland does not let a program place its window) need a try by hand.
- **Windows and macOS**, including the names and sizes of monitors there.
- **Several monitors:** the rules are tested with two described ones, not with real ones.
- **A real gamepad:** the check hands the pad's state to the window; no device was used.
