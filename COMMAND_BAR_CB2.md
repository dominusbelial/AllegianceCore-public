# CB2: the F3 command bar names its orders, sounds like the original and opens the wing menu

Follow-up to `COMMAND_BAR_CB1.md`.

## What a player sees and hears

- **The blue pill names the order under the mouse**: Attack, Capture, Defend, Pickup, Goto, Repair, Join, Mine, Build. Grey orders are named too. Move the mouse off the icons and the name goes. SELF, SECTOR, TEAM, ALL and WING show no name, as in the original.
- **The buttons make the original's sounds**: one when the mouse comes onto a button you can use, and one when you click it. Grey buttons are silent. Hold a button, slide off and let go, and there is no click. An order also keeps the chat key sound it already had.
- **WING opens a menu** with all ten wings, "echo" included; before, each click stepped to the next wing and "echo" could not be reached. Click a name to choose it. Up, Down and Enter also work. A click elsewhere, Escape or Left closes the menu, and none of these does anything to the map behind it.
- **The WEAPONS and CARGO lines no longer run across the bar.** They are gone while the command view is open and come back when the bar has slid away.

Classic and Modern behave and look the same here. Jet has the same behaviour in its own drawing and colours. Desktop and browser compile the same code.

| | |
| --- | --- |
| Classic 800x480 | ![](docs/reports/CB2_assets/bar-classic-800x480.png) |
| Classic 1920x1080 | ![](docs/reports/CB2_assets/bar-classic-1920x1080.png) |
| Modern 800x480 | ![](docs/reports/CB2_assets/bar-modern-800x480.png) |
| Modern 1920x1080 | ![](docs/reports/CB2_assets/bar-modern-1920x1080.png) |
| Jet, 800x480 above 1920x1080 | ![](docs/reports/CB2_assets/bar-jet.png) |
| Classic 800x480 with cargo, command view | ![](docs/reports/CB2_assets/window-cargo-map-classic-800x480.png) |
| The same ship in the cockpit | ![](docs/reports/CB2_assets/window-cargo-cockpit-classic-800x480.png) |
| Modern 1920x1080, menu open | ![](docs/reports/CB2_assets/window-menu-modern-1920x1080.png) |

The Classic and Modern strips show, left to right and top to bottom: mouse over Goto, mouse over the grey Mine, Goto pressed, the menu open, "attack" chosen, a miner selected. The Jet strip shows the order name, the menu and a chosen wing.

## Native and port

Native paths are under `Allegiance/src/`; `dialog.mdl` and `sounddef.mdl` are in the artwork. Port paths are under `src/Allegiance.ClientCore.Game/`.

| Rule | Native | Port |
| --- | --- | --- |
| Names, font (12 px bold), yellow, centred in 126 px; orders only | `dialog.mdl:27,52-90` | `Rendering/CommandBarHover.cs`; `Game1.CommandDrawing.cs:64` |
| A grey order is named; the name goes when the mouse leaves | `effect/efpane.cpp:692-711,821-880` (it never asks whether the button is on) | `Rendering/CommandBarHover.cs:32` |
| While an order is held, the name follows the mouse sideways. Let go beside the bar, and it stays until the mouse next enters and leaves | `engine/pane.cpp:685-789` | `Rendering/CommandBarHover.cs:32` |
| Enter and click sounds, all buttons | `WinTrek/trekmdl.cpp:662-663,708-709`; `sounddef.mdl:321-322` | `Game1.CommandBarMenu.cs:35`; `Game1.Commanding.cs:438,453` |
| Enter sounds only if the button is on, or when it comes on under the mouse | `engine/button.cpp:553-562,663-669` | `Game1.CommandBarMenu.cs:56` |
| A held button is silent when the mouse slides off and back | `engine/button.cpp:677-684` | `Game1.CommandBarMenu.cs:35` |
| An order also plays the chat key sound; a recipient does not | `WinTrek/console.cpp:1264-1280` | `Game1.Commanding.cs:438` |
| WING sounds on entering and on choosing, not on opening | `effect/combopane.cpp:215-223,331-345,359-370` | `Game1.CommandBarMenu.cs:85` |
| Ten wings, none left out (the code that would hide some is commented out) | `WinTrek/console.cpp:755-763,958-990`; `Igc/common.cpp:23-35`; `Igc/igc.h:505` | `Rendering/Hud10Layouts.cs:218` |
| Look: dark back, white text, red mark, 14 px rows | `engine/menu.cpp:226-262`; `engine/controls.cpp:172-240` | `Rendering/CommandBarWingMenu.cs:17-25` |
| Opens at the mouse; down if it fits, else up; left at the right edge | `engine/popup.cpp:242-319` | `Rendering/CommandBarWingMenu.cs:44` |
| The first row starts marked; later the row last touched | `engine/menu.cpp:141-169,575-620` | `Rendering/CommandBarWingMenu.cs:40` |
| Choosing is letting go on a row; any press or the wheel outside closes and is used up | `engine/menu.cpp:575-583`; `engine/popup.cpp:242-319` | `Rendering/CommandBarWingMenu.cs:70,118` |
| Up and Down go round, Enter chooses, Left and Escape close, other keys are swallowed | `engine/menu.cpp:655-700` | `Rendering/CommandBarWingMenu.cs:92` |
| The menu closes when the view changes; no flying while it is open | `WinTrek/WinTrek.cpp:2304-2306,6672-6675,7599,8222` | `Game1.CommandBarMenu.cs:71` |
| The cockpit display is not shown in the command view, at any size | `dialog.mdl:5387-5416` | `Rendering/HudModel.cs:309` |

## Constructors that are drilling or building: not done

Native greys every order for them, from a bit in the ship's state (`Igc/igc.h:819`, `Igc/shipIGC.h:1582`, set in `Igc/shipIGC.cpp:2817`).

The client is told nothing it could use. The port's server keeps the state to itself (`src/Allegiance.Core/Sim/Ship.NativeGotoPlan.cs:108-109`), the building effect message does not name the constructor, and the relayed order says where it was sent, not whether it has started. So I added nothing, as the brief asks.

It would take:

1. No new message. The server, C# and Rust, would set native's bit (0x400) in the state word it already sends, the way mining ships do (`Server.BroadcastSnapshot.cs:100-125`).
2. First a decision on that bit: the port already uses the same value for the afterburner button (`ShipControlState.AfterburnerButton`).
3. One line in the client, in `LegalCommandVerbs` (`Game1.Commanding.cs`).

A constructor in another sector would still be out of date, because the client has no fresh state for it.

## Choices I made

- **Choosing a wing only changes the wing.** Native also starts a chat to it and selects your own ship (`WinTrek/console.cpp:1134-1200`). What the recipient buttons do in chat is outside the brief, and the port's wing chat only reaches your own wing.
- **WEAPONS and CARGO are hidden in the whole command view, at every size, in Classic and Modern.** The lines are the port's own; native has none there. Jet keeps its short form, which does not touch the bar.
- **The bar and menu are not scaled.** One pixel is one pixel, as the bar already was, so the interface size settings do not move the menu.
- **No new way to reach the bar by keyboard or gamepad**, because it has none today. Inside the open menu native's keys work, and gamepad Back closes it.
- **Jet has no grey orders** (since CB1), so all its buttons sound.
- **The menu's edge uses fixed greys.** Native takes them from the Windows theme.
- **Not copied:** holding Up or Down does not repeat, and a native glitch where a very fast mouse can leave the old name standing.
- No help, caption or screen reader text mentions the wing button, so none changed.

Port additions have rows in `docs/PORT_ADDITIONS.md`. No new pictures are loaded, so the lists in `packaging/` are unchanged. The mouse-over sound is new to the browser and was added to `tools/p1051-browser-packs.py:119`.

## Gate

| Check | Result |
| --- | --- |
| `AllegianceCore.slnx`, desktop and browser | 0 warnings, 0 errors |
| Tool projects | all 265 build. I did not run `tools/build-tools.sh` itself, because it takes over 10 minutes one at a time; a script of mine built the same projects five at a time without rebuilding the shared ones. 14 needed a normal build and passed it |
| Command bar tests (CB1 and CB2), 3 times alone | 57 of 57 each time, desktop and browser |
| Related HUD, chat, caption and command view tests | 238 of 238 on the desktop, 26 of 26 in the browser |
| Fast suite, once | 20,319 cases: 20,306 passed, 4 failed, 9 skipped |
| Real windows, Classic and Modern, both sizes (`tools/cb1-command-bar-proof`) | 4 of 4 pass, 21 checks each, 52 pictures |
| Real windows, Jet, both sizes | pictures only; looked at |
| Drawing the bar and open menu, 300 frames in a real window, Classic and Modern | 0 bytes allocated |
| Mission 5, whole, in a window, once | Classic and Modern pass |
| Mission 8, whole, in a window, once | Classic and Modern pass, and so does its "loss" variant |
| Other lesson tests, no window, once | 413 cases: 411 passed, 1 failed, 1 skipped |
| Glossary, port additions and parity checkers | pass |

`scripts/publish-guard.sh` only reads commits, and there are none. I searched the changed text files for home paths, addresses, emails and keys instead and found none. `CB2_BRIEF.md` is not mine and must not be pushed.

All five failures are in `docs/TEST_FLAKES.md`, from before this work:

| Test | Seen | Alone |
| --- | --- | --- |
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct`, 1920 Classic and Modern | the same two picture hashes as recorded there | not repeated; recorded as failing on this kind of machine |
| `ProbeCombatLiveTests.Lethal_hit_kills_probe_removes_from_sector_and_broadcasts_destroy_to_same_side_peer` | the probe was not killed, 27 s | pass 3 of 3 |
| `DirectNpcBuildOrderLiveTests.Commander_directs_builder_drone_to_build_creating_real_station` | no building effect | pass 3 of 3 |
| `P910TrainingWireTests.Self_chat_cannot_send_an_order_past_the_training_receive_guard`, Classic (lesson run) | failed beside the Mission 8 windows, as recorded | pass 3 of 3 |

The suite also marked 52 test runs as slower than its time limit. The machine was busy with other work (load 50 to 120 on 16 cores). Five of them draw the HUD (`P1100RenderSnapshotTests`, `P1170InfectionHudTests`); alone they take 5 to 9 seconds, under the limit. I did not rerun the others.

The new tests are in `tests/_shared/CB2CommandBarTests.cs` and run in both test projects. They cover the pill, the sounds, the menu by mouse and keys, that no click gets through it to the map, the hidden lines, and that a frame allocates nothing (measured in `NoGcAllocationWindow`). Tests that fixed the old behaviour were changed: `P1131CommandViewTests` and its fixture, `CB1CommandBarTests`, `Hud10PanelsTests` and `JetConsoleTests`.

## What still needs a person

1. **Listen to the sounds**, on the desktop and in a browser. The tests check which sound is asked for and when; nobody has heard them.
2. **Publish the browser packs again.** Without that the browser has no mouse-over sound. The packs also still need CB1's four pictures.
3. **Look at the bar in a real browser.** The browser version builds and passes the same tests, but I took no picture of it there.
4. **Decide on constructors** (above), and on whether choosing a wing should start a chat, as native does.
5. **Review the pictures** in `docs/reports/CB2_assets/` (8 files, 1.3 MB) before a push.
6. `docs/plans/MODERN_ALLEGIANCE_PLAN.md` still has no command bar task; the nearest pillar is P2, "Controls, UI and accessibility".
