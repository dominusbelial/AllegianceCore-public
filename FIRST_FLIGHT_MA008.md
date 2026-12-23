# MA-008 — First Flight: a short first lesson that leads into a skirmish

**Date:** 2026-12-23 · **Base:** NG4C (`5281669f4`) · Nothing is committed.

First Flight works from the training screen to the hand-off, in Classic and Modern. From there a player can start an Easy
skirmish or go back to the list. A scripted pilot has flown it; **no person has played it yet**.

## What the player sees

**Training screen.** The first row is `First Flight  [NEW]`. Its description is "New in this version: launch, fly, shoot and dock
in a few minutes." The native rows follow unchanged. First Flight is selected at first until the player has finished a lesson; after that native's recommendation applies.

| Step | Text with the default keys | Finished when |
| --- | --- | --- |
| 1. Launch | "Press the L key or click Launch to leave the station." | the ship is in space |
| 2. Throttle | "Press the \ key for full speed, then the Backspace key to slow down." | speed reached 2/3 of top speed, then fell to 20% |
| 3. Turn | "Press Up, Down, Left and Right to turn until the marked ship is in the center of your screen." | the nose stays within 5 degrees of the ship for half a second |
| 4. Shoot | "Fly close to the marked ship and hold the Space key to destroy it." | the parked ship is destroyed |
| 5. Dock | "Fly into the station's docking bay, or press the G key to let the autopilot dock for you." | the ship docks |

**Hand-off screen.** Title "First Flight", then "Lesson complete", with two rows: "Start an Easy skirmish" (selected) and "Back to
training". Below: "Well done! You can fly, shoot and dock. Ready for a real fight?" Arrows and Enter, the mouse, and Esc (back) work.

The key names come from the player's current bindings and change at once after a rebind. Other wording:

| Player uses | Throttle | Turn | Shoot |
| --- | --- | --- | --- |
| Stick | "Push the throttle on your stick fully forward, then pull it back to slow down." | "Move your stick until the marked ship is in the center of your screen." | "Fly close to the marked ship and hold the trigger on your stick to destroy it." |
| Mouse flight | as the keys | "Move the mouse until the marked ship is in the center of your screen." | names the bound fire key or "the left mouse button" |

**When something goes wrong.** There is no failure. A lost ship comes back and the step starts again. Landing early opens the hangar,
and the step starts again after the next launch. Beyond 7500 m the ship is turned home, as in Mission 2
(`Allegiance/src/training/mission2.cpp:124-132`). Guns are locked until step 4 and cannot run dry in it. The text repeats in
chat every 30 seconds, as native's reminders do (`mission2.cpp:747`).

### Pictures

In `docs/reports/MA008_assets/`, each at 1920x1080 and 800x480. The hangar and the menu screens look the same in both HUD styles.

| | 1920x1080 | 800x480 |
| --- | --- | --- |
| List | [list](docs/reports/MA008_assets/list_1920.png), [First Flight selected](docs/reports/MA008_assets/list_first_flight_1920.png) | [list](docs/reports/MA008_assets/list_800.png) |
| 1 Launch | [hangar](docs/reports/MA008_assets/1_launch_1920.png) | [hangar](docs/reports/MA008_assets/1_launch_800.png) |
| 2 Throttle | [Classic](docs/reports/MA008_assets/2_throttle_classic_1920.png), [Modern](docs/reports/MA008_assets/2_throttle_modern_1920.png) | [Classic](docs/reports/MA008_assets/2_throttle_classic_800.png), [Modern](docs/reports/MA008_assets/2_throttle_modern_800.png) |
| 3 Turn | [Classic](docs/reports/MA008_assets/3_turn_classic_1920.png), [Modern](docs/reports/MA008_assets/3_turn_modern_1920.png) | [Classic](docs/reports/MA008_assets/3_turn_classic_800.png), [Modern](docs/reports/MA008_assets/3_turn_modern_800.png) |
| 4 Shoot | [Classic](docs/reports/MA008_assets/4_shoot_classic_1920.png), [Modern](docs/reports/MA008_assets/4_shoot_modern_1920.png) | [Classic](docs/reports/MA008_assets/4_shoot_classic_800.png), [Modern](docs/reports/MA008_assets/4_shoot_modern_800.png) |
| 5 Dock | [Classic](docs/reports/MA008_assets/5_dock_classic_1920.png), [Modern](docs/reports/MA008_assets/5_dock_modern_1920.png) | [Classic](docs/reports/MA008_assets/5_dock_classic_800.png), [Modern](docs/reports/MA008_assets/5_dock_modern_800.png) |
| Hand-off | [screen](docs/reports/MA008_assets/6_handoff_1920.png) | [screen](docs/reports/MA008_assets/6_handoff_800.png), [the skirmish after it](docs/reports/MA008_assets/7_skirmish_classic_800.png) |

I looked at the captures of every step in both styles. The instruction covers neither the reticle, the warning line nor chat. At 800x480
other HUD parts overlap each other (the weapon and cargo lines, SYSTEMS and the map); First Flight did not cause that.

## Decisions for Domingo

1. **Which row is selected at first?** Decided 2026-12-23: First Flight, until the player has flown any lesson to its end or
   native's recommendation has moved on. The profile remembers it (`finishedTraining`); older profiles have no record, so they
   start on First Flight too.
2. **Hand-off match:** 5 against 5 on Easy, the standard Small size. Is that the right first fight?
3. **Text box:** the lesson prompt path (chat) works without a voice clip, but the chat pane cuts off long sentences and the hangar
   covers it. I added one small box with the full sentence: top left in flight, across the top in the hangar. Only First Flight uses
   it; native lessons could use it too.
4. **Launch key bug, fixed for every mode.** L launches in the hangar and also locks the flight direction in space. Holding it a
   moment too long launched the ship coasting, so the throttle seemed dead. A key still held from the hangar no longer counts.

## How it is built

- **Mission:** `src/Allegiance.ClientCore/Training/FirstFlight.cs`, on `training_1.igc`, sector 1010. The host can start docked, so
  step 1 is a real launch. The target is the unarmed hull Mission 3 parks (`mission3.cpp:222`).
- **Id:** `PortFirstFlight = 101`, outside native's 1 to 10 (`Training.h:21-32`). Every place that uses mission ids was checked. No
  native mission, slideshow or recommendation changed, and it is not in the native parity counts.
- **Keys:** native lessons force native's stock keys. First Flight does not, because it names the player's own keys.
- **Hand-off:** the training host is disposed before the skirmish host starts. The skirmish does not replace the saved settings.
- **Docs:** `docs/PORT_ADDITIONS.md`, `docs/GUIDE.md` and `GLOSSARY.md` are updated.

## Gate results

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 231 tool projects built |
| New tests, 3 times alone | 31 of 31 each time |
| Full runs from the menu to each ending, 3 times alone | 4 of 4 each time: keyboard, mouse, rebound keys, lost ship, docking by hand; both HUD styles, both endings |
| Fast suite, once | 18,682 cases, 7 failed: 1 caused by this change and fixed, 6 by known or suspected flakes (below) |
| `tools/run-training-tests.sh --no-build` with artwork, on the final version | Two full passes, side by side, over four hours each. First: 476 passed, 0 failed, 2 skipped. Second: 475 passed, 1 failed, 2 skipped. The failure is mission 5, lesson 4: the scout can be dead before the player is told to attack it. It is older than this change; P1173 fixes it |

**The 7 failures in the fast suite.**

- `TR2TrainingTests` expected exactly seven rows in the training list. This change adds one. The test now checks First Flight plus the
  seven native rows in order, and passes 3 of 3. I did not run the whole fast suite again.
- Five are in `docs/TEST_FLAKES.md` already: two `P1091HudOverlapTests` image checks with the same two wrong hashes as before, and
  `BallotVotingLiveTests`, `AsteroidMinedLiveTests` and `AddPartTests`, one case each. The last three pass 3 of 3 alone; the image
  checks were not rerun.
- `P974SessionOwnershipTests.Cancelling_identity_never_sends_logon_and_releases_the_transport` timed out once. It is **new to the
  ledger**. It passes 3 of 3 alone, and this change does not touch logon.

14 cases also ran over the suite's time limit. All seven failures are recorded in `docs/TEST_FLAKES.md`.

**SDK.** `global.json` asks for 10.0.405, but `~/.dotnet` on this machine has 10.0.404, so I used a private copy of 10.0.405 in the
ignored `.scratch` folder.

## What a person must still try

- **The whole lesson, as a newcomer.** The 3 to 5 minute target is not confirmed: the scripted pilot needs about 70 seconds.
- **A real stick or separate throttle.** Its wording and bindings are tested only with simulated input. A gamepad has no wording of
  its own.
- **A real mouse and a real screen:** mouse flight, clicking Launch and the hand-off rows, and the size of the text.
- **"NOT READY" beside the guns** in the captures of steps 2 to 5 was wrong. It was fixed afterwards, with P1157; the pictures are older.
- **The skirmish after the lesson:** is Easy, 5 against 5, right for somebody who has only just learned to dock?
