# MA-022: see your ship in both looks, side by side

## What a player gets
With a remodel pack installed, the loadout screen in the hangar has a new button on top of the ship picture: **Compare looks**.
It shows the ship twice, **CLASSIC** on the left and **REMODELLED** on the right, slowly turning together. The button then reads
**Close comparison**.

- **Both ships have the same size, angle and light.** The size always comes from the classic model.
- **You can keep working.** Choosing another hull, changing parts, buying and launching all work while it is open. It follows the
  hull you look at.
- **It closes when you launch** or leave the station in any other way, and never shows in flight.
- **It only shows.** Your own ship look setting (Alt+L) does not change.
- **If the pack has no remodel of a ship,** the button reads "No remodel of this ship" and does nothing.
- **Without a pack there is no button,** and the screen looks the same as before.

It works with the mouse, by touch, and with the keyboard or a gamepad (Tab or X to the buttons, then right to the last one).
Server owners have nothing to set up.

![A small ship in both looks](docs/reports/MA022_assets/small-1920x1080-modern.jpg)

*The blue shape is not a real remodel. I generated a pack of boxes and wedges for these pictures, so no private art is shown. The
left ship is the classic game model.*

| | 1920x1080 | 800x480 |
| --- | --- | --- |
| Small (Hvy Scout) | [Modern](docs/reports/MA022_assets/small-1920x1080-modern.jpg) | [Classic](docs/reports/MA022_assets/small-800x480-classic.jpg) |
| Large (Cruiser) | [Classic](docs/reports/MA022_assets/large-1920x1080-classic.jpg) | [Modern](docs/reports/MA022_assets/large-800x480-modern.jpg) |
| Wide (Corvette) | [Classic](docs/reports/MA022_assets/wide-1920x1080-classic.jpg) | [Modern](docs/reports/MA022_assets/wide-800x480-modern.jpg) |
| Part list open, weapon marked | [Modern](docs/reports/MA022_assets/part-list-1920x1080-modern.jpg) | |
| Ship the pack lacks | | [Classic](docs/reports/MA022_assets/no-remodel-800x480-classic.jpg) |

In these pictures the hull list still marks "Adv Scout". Most of these hulls are locked in the test match, so the capture tool puts
them in the preview directly instead of choosing them in the list.

## Needs a person
1. **Try it with real remodels.** I only had generated shapes and copies of classic ships.
2. **Time it on a real graphics card.** All times below come from software rendering on a busy shared machine.
3. **Review the pictures before a push.** They show classic game art.

## Choices I made
- **It is in the loadout screen, not in the hangar room.** The turning ship (`DockedHullOrbit.cs`) that the plan wants reused is in
  the loadout screen. The older shop screen (`visuals.hangar.loadoutV2` off) does not have the button.
- **No new key.** The button is the last one in the button row.
- **It stays open when you choose another hull.** That hull loads first; until then you see the normal single picture.
- **The camera moves back a little.** Each half is narrower than the full picture, so the ship is drawn smaller than in the normal
  view, by the same amount on both sides. If a remodel reaches further than the classic ship, the camera moves back for both.
- **The weapon marker is on the classic ship only,** because hardpoints belong to the classic model.
- **The classic look now also loads in the background.** Someone who always plays with remodels may never have loaded the classic
  model, and opening the view would have paused for it.
- **The miner (`utl19`) keeps its own size rule** from `ROCK_SIZE_RZ1.md`. The remodel's radius did not follow that rule before;
  now it does.

**Native** shows one model in this pane, with a 50 degree field of view, its own spin and tilt, and the eye at 2.4 times the ship's
radius (`WinTrek/load.cpp:860-935`). Both halves use the same field of view, spin and tilt. The comparison itself is an addition
and is listed in `docs/PORT_ADDITIONS.md`.

The plan entry matches the code, except that it says "docked ship"; the pane shows the hull you are looking at, which is your
docked ship until you choose another.

## What was checked
In the real client, connected to a real server (`ma019-look-proof compare-check`):

- **Same size and angle.** With a "remodel" that is a copy of the classic ship, both halves showed the same outline at three angles,
  for a scout and for the miner. At most 39 pixels differed, exactly as many as when the classic ship is drawn in both halves, so
  that is edge rounding and not a difference in size.
- **Part changes, buying and launching** with the view open. It stayed open until launch, closed then, and was not offered in flight.
- **A missing ship** gives the message, and the next ship can be compared again.
- **Opened and closed 50 times:** the number of graphics resources stayed at 1,696. That run had no HD maps.
- **The saved profile and look setting** did not change.

## Speed
**View closed: not slower.** Same scene at 1920x1080 with the Classic HUD, two runs each, typical (median) frame:

| | Before | After |
| --- | --- | --- |
| No pack | 13.6 / 11.2 ms | 12.7 / 10.7 ms |
| With a pack | 11.6 / 10.0 ms | 10.9 / 9.5 ms |

The small gain is noise. Without a pack the picture is identical to before; with one, only the button is new. I compared those
pictures in the Classic HUD at 1920x1080 only.

**View open:** (times in ms)

| | Closed, typical / worst | Worst frame while opening | Open, typical |
| --- | --- | --- | --- |
| 1920x1080 Classic HUD, HD lighting: large | 29.2 / 49.9 | 30.8 | 20.8 |
| wide | 15.2 / 22.7 | 22.2 | 12.9 |
| small | 19.3 / 38.3 | 29.8 | 24.2 |
| 1920x1080 Modern HUD, HD off: large | 10.8 / 16.2 | 14.7 | 11.9 |
| wide | 12.8 / 46.1 | 38.6 | 22.0 |
| small | 17.7 / 29.9 | 20.9 | 14.1 |
| 800x480 Modern HUD, HD lighting: large | 11.1 / 24.1 | 20.2 | 12.8 |
| wide | 12.7 / 17.4 | 15.8 | 12.3 |
| small | 12.7 / 16.6 | 14.7 | 11.0 |
| 800x480 Classic HUD, HD off: large | 11.1 / 17.1 | 16.3 | 11.6 |
| wide | 11.9 / 17.1 | 16.0 | 11.7 |
| small | 10.7 / 15.7 | 12.7 | 10.0 |

In these runs the match had already loaded the remodels, and opening never gave a longer frame than the worst one with the view
closed.

**Opening while the remodel is still on disk,** with all preloading switched off. The first two rows use a test pack with full HD
maps, made from recoloured classic ships; the last uses the generated shapes:

| Worst frame, closed / while opening | Large | Wide | Small |
| --- | --- | --- | --- |
| 1920x1080 Classic HUD, HD lighting | 40.6 / 28.9 | 26.8 / 22.0 | 45.9 / 14.5 |
| 800x480 Modern HUD, HD lighting | 26.2 / 24.5 | 22.0 / 10.3 | 16.8 / 20.5 |
| 1920x1080 Modern HUD, HD off | 32.1 / 23.5 | 44.0 / 32.4 | 29.3 / 29.5 |

No opening paused the client. In the two cases where opening was slower than closed, the difference was 3.7 ms and 0.2 ms, which is
within the noise here. The view opened within about 8 frames of the click. The files were probably still in the system's file cache,
so a slow disk would make the button read "Loading remodel..." for longer.

## Gate
| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 254 tool projects built |
| New tests, 3 times alone | 19 of 19 passed each time, including the check in the real client |
| Related tests (MA019, MA020, loadout screen) | 272 of 272 passed |
| Fast suite, once | **Failed:** 19,608 passed, 4 failed, 9 not executed, 17 cases over the time limit |
| Glossary and port-additions checks | pass |

- **All 4 failures were in the flake ledger already.** Two are `P1091HudOverlapTests` picture comparisons with the two hashes listed
  there. `ShopLauncherMountNumberingLiveTests` and `StationCombatLiveTests.Cross_side_missile...` each passed 3 of 3 alone.
- **None of the 17 slow cases is a test from this task.** One, `MA049CoreCheckerTests` part 18 (18.0 s), was not in the ledger under
  its own name.
- The sweep is recorded in `docs/TEST_FLAKES.md`. Nothing is committed.
