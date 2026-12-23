# P1173: Mission 5 no longer gets stuck when the scout dies early

Base `b6485f92e`, branch `claude/P1173`. Always on, no switch.

## What a player gets

- **Command View (Mission 5) goes on when the enemy scout is already dead.** Before, a player who ordered the attack
  while the voice was still talking could wait for ever at "Order stealth fighter to attack enemy craft". Now that step
  counts as done, you hear "Watch what happens" and the lesson goes to the Team display.
- **Enemy Engagement (Mission 4) had the same fault in two places**, also fixed:
  - you shoot the enemy scout before you press INSERT to accept the order to attack it (step 8.5);
  - you have not pressed INSERT for "follow the constructor" when the constructor finishes its base (step 9.3).
- Nothing changes for a player who follows the prompts in time.

## The brief's cause is not quite right

**The fighter did not attack by itself. It was ordered to, too early, by the automatic test pilot.**

- The pilot gives the attack order as soon as goal 4 begins (`Game1.TrainingProof.Advanced.cs:323-325`), during the 4.1 voice.
- A replay on the unfixed build shows the order at step 4.1, about 12 seconds before step 4.3 looks for it.
- If the fighter kills the scout inside those seconds, the order is cleared and cannot be given again. If not, the run passes.
  That is why it came and went.
- The failed run's own log is gone, so for that run this is inferred from the code and the replay. The November 2026
  review in `docs/TEST_FLAKES.md` had reached the same cause.
- Without an order our fighter holds fire: the new test watches it for 10 simulated seconds beside the scout.

## What native does

| Question | Native (`Allegiance/src/`) | Ours |
|---|---|---|
| Fighter at the start | Told to do nothing, `training/mission5.cpp:220-228` | Same |
| Scout | Created at step 3.1, 800 to 1200 in front of the Mars aleph, told to do nothing, visible from anywhere, `mission5.cpp:479-497` | Same |
| Does the fighter hold fire? | Yes. "Do nothing" without a target is a legal order (`Igc/shipIGC.h:1604-1616`), so no default attack is picked (`Igc/shipIGC.cpp:1934-1943`) | Same, `Ship.TickOrder.cs:84` |
| Attack order | Works at any time, `clintlib/clintlib.cpp:2415-2416` | Same |
| After the kill | The dead ship leaves its mission (`Igc/modelIGC.cpp:47-74`), so the order is illegal and is cleared (`shipIGC.h:2458-2459`) | Same |
| Step 4.3 | Looks only for the order, `mission5.cpp:556` | Was the same; now also passes when the scout is dead |

**Native has the same race, by reading its code.** I did not run native. A Go To order that completes also ends the hold
(`shipIGC.cpp:2795-2810`); the fighter then attacks the nearest enemy itself. The test covers both ways.

## Choices

- **The step passes when the target is dead**, instead of a replacement scout. It is the smallest change, and the player has
  already done what the step teaches.
- **One helper for the three steps**: `TrainingMission.CreateOrderOrTargetDeadCondition`.
- **The test pilot still orders early.** It now exercises the fixed path.
- A player who gets here early does not hear the "give that order" voice, because the step is already complete.

## The other lessons

| Step | Finding | Action |
|---|---|---|
| M4 8.5 | Waits for INSERT on an order to attack a scout the player can already have shot (`mission4.cpp:928`) | Fixed |
| M4 9.3 | Waits for INSERT on an order to follow a constructor that is gone by then (`mission4.cpp:1004`) | Fixed |
| M4 8.4 | Waits until the scout is within 1500. If it is shot from farther away first, this waits for ever; native too (`mission4.cpp:912`) | Not changed: it waits for distance, not an order or a death |
| M5 3.4 | All three miners must hold Go To at once; a miner that arrives loses it | Not changed: the player can order again |
| M5 4.5 | Waits for the scout's death. Would hang if the fighter were lost first, but the scout never shoots | Not changed |
| M5 goals 1 and 2 | Orders to our own drones; a missing drone counts as done, as in native | No fault |
| M3, M4 7, M8 | Wait for deaths; an earlier death already counts | No fault |
| M6, M10 | Count kills in total, and enemies come back | No fault |

First Flight was out of scope.

## Gates

| Gate | Result |
|---|---|
| New tests on the old code | 4 failed of 4; both Mission 5 cases "stuck at step 4.3". One Mission 4 case failed on a test setup error at that point, so its failure proves nothing |
| New tests on the fix, alone | 4 passed, three times (0.7 to 1.0 s each) |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 241 built |
| Mission 5 lesson 4 window, Modern 3x | passed 3 of 3 |
| Same, Classic 3x | passed 3 of 3. **Run 3 hit the fault by chance**: scout killed during step 4.1, lesson still finished |
| Forced early order, full mission, Classic 800x480 and Modern 1920x1080 | passed; scout killed during step 4.1 in every run. Modern ran twice, because the first capture was unusable: SDL's offscreen mode keeps an 800x480 surface |
| Fast suite, once | **Red**: 19,031 tests, 3 failed, 6 over the time limit. None in training code, see below |
| `tools/run-training-tests.sh --no-build`, once | **Red**, finished in 4 h 9 min: 474 passed, 1 failed, 3 skipped. All Mission 5 windows passed. The failure is a crash of the game process, see below |

The repository's window test for a single lesson exists only for Modern. For Classic I ran the same program with the same
arguments. The forced early order used a scratch copy of the test pilot, which is not part of this change.

Fast suite failures:

| Test | Alone, 3x | Ledger |
|---|---|---|
| `P1091HudOverlapTests.Painted_mount_rows…` 1920, Classic and Modern | failed 3 of 3 | Known: exactly the image hashes recorded for this machine |
| `WarpTransitServerTests.ShipInsideWarp_GetsTransited…` | passed 3 of 3 | Known, many entries |
| 6 slow tests (P814, SC2 civ 25, P796 civ 35, P1000 civ 3, P999 civ 5, private paths) | passed 3 of 3 | They passed, only over the time limit |

Training failure: `P912TrainingWindowTests.Assigned_lesson…(mission: 4, lesson: 8)`, Modern.

- The window process died in native code after 7 min 43 s with `corrupted double-linked list`, a memory error reported by
  the C library. It was not a stuck lesson, and there was no managed exception.
- It was at step 8.7, in the middle of the scout fight. Step 8.5, which I changed, had passed the ordinary way: order
  accepted, scout alive.
- The ledger has a process death at the same step on 2026-11-03, cause unknown.
- Alone, three times on the same build: passed 3 of 3 (470 / 474 / 468 s).

## Captures

Both show step 5.1 after a forced early kill: "Enemy Scout was killed" at the bottom and the lesson past step 4.3. The
overlapping text near the bottom comes from existing panels this change does not touch.

![Classic, 800x480](docs/reports/P1173_assets/step5-after-early-kill-classic-800x480.png)
![Modern, 1920x1080](docs/reports/P1173_assets/step5-after-early-kill-modern-1920x1080.png)

## What still needs a person

- Play Mission 5 once and give the attack order while the voice is still talking.
- Approve the row in `docs/PORT_ADDITIONS.md`.
- Find the native crash in Mission 4 step 8.7. It needs a core dump. Whether it can hit a real player is not known.
- Decide whether M4 8.4 deserves the same care.
