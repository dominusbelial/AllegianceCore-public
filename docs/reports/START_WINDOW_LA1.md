# LA1: the start window

The desktop game opens with a launcher: a normal window of moderate size with the Mars pod, a large Play and a Settings button. Play works at once with the
defaults. It has no settings of its own except its colours and whether it is shown: every other row changes a value that the options menu, the Ctrl+F6 panel or
Alt+L already change, through the same functions.

## What it holds

- **First page:** Play (focused, Enter starts), Settings, Modern or Classic, and one line with what will start, for example "Modern, Best, borderless 5120 x 2160".
  The line says "own settings" when something else differs from the defaults. Escape or closing the window quits.
- **The pod** (`p1_pod`, one constant in `LauncherShip`) is drawn by the game's own ship renderer: the remodelled one for Modern, the original one for Classic and
  without a remodel pack. It turns 9 degrees a second at 30 pictures a second and stands still when the desktop asks for less motion. The window never waits for it.
- **Settings, Normal:** quality, how the game is shown, resolution, monitor (with more than one), five volumes, mouse, colours.
- **Settings, Advanced:** nine sections. The lines come from the options menu and the Ctrl+F6 panel, so a new flag appears by itself, in the section "More" when no
  rule knows it. "Do not show this window again" is in the last section, away from everything else. Keys and remodelled ships keep their own screens in the options.
- **Back to default settings** asks once. Pilot name, servers, passwords, keys, progress, recordings and look packs stay.
- **Safe settings:** 1280x720 in a window, quality Low.
- **Theme:** System, Light or Dark. System asks the desktop in the background (Linux: portal, then gsettings; Windows: `AppsUseLightTheme`; macOS:
  `AppleInterfaceStyle`), gives up after 1.5 seconds and is dark until there is an answer. A change is followed within seconds.
- Mouse, keys and gamepad work. Text has fonts of its own for 100 to 300 % (made from the bundled DejaVu, 7.9 MB built), so it is never enlarged.

## The game's window

The launcher itself is never full screen. The game's window is made after Play.

| Start | Window |
| --- | --- |
| Without arguments, nothing saved | borderless at the size of the monitor the launcher is on, in real pixels; also with the launcher switched off |
| Without arguments, a saved choice | the saved choice |
| `--window`, `--borderless` | the argument |
| Any other argument, a join link, tools and tests | 1280x720 in a window, as before |

Borderless is a full screen without a change of the monitor's mode (SDL's desktop full screen), so docks and panels of the desktop stay below the game, and it does
not disappear when another program gets the keys. A window that only has the monitor's size and no frame stayed under the dock of GNOME. "Full screen" differs from it
only at sizes other than the monitor's own: there the mode is switched, and the game is minimised while another program has the keys. `--borderless` stays a frameless
window for recordings a part of the screen wide; as large as the monitor it is the same as Borderless.

A newly chosen borderless or full screen asks "Keep this window?" after Play and returns to the launcher after 15 seconds without an answer. The default and an
accepted choice do not ask.

## When it is shown

At every start without arguments, until "Do not show this window again". Any argument, a join link, and any `ALLEGIANCE_*` variable that does not just name a path, a
settings file or a player's preference skip it, as do VR, benchmarks and captures. An unknown variable counts as a test. Programs that create `Game1` themselves
do not get it unless they ask. `--start-window` always shows it; `--safe-settings` shows it with the plainest settings.

The first start changes nothing in an existing profile: the new keys (`Window`, `OwnQuality`, `SkipStartWindow`, `LauncherTheme`) appear in `player.json` only once
used. A player who had no saved window does get the borderless default.

## The menus after Play

- **Size:** the main menu and its pages, Options, key bindings, help, credits, career, recordings, connecting, side select, ready check and the quit question grow with
  the window: 1.0 at 1080 lines and below (pixel for pixel as before), 1.33 at 1440, 2.0 at 2160 and above, and never so large that less than 1280 units of width are left.
  Drawing and pointer use the same size. Text comes from fonts built at 1.33 and 2 times the size (417 KB, desktop only). The flight HUD, chat, radar and hangar still
  follow the desktop scale and "HUD size". The Escape menu, help, key bindings, credits, the Ctrl+F6 panel, the reconnect panel and the quit question share their code
  with the menus, so they grow in flight too. In a headset and in the browser the size stays 1.0.
- **Sky** (`visuals.menu.sky`, on): the sky chosen for the flight. Modern has the computed one, made in the background; it fades in. Classic has the original's
  fire-coloured cloud. It sways 12 degrees to each side in five minutes, is darker behind pages of text, and is freed on leaving the menus. `menu.jpg` comes first.
- **Cost**, main menu at 5120x2160 on an Intel Arc Pro B50, two runs: 0.14 and 0.15 ms without the sky, 0.48 and 0.49 ms with it.
- **Window title:** "Allegiance".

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

## The cost of a borderless default

Best, the same scene and method, Intel Arc Pro B50, two runs per size in turn, 18 medians of 90 frames each:

| Size | Best, median | Lowest to highest |
| --- | --- | --- |
| 1280x720 | 2.27 ms | 2.08 to 2.58 ms |
| 5120x2160 (12 times the pixels) | 2.81 ms | 2.71 to 2.96 ms |

So 0.54 ms more on this card, where pixels are not the limit. On a card where they are, it can be far more; that was not measured.

## Left out: drawing smaller for Medium and Low

Medium, drawn smaller and enlarged, against Medium at its own size: 1920x1080 +0.12 ms (67 %) and +0.05 ms (50 %), 3840x2160 +0.78 ms (67 %) and +0.95 ms (50 %). It was
slower each time, because the enlarging costs more than the smaller picture saves here. No preset uses it; the option stays in the options. Measured with
`ma019-look-proof ... cost upscale`. It may pay on a slower card.

## Proof

- `LA1StartWindowTests`: Modern and Best against the definitions, preset contents, old profiles, which starts show the launcher, the default window, launcher sizes and
  scalings, nothing overlapping, contrast in both themes, desktop answers and a desktop that hangs, what the reset keeps, the 15 seconds.
- `tools/la1-start-proof check` drives the real client: every row by keys, pointer and pad, every advanced line, values against the options and the files,
  the questions, the next start, the reset, safe settings. It passes with a remodel pack (432 checks) and without (429).
  It also opens the menus at six sizes from 1024x768 to 5120x2160: nothing runs over the edge, and a click finds what is drawn there.
- `tools/la1-start-proof menus OUT SIZES` and `sides OUT SIZES` make pictures of the menus, side select and ready check; `cost SIZE` measures the menu's sky.
- `MenuZoomTests`: the size rule, rows inside the window and under the pointer at six sizes, and that the pages draw only through the helpers.
- `tools/la1-start-proof pictures OUT 1280x720@100,1920x1080@125,5120x2160@200`: seven views, light and dark. The hidden screen driver has one made-up monitor of
  1024x768, so the first page's line and the "Keep this window?" picture show sizes that no real screen has.
- Full MonoGame suite on a build machine that draws in software: 9,696 passed, 5 failed, 7 skipped of 9,708. The five compare pictures pixel by pixel (`P1091HudOverlapTests`,
  two cases at 1920 wide; `P1098SkyTests`, three skies) and pass on an Intel Arc Pro B50. The skipped ones need files that machine does not have.
- Browser tests 1,035 and 69, updater tests 103, packaging tests 25: all passed. One of the 69 needs node, which the build machine lacks; it passed elsewhere.
- The desktop program itself, started hidden in five ways: plain and `--start-window` show the launcher, `--safe-settings` too, `--window` does not, and with the launcher
  switched off the game opens borderless. The plain start wrote no `player.json`. `--safe-settings` with a used profile kept the pilot's name, the volumes and the
  player's own quality, and made a saved full screen window and a custom quality safe.

## Not verified

- **The menus' new size, sky and title in a visible window:** hidden pictures and checks only. The launcher, borderless and a skirmish before this change were tried on
  a real 5120x2160 Linux desktop and worked.
- **Windows and macOS**, including the theme, desktop scaling (`SetProcessDpiAwarenessContext`) and monitor names there.
- **Several monitors** and **desktop scaling on KDE:** tested with described monitors, not with real ones.
- **A real gamepad:** the check hands the pad's state to the window; no device was used.
