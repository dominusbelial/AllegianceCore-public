# MA-013: Joystick binding screen

Branch `claude/MA013`, base `f15498edf`. Nothing is committed. No real joystick was available: every result below
comes from fake devices, fed in where the game reads real ones.

## What a player gets

Press **F6** for Controls, then **J** with a joystick connected. The page shows:

- each connected device, the profile it uses, and its axes, buttons and hats moving live;
- pitch, yaw, roll and throttle, and every command a joystick can do, with what each is bound to and what it is doing now.

**To bind something,** pick a row, press Enter, and move or press the control. For an axis the page says which way to
move it ("Move the control all the way to the RIGHT, to turn right"), so the direction comes out right without
thinking about "invert". A separate stick and throttle need no extra step: the device you move is the one that is bound.

**If the control is already used,** the page says for what, and you choose: use it here only, use it for both, or cancel.

**Other keys:**

| Key | Does |
| --- | --- |
| A | adds a second button or hat direction to a command |
| Del | clears a binding |
| I | inverts an axis |
| Left, Right | change an axis's dead zone by 2% |
| R | resets a device to its built-in profile, after a question |
| Space | saves |
| Esc | goes back; asks first if there are unsaved changes |

Saved bindings work at once and the next time the game starts. You can unplug a device with the page open; your changes stay.

**Without a joystick** the Controls screen has one new line: "No joystick connected. Plug one in to set it up here."
In a small window the line takes about one row from the key list. Nothing else changes.

| | 1920x1080 | 800x480 |
| --- | --- | --- |
| Classic | ![live values](docs/reports/MA013_assets/4-live-classic-1920x1080.png) | ![live values](docs/reports/MA013_assets/4-live-classic-800x480.png) |
| Modern | ![live values](docs/reports/MA013_assets/4-live-modern-1920x1080.png) | ![live values](docs/reports/MA013_assets/4-live-modern-800x480.png) |

A control that is already used: [Classic](docs/reports/MA013_assets/3-conflict-classic-800x480.png),
[Modern](docs/reports/MA013_assets/3-conflict-modern-800x480.png). No joystick:
[Classic](docs/reports/MA013_assets/1-controls-no-stick-classic-800x480.png),
[Modern](docs/reports/MA013_assets/1-controls-no-stick-modern-800x480.png).

## Choices I made

**Saving**

- Only the values you changed are edited in `joystick.json`. Comments, layout and fields the game does not know stay.
- The file is written beside the old one and then swapped in. The previous version is kept as `joystick.json.bak`.
- A broken file is shown with its error and left alone. Saving over it asks first, and it is then kept as the `.bak`.
- The file now sits beside `player.json` even when `ALLEGIANCE_PLAYER_SETTINGS` moves that file. Before, it ignored the
  setting. For a normal player the folder is the same.
- Saving one device never changes another connected device. If two of them shared one entry in the file, it is split.

**Binding**

- Rebinding a row replaces what it had on every connected device. `A` adds instead.
- A diagonal on a hat is its own direction. The page waits 0.15 s for the hat to settle, so up-right is not taken as up.
- A button held when you leave the page does nothing until you let go, so saving never fires a shot.
- The four side thrusters can also take a small stick.
- `deadZone` is a new optional value on an axis in the file, 0 to 0.9. Without it an axis keeps 0.1. Older versions of
  the game ignore it.

**Compared with native**

- Native has this as its input map dialog (`Allegiance/src/WinTrek/trekinput.cpp:1631`). Kept from it: Enter to bind,
  Delete to clear, Space for OK and Escape to cancel (`:3012-3027`), and the check for a control already in use
  (`:2613-2620` for buttons, `:2666-2672` for axes).
- Added: live values, "use it for both", direction prompts, reset for one device, and a dead zone for each axis.
  Native has one dead zone for all axes, set to 0.04, 0.1 or 0.3 (`Allegiance/src/WinTrek/WinTrek.cpp:93-98`).

## Limits

- Two devices with exactly the same name share one profile, because profiles match by name.
- A hat's centre position, and an axis used as a switch for anything but the side thrusters, can still only be bound
  in the file. The page shows them and keeps them.
- In the unfinished Jet style, which is off by default, the HUD shows through the page. That style does not paint panel
  backgrounds; I left it as it is.

## Found on the way, not changed

- In flight, Escape closes the Controls screen without cancelling it: key changes you did not save are not discarded
  (`src/Allegiance.ClientCore.Game/Game1.FlightInput.cs:602`). I read this in the code and did not test it.
- At 800x480 the Controls screen's title, descriptions and key hints run outside its panel, as they did before.
- The plan said hats were not bound, but MA-014 had already done that. I corrected the plan and marked MA-013 done.

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| Tools build | all 233 build, no errors or warnings; see the note below |
| New tests (`MA013JoystickPageTests`), alone, 3 times | 49 of 49 passed, each time |
| Fast suite, once | **not green:** 18,722 tests, 2 failed, and 15 tests over the 10 s limit |
| Glossary links, port additions, parity table | pass |
| Home paths, addresses, emails and secrets in the change | none found by a search; `publish-guard.sh` itself only reads commits |

- **The two failures are not from this change.** Both are `P1091HudOverlapTests` at 1920, Classic and Modern. They also
  fail alone, 3 of 3, with exactly the picture hashes `docs/TEST_FLAKES.md` recorded before MA-013. None of the slow
  tests is new. The run is logged there.
- **Tools:** I stopped `tools/build-tools.sh` at 10 minutes, after 66 tools. The other 167 were built in a single
  MSBuild run instead of one at a time. The script itself has not run from start to end.
- After the tools build I changed two texts on the page; after the suite, two line numbers in comments. The solution
  was rebuilt after each, 0 warnings and 0 errors.

The tests cover save and reload, unknown fields, broken files, controls already in use, hats, split devices,
unplugging, and flight from a saved binding. Two of them run the real game on a local server in Classic and Modern
(`tools/ma013-joystick-proof`): it opens the page with the keys, binds two devices, saves, loads the file again, and
the ship turns with the stick and changes speed with the lever. They are Live tests, so they are part of the 49 but
not of the Fast suite. All tests use a temporary folder, never the real player profile.

## What still needs a person

With a real stick, and best with a separate throttle too:

1. Bind pitch, yaw, roll and throttle as the page asks. Does each move the ship the way the page said?
2. Is a 10% dead zone right for your stick? Does Left/Right change it enough?
3. Bind hat directions, also diagonals. Is the right one taken each time?
4. Bind a switch that stays on, and a rotary knob. Neither should bind itself or fire on its own.
5. Unplug and plug in each device, with the page open and in flight.
6. Restart the game. Is everything still there?
7. Try it on Windows, where devices can have other names and axis numbers. Only Linux was run.
8. With a VR headset: is the page readable, and does the recenter button still work after you close it?
9. If you have your own `joystick.json`: save one change and compare it with `joystick.json.bak`.
