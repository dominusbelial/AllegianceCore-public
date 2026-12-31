# LA1: the start window

The desktop game opens with a launcher: a normal window of moderate size with the Mars pod, a large Play and a Settings button. Play works at once with the
defaults. It has no settings of its own except its colours and whether it is shown: every other row changes a value that the options menu, the Ctrl+F6 panel or
Alt+L already change, through the same functions.

## What it holds

- **First page:** Play (focused, Enter starts), Settings, Modern or Classic, and one line with what will start, for example "Modern, Best, borderless 5120 x 2160".
  The line says "own settings" when something else differs from the defaults. Escape or closing the window quits.
- **The pod** (`p1_pod`, one constant in `LauncherShip`) is drawn by the game's own ship renderer: the remodelled one for Modern, the original one for Classic and
  without a remodel pack. It turns 9 degrees a second at 30 pictures a second and stands still when the desktop asks for less motion. The window never waits for it.
  Over a whole turn it reaches at most 0.49 of its picture to each side, 0.31 up and 0.48 down (measured on both looks by `la1-start-proof check`); the first page keeps
  it 18 units from the right edge, at least 12 from the top and the bottom and clear of the buttons at every angle. On the settings pages it is a decoration at the edge and is cut off there.
  Its three artwork files are in the player packages (`packaging/artwork-manifest.txt`, with a test). Without them the window works as usual and that side stays empty.
- **The version**, quiet, under the name; in the settings in the upper right corner. It is the installed version that the game tells a server (`InstalledClientVersion`).
  A build that was not installed as a release says "Development build" and its commit. When the updater already has a newer version on disk the line adds "(1.0.1
  available)"; nothing is asked over the network for it.
- **Settings, Normal:** quality, how the game is shown, resolution, monitor (with more than one), VR headset, five volumes, mouse, colours.
  Borderless has one size only, the monitor's: plain text without arrows, and the line below says how to get another. The log has one line per monitor with the
  number of modes SDL reports.
- **Settings, Controls:** every action of the game's key page (F6) in its groups, a search, the standard keys and the mouse. See below.
- **Settings, Advanced:** nine sections. The lines come from the options menu and the Ctrl+F6 panel, so a new flag appears by itself, in the section "More" when no
  rule knows it. "Do not show this window again" is in the last section, away from everything else. Remodelled ships keep their own screen in the options.
- **Back to default settings** asks once. Pilot name, servers, passwords, keys, progress, recordings and look packs stay.
- **Safe settings:** 1280x720 in a window, quality Low, VR off.
- **Theme:** System, Light or Dark. System asks the desktop in the background (Linux: portal, then gsettings; Windows: `AppsUseLightTheme`; macOS:
  `AppleInterfaceStyle`), gives up after 1.5 seconds and is dark until there is an answer. A change is followed within seconds.
- Mouse, keys and gamepad work. Text has fonts of its own for 100 to 300 % (made from the bundled DejaVu, 7.9 MB built), so it is never enlarged.

## Keys

The Controls tab and F6 are two views of one thing: the same catalogue of actions, the same map, the same `keymap.json`. The launcher adds no action, name or key. What
differs is when a change is saved: at once here, with OK there, as in the original.

- Every action has a name a player can read ("Select weapon 3 / group"). All of them come from one place, `Rendering/InputActionNames.cs`: the description
  without its remarks, or a shorter name where that is long. The tab, F6 and their questions use it. What the name leaves out and the internal name
  (`ToggleWeapon3`, as in `keymap.json`) stand in the line below; the search finds both. The help keeps the full descriptions.
- W and S are "Thrust forward" and "Thrust backward", the original's names (`trekinput.cpp:1448-1449`): they do not change the set throttle. A search for "throttle"
  still finds them.
- Click a row or press Enter, then the new key, alone or with Ctrl, Alt or Shift. Escape or a click cancels. Ctrl, Alt and Shift alone are refused and the line below
  says why; Escape cannot be chosen, because it cancels. No other key is reserved. Mouse buttons stay fixed, as they are in the game.
- A key that is in use asks: "Swap the keys?", with both actions and the keys they will have. Cancel is the first answer.
- Typing anywhere on the tab searches: first the action on a key of that name (`F6`, `ctrl+t`), then names and explanations, then groups. Escape empties the search.
- "Back to the standard keys" asks first. "Standard keys" changes between the port's and the original's map, and asks when own keys would be lost.
- A connected joystick adds a row that opens the game's own joystick page. "Back to default settings" leaves all keys alone.

The key page of the game changed in two places: its last line and long explanations now stay inside the panel in small windows, and it takes keys again when it is
opened a second time (after OK or Cancel it used to show the list but react to nothing until the next start).

## VR

"VR headset" is off by default and saved as `VrHeadset` in `player.json`. The launcher is always on the monitor; Play attaches the headset. With the launcher switched
off, a saved "on" attaches it at the start. `--vr` and `ALLEGIANCE_VR=1` go straight to the headset as before, win for that run and are not saved; together with
`--start-window` the row says that they are the reason. Safe settings and "Back to default settings" switch VR off.

The line below the row comes from a look at the computer each time the page is opened, in the background: can the OpenXR loader be loaded, and has a headset's software
registered itself as the active runtime (the files or the registry value the loader itself reads). Nothing of VR is started for that, so "ready" does not say that a
headset is connected. Without one the game says so after Play and goes on flat; the switch stays on.

While a headset runs it sets the pace: VSync, frame limit and the pause in the background are off. The window on the monitor keeps its mode and size.
macOS has no VR path in the game and no row. **The Windows package has no OpenXR loader** (`openxr_loader.dll`), so VR needs that file beside the game there.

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
settings file or a player's preference skip it, as do `--vr`, benchmarks and captures. An unknown variable counts as a test. Programs that create `Game1` themselves
do not get it unless they ask. `--start-window` always shows it; `--safe-settings` shows it with the plainest settings.

The first start changes nothing in an existing profile: the new keys (`Window`, `OwnQuality`, `SkipStartWindow`, `LauncherTheme`, `VrHeadset`) appear in `player.json` only once
used. A player who had no saved window does get the borderless default.

## The menus after Play

- **Size:** the main menu and its pages, Options, key bindings, help, credits, career, recordings, connecting, side select, ready check and the quit question grow with
  the window: 1.0 at 1080 lines and below (pixel for pixel as before), 1.33 at 1440, 2.0 at 2160 and above, and never so large that less than 1280 units of width are left.
  Drawing and pointer use the same size. Text comes from fonts built at 1.33 and 2 times the size (417 KB, desktop only). The flight HUD, chat, radar and hangar still
  follow the desktop scale and "HUD size". The Escape menu, help, key bindings, credits, the Ctrl+F6 panel, the reconnect panel and the quit question share their code
  with the menus, so they grow in flight too. In a headset and in the browser the size stays 1.0.
- **Picture** (`visuals.menu.picture`, on in New and Best looking, off in the original's look): a painted Ga'Taraan fighter and an aleph
  (`Content/Menu/menu-background.jpg`, 3840x2160, 300 KB). Order: the player's own `menu.jpg` or `ALLEGIANCE_MENU_PICTURE`, this picture, the sky, black. It fills the
  window and keeps its shape; at 21:9 an eighth is cut off at the top and at the bottom, and ship and aleph stay whole. A change of look in the menu changes it at once.
  Freed on leaving the menus. Its red sky is a photograph under CC BY 4.0; the credit is in `CREDITS.md`, on the Credits page and on F12.
- **Sky** (`visuals.menu.sky`, on), without the picture: the sky chosen for the flight. Modern has the computed one, made in the background; it fades in. Classic has the original's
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
  scalings, nothing overlapping, contrast in both themes, the Controls tab against the key page, search, swap and reset, which starts attach a headset, desktop answers and a desktop that hangs, what the reset keeps, the 15 seconds.
- `tools/la1-start-proof check` drives the real client: every row by keys, pointer and pad, every advanced line, values against the options and the files,
  the questions, the next start, the reset, safe settings. It passes with a remodel pack (4,116 checks) and without (4,089).
  Keys: taking, refusing, swapping and resetting them by keyboard, each read back from the file; then a key changed in the launcher works in the main menu and in a
  skirmish, and its old key does not. VR: with a counter in place of a headset, nothing is attached before Play, and a headset that fails leaves the switch on.
  It also opens the menus at six sizes from 1024x768 to 5120x2160: nothing runs over the edge, and a click finds what is drawn there.
- `tools/la1-start-proof menus OUT SIZES` and `sides OUT SIZES` make pictures of the menus, side select and ready check; `cost SIZE` measures the menu's sky.
- `MenuZoomTests`: the size rule, rows inside the window and under the pointer at six sizes, and that the pages draw only through the helpers.
- `tools/la1-start-proof controls OUT SIZES` makes the pictures of Controls and of the VR row.
- `tools/la1-start-proof pictures OUT 1280x720@100,1920x1080@125,5120x2160@200`: seven views, light and dark. The hidden screen driver has one made-up monitor of
  1024x768, so the first page's line and the "Keep this window?" picture show sizes that no real screen has.
- Full MonoGame suite on a build machine that draws in software: 9,732 passed, 5 failed, 7 skipped of 9,744 (one of them, `VP1OptionsMenuScrollTests`, after its window was made higher for the longer Visuals page, in a run of its own). The five compare pictures pixel by pixel (`P1091HudOverlapTests`,
  two cases at 1920 wide; `P1098SkyTests`, three skies) and pass on an Intel Arc Pro B50. The skipped ones need files that machine does not have.
- Browser tests 1,035 and 69, updater tests 103, packaging tests 25: all passed. One of the 69 needs node, which the build machine lacks; it passed elsewhere.
- The desktop program itself, started hidden in five ways: plain and `--start-window` show the launcher, `--safe-settings` too, `--window` does not, and with the launcher
  switched off the game opens borderless. The plain start wrote no `player.json`. `--safe-settings` with a used profile kept the pilot's name, the volumes and the
  player's own quality, and made a saved full screen window and a custom quality safe.

- Picture tests on the B50: `BB3` 4, `MA022` 1, `MA027` 4 and `MA028` 8 passed; `P922` 1 passed, 1 skipped (it needs the HD pack). They had gone stale: the proof tools
  left the sky half set up, compared a faction picture or let the planet turn between two frames. Two were faults of the game, now mended: after a mesh upload the next draw
  could use that mesh's index buffer, so a ship could be missing for as long (`HdMaterialRenderer.Streaming.cs`); and the optional cockpit interior showed through the
  bar of the roll gauge, in Classic and Modern.

## Not verified

- **The menus' new size, sky and title in a visible window:** hidden pictures and checks only. The launcher, borderless and a skirmish before this change were tried on
  a real 5120x2160 Linux desktop and worked.
- **A real headset**, on any system. Play, the fallback and the look at the computer were tested with stand-ins; with the switch saved and the launcher off, the game
  reached a running session with Monado's simulated headset on Linux.
- **Borderless over the dock** of a real GNOME desktop: checked is what the game asks of SDL (its desktop full screen), not the picture on a monitor.
- **Windows and macOS**, including the theme, desktop scaling (`SetProcessDpiAwarenessContext`) and monitor names there.
- **Several monitors** and **desktop scaling on KDE:** tested with described monitors, not with real ones.
- **A real gamepad:** the check hands the pad's state to the window; no device was used. The same holds for a real joystick.
