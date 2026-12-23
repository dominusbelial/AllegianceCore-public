# MA028: one live cockpit display

Base: `b39f13cbb` (integration), branch `claude/MA028`. Changes are left uncommitted in the working tree.
No player has flown with this yet, and its cost on a real graphics card is not measured; see the last section.

## What a player gets

A new option, **Options → Visuals → Cockpit display** (`--visuals cockpit-interior=on,cockpit-displays=on`), off by default.
It puts one small screen on the console of the MA-027 cabin, with energy, fuel, ammo, armor, shield, thrust and the active
weapon. Without the cabin it does nothing, and its row in the options then says "inactive: needs Cockpit interior".

![Classic](docs/reports/MA028_assets/window-1920-classic-on.jpg)

- **It can be read while looking ahead.** It stands between the target pane and the minimap, where the HUD has nothing at
  1920x1080. Its digits are 13 pixels high there.
- **It is a copy.** The HUD keeps every value and has not moved.
- **It gives way like the rest of the cabin.** A ship, shot, rock or label behind it makes a hole, and the hole can cut
  through a number. Here ships stand behind its middle and all four corners, and almost nothing of it is left:
  [Modern, contacts](docs/reports/MA028_assets/1920x1080-modern-ahead-contacts.jpg).
- **In small windows it is a plain dark panel,** at 800x480 all but hidden:
  [Classic](docs/reports/MA028_assets/window-800-classic-on.jpg), [Modern](docs/reports/MA028_assets/window-800-modern-on.jpg).

More pictures: [Modern](docs/reports/MA028_assets/window-1920-modern-on.jpg),
[taking damage](docs/reports/MA028_assets/1920x1080-modern-damage.jpg),
[a target, the inventory and an open chat line](docs/reports/MA028_assets/1920x1080-modern-busy-55.jpg),
[in a fight](docs/reports/MA028_assets/1920x1080-classic-fight.jpg),
[looking front right, where the HUD's weapon line cuts into it](docs/reports/MA028_assets/1920x1080-classic-front-right-on.jpg).

## How often it can be seen

200 random places and headings a run (300 in one), in one sector at 1920x1080, looking ahead. "Whole" means that no hole touches it.

| View | Whole | At least four fifths of it | Clear on average |
|---|---|---|---|
| Classic, no ships about | 74-77% | 86-88% | 89-90% |
| Modern, no ships about | 83-90% | 87-92% | 90-94% |
| Classic, 20 ships within 3 km | 44-54% | 78-86% | 84-91% |
| Modern, 20 ships within 3 km | 49-63% | 65-78% | 76-86% |

These are the lowest and highest of two or three runs. The rocks differ from run to run, so the difference between Classic
and Modern is not a finding.

I compared one other place, on the console left of the target pane. It was whole in 46-59% (Classic) and 60-66% (Modern) of the
quiet views, and in 11-22% with 20 ships, because marks on the lower edge of the view fall on it. The middle of the console is never free: that is the
target pane's place.

## Text size

| Window | Digit height | What is shown |
|---|---|---|
| 800x480 | 5.8 px | plain panel |
| 1280x720 | 8.7 px | plain panel |
| 1366x768 | 9.3 px | plain panel |
| 1600x900 | 10.9 px | plain panel |
| 1920x1080, 2560x1080 | 13.1 px | text |
| 1920x1200 | 14.5 px | **plain panel**: the minimap would cut off a third of it |
| 2560x1440, 3440x1440 | 17.4 px | text |
| 3840x2160 | 26.1 px | text |

This is with the normal 50 degree field of view. A wider one (`--flightFov`) makes the display smaller, so it can become a plain panel.

## What was checked

All in the real game against a local server, in Classic and Modern, at 800x480 and 1920x1080.

| Check | Result |
|---|---|
| Both flags off, against the base commit | 0 different pixels |
| Display on, cabin off, against the base commit | 0 different pixels |
| Cabin on, display off, against the base commit's cabin | 0 different pixels |
| Contacts and HUD, cabin with display against no cabin (all MA-027 cases) | 0 changed pixels |
| Values against the HUD's | equal when full, empty, at half percents, taking damage, with an unknown weapon, and in a sweep of 41 steps |
| Gauges switched off on the HUD | the display shows `--` too |
| Ship change, sector change, death, docking, no telemetry | no old value stays |
| Window resize and back | the same image is used again |
| Lost target | a dark panel, then one new target |
| An error while drawing | a dark panel from then on; the game goes on |
| Render target, viewport, scissor and state after an update | exactly as before |
| 60 changes in one second | 15 or 16 updates (16 when the second starts and ends on an update) |

At 800x480 there is no text, so the value, update and dark-panel checks ran at 1920x1080. Unknown gauge values (missing or
not a number) are covered by the fast tests.

## Cost

CPU time of the whole cabin step, in milliseconds: median / 95th percentile of 600 frames. Release build, no graphics card
(a driver that draws nothing). Lowest and highest of three runs at 1920x1080 and at 800x480.

| Window, contacts | Cabin alone | With display, nothing changes | With display, updated every frame |
|---|---|---|---|
| 1920x1080, none | 0.28-0.31 / 0.32-1.37 | 0.32-0.34 / 0.36-1.41 | 0.45-0.48 / 0.51-1.73 |
| 1920x1080, 100 | 0.42-0.48 / 0.48-0.61 | 0.41-0.54 / 0.52-0.71 | 0.49-0.64 / 0.64-0.75 |
| 800x480, none | 0.28-0.29 / 0.32-0.38 | 0.30 / 0.34-0.36 | 0.29-0.31 / 0.34-0.35 |
| 800x480, 100 | 0.42-0.44 / 0.50-0.52 | 0.45-0.46 / 0.50-0.68 | 0.44-0.46 / 0.51-0.54 |

- At 1920x1080 the display costs at most about 0.05 ms when nothing changes, and about 0.1 to 0.2 ms in a frame that updates it. The game
  updates it at most 15 times a second; the last column forces it every frame. At 800x480 there is no text to update.
- No memory was allocated in any of the 600-frame runs.
- **The machine was busy** (load 55 to 76, from other work). The high 95th percentiles in the first row come from one run;
  the other two gave 0.32, 0.36 to 0.38 and 0.51 to 0.54.
- The measuring tool crashes when it closes under this driver, after it has printed its results. MA-027 reported the same.

## Choices made

- **Percentages for all six gauges, also in Classic,** which draws arcs and no numbers unless asked. The value is the same one the
  arc shows. Each skin's own rounding is used, because Classic and Modern round half a percent differently.
- **One place for the values.** The rules for gauge value, name and colour moved out of the `HudModel` constructor into
  `HudModel.Shown` and `HudModel.Gauge`. HUD and display both call them.
- **Weapon:** the selected weapon and its state, or the HUD's "WEAPONS: ALL", with the name if there is only one. The state is
  left out while the inventory pane replaces the HUD's weapon list. Names over 12 characters end in dots.
- **HUD skins of players (MA048, merged later):** the weapon's state has the skin's colour here too; the gauges keep theirs, as on the HUD.
- **A square to the nose, not to the eye:** looking ahead, the screen is an exact upright rectangle.
- **The image is 512x256 but only 216x256 of it is used.** The free place is taller than wide; text over the whole image would
  be squeezed.
- **Old by at most a fifteenth of a second.** The HUD is always newer. The first frame of a cabin has a dark panel, because
  whether there is a cabin is known only after the scene; the cabin is still fading in then.
- **A number can be cut by a hole.** Hiding the whole display each time would make it flicker, so it stays.
- **Two more draw calls** (seven for the cabin), and 74 more triangles.
- **Native** has nothing to copy here: it hides your own hull in the internal view and draws nothing instead
  (`Allegiance/src/WinTrek/WinTrek.cpp:7297-7300`).
- **The plan** (MA-028, pillar P4) matched the code.

**Found on the way:** the cost option of `tools/ma027-cockpit-proof` had been broken since BB2 changed a method it calls. I fixed it.

## Gate

| Step | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 247 tools built |
| New fast tests, with MA-027's, 3 times | 25 of 25 each time |
| New Live tests, with MA-027's, 3 times | 12 of 12 each time |
| `tools/run-tests.sh --tier fast`, once | **not green: 9 of 19,388 failed**, 9 not run; infrastructure passed |
| Glossary links, parity scorecard, port additions | pass |

The nine failures, each run again alone three times:

| Test | Alone | In `docs/TEST_FLAKES.md` |
|---|---|---|
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct`, 1920 Classic and Modern (2) | **fails 3 of 3** | yes, with the same two image hashes: this machine's software renderer |
| `FO1FlareOcclusionAsyncTests.Refresh_rate_is_kept_when_the_gpu_is_fast` | passes 3 of 3 | yes |
| `ShopLauncherMountNumberingLiveTests.ShopBuyOrder_LauncherGrantedAtMount0_LocksAndFires_Live` | passes 3 of 3 | yes |
| `AsteroidCombatLiveTests.Cross_side_missile_hits_asteroid_with_exact_computed_damage_and_it_survives` | passes 3 of 3 | yes |
| `BallotVotingLiveTests.Draw_end_to_end_offer_then_accept_then_game_over` | passes 3 of 3 | yes |
| `LiveCombatWireTests.Moving_target_streams_its_falling_hull_over_the_wire` | passes 3 of 3 | yes |
| `SideEliminationLiveTests.Debug_mode_elimination_still_declares_winner_with_zero_players` | passes 3 of 3 | yes |
| `CrossSideCombatVisibilityLiveTests.CrossSide_WatcherSeesOpponent_Projectile_And_Missile_InRealTime` | passes 3 of 3 | **no**: other tests of this class are listed, this one is not |

The last one waits for a missile launch in real time, and took 9 s in the suite against 1 to 2 s alone. It is in
`Allegiance.ClientCore.Tests` and uses none of the files changed here, so I take it for a load failure, but that is not proven. I did not add it to the ledger.

`scripts/publish-guard.sh` reads commits, and there are none, so it has not checked these changes. I searched the changed files
for home paths, addresses and secrets by hand.

## What still needs a person

1. **Fly with it.** Is a copy of the gauges near the minimap useful, or only one more thing to look at?
2. **Judge the cut numbers.** In a fight, roughly half of the views have a hole somewhere in the display.
3. **Decide about 1920x1200 and 1600x900.** Text there needs another place, or a HUD element moved, which was out of scope.
4. **Measure on a real graphics card.**
5. **Review the new pictures** before a push.
