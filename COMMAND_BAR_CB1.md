# CB1: the F3 command bar draws one state per button

## What a player sees

- **Each button shows once.** Before, the bar drawn on F3 was a pile of red, yellow, green and grey copies of the same buttons. Now there is one row of recipients (SELF, SECTOR, TEAM, ALL, WING) and one row of nine order icons.
- **The colours mean something.** Red is ready, green is under the mouse, yellow is pressed or selected, grey-blue cannot be used.
- **The ALL button is back, and Mine and Build have their icons.** The port was loading an older set of pictures, with wider buttons and no ALL. It now loads the files the original game names.
- **Orders a ship cannot follow are grey.** Your own ship cannot Mine or Build. A miner can only take Go to, Join and Mine. A wing with nobody in it has every order grey.
- **A button acts when you let go of it**, as in the original. Press, slide off and let go, and nothing happens. The wing button still acts on the press.
- **A click on the panel between buttons no longer reaches the map behind it.**
- **The wing name is inside the panel**, bottom right. It no longer runs into "Enemy Scout was killed".

Classic and Modern draw the same bar. The Jet skin draws its own and keeps its own sizes and click areas; its tests pass, but I took no new picture of it.

| | Before | After |
| --- | --- | --- |
| Classic 800x480, whole window | ![](docs/reports/CB1_assets/window-before-classic-800x480.png) | ![](docs/reports/CB1_assets/window-after-classic-800x480.png) |
| Classic 800x480 | ![](docs/reports/CB1_assets/before-classic-800x480.png) | ![](docs/reports/CB1_assets/after-classic-800x480.png) |
| Classic 1920x1080 | ![](docs/reports/CB1_assets/before-classic-1920x1080.png) | ![](docs/reports/CB1_assets/after-classic-1920x1080.png) |
| Modern 800x480 | ![](docs/reports/CB1_assets/before-modern-800x480.png) | ![](docs/reports/CB1_assets/after-modern-800x480.png) |
| Modern 1920x1080 | ![](docs/reports/CB1_assets/before-modern-1920x1080.png) | ![](docs/reports/CB1_assets/after-modern-1920x1080.png) |

The "before" strips show idle, a verb pressed, a wing chosen. The "after" strips show, left to right and top to bottom: idle, mouse over Pickup, Pickup pressed; SECTOR, TEAM, ALL selected; mouse over WING, a wing chosen (empty, so every order is grey), a miner selected. SELF selected is the idle picture. A whole Modern window: `docs/reports/CB1_assets/window-after-modern-1920x1080.png`.

## Native and port

Native paths are under `src/` of FreeAllegiance; `dialog.mdl` is in the artwork. Port paths are under `src/Allegiance.ClientCore.Game/`.

| Rule | Native | Port |
| --- | --- | --- |
| A sheet has one row per state: up, down, inside, disabled | `engine/button.h:79-98`; `engine/button.cpp:120-128,190-209` | `Rendering/CommandBarButtons.cs:32-39` |
| Which row shows; a selected button uses the pressed row | `engine/button.cpp:244-300` | `Rendering/CommandBarButtons.cs:26` |
| The wing button has up and inside only | `effect/combopane.cpp:78-82` | `Rendering/CommandBarButtons.cs:38` |
| Picture files | `dialog.mdl:42,45,48,81` | `Rendering/HudNativeTextures.cs:121` |
| Black is transparent in them | `WinTrek/console.cpp:3360`; `engine/modeler.cpp:652` | `Rendering/HudNativeTextures.cs:129` |
| Places and column widths | `dialog.mdl:41-48,79-87` | `Rendering/Hud10Layouts.cs:174-203` |
| The first recipient starts selected; only a click moves it, a wing does not | `engine/button.cpp:899-908,966-970`; `WinTrek/console.cpp:748-750` | `Game1.Commanding.cs:304,446` |
| A verb is on if any current recipient accepts it | `WinTrek/console.cpp:159-173,1015-1016,1284,1628-1635` | `Game1.Commanding.cs:362` |
| What each kind of pilot accepts | `Igc/shipIGC.h:1559-1602` | `Rendering/CommandBarButtons.cs:54` |
| A button acts on release over itself; a disabled one does nothing | `engine/button.cpp:705,727,731-744` | `Game1.Commanding.cs:339,417` |
| The wing button acts on the press | `effect/combopane.cpp:359-365` | `Game1.Commanding.cs:339` |
| The panel keeps every click on it | `engine/pane.cpp:780-784,820-836` | `Game1.Commanding.cs:310`; `Rendering/Hud10Layouts.cs:248` |
| Wing name on the bar | none (`effect/combopane.cpp:88-90`): port addition | `Rendering/Hud10Layouts.cs:210,230`; row in `docs/PORT_ADDITIONS.md` |

Drawing (`Game1.CommandDrawing.cs:11`), mouse over and clicks all ask the same function which button is where (`Rendering/Hud10Layouts.cs:238`). The desktop and the browser compile the same files.

## Other pictures with several states

I checked all 21 files in `CortUI/common`.

| File | States | In the port |
| --- | --- | --- |
| `recipients.png`, `verbs.png`, `btnchangewing3.png` | 4, 4, 2 | the command bar; fixed here |
| `animinvest.png` | 2 | not loaded. The hangar uses `animinvestbmp` and already draws one state (`Rendering/HangarArt.cs:142`) |
| the other 17 | 1 | no fault possible |

No other place has this fault.

## Still different from native

I left these alone: they are outside the brief, or were already so.

- The blue pill under the icons is where native writes the name of the order under the mouse. The port leaves it empty.
- Native plays a sound when the mouse enters or clicks a button here. The port plays only the chat key sound.
- Native's wing button opens a menu. The port steps to the next wing on each click.
- Native greys every order for a constructor that is drilling or building. The client is not told that state, so its orders stay on.
- The recipient buttons start a chat to that group, as before.

One fault I saw and did not fix: in Classic at 800x480 with cargo aboard, the long WEAPONS and CARGO lines run across the top of the bar. Those lines are not part of the bar.

## Gate

| Check | Result |
| --- | --- |
| `AllegianceCore.slnx`, desktop and browser | 0 warnings, 0 errors |
| Tool projects (`tools/build-tools.sh`) | all 256 build. I stopped the script after 10 minutes and built the rest with a script of my own, three at a time and without rebuilding the shared projects. 14 needed a normal build and passed it |
| New tests, 3 times alone, desktop and browser | 24 of 24 each time, in both |
| Fast suite, once | 19,726 cases: 19,714 passed, 3 failed, 9 skipped |
| Real windows, both styles and sizes (`tools/cb1-command-bar-proof`) | 4 of 4 pass, 40 pictures |
| Command View lesson (Mission 5), whole mission | Classic and Modern pass, lessons 1 to 5 |
| Mission 8, which also clicks these buttons | Classic and Modern pass, lessons 1 to 3 |
| Glossary, port additions and parity checkers | pass |

The three failures are all in `docs/TEST_FLAKES.md`:

- `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct`, 1920 Classic and Modern: the same two picture hashes as recorded there. They fail 3 of 3 alone, as recorded.
- `P1017BuyFlowLiveTests.Money_change_while_docked_flips_need_and_buy_Live`: passes 3 of 3 alone, as recorded.

The suite also marked 23 passing tests as slower than its time limit. The machine was busy with other work (load 30 to 48 on 16 cores), and none of the 23 is a command bar or HUD test.

The new tests are in `tests/_shared/CB1CommandBarTests.cs`. They cover the row for each state, every point of the panel and its edges, the orders each pilot type accepts, press, release and slide-off, and the selected recipient. Tests that fixed the old layout were changed: `Hud11LayoutPerfTests`, `P770ChatKeySoundTests` and `JetConsoleTests`.

## What still needs a person

1. **Publish the browser build again.** The published browser packs do not hold the four pictures the bar now uses. I added them to `tools/p1051-browser-packs.py:126`, but did not run a publish. Without new packs, a new browser build shows no bar pictures.
2. **Look at the bar in a browser.** The browser version builds and passes the same tests, but I took no picture of it in a real browser.
3. **Review the pictures** in `docs/reports/CB1_assets/` (1.3 MB) before a push. They are ordinary game captures.
4. **Decide on the empty pill**: writing the order's name there would be a small follow-up.
5. `docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no task for the command bar. The nearest pillar is P2, "Controls, UI and accessibility".
