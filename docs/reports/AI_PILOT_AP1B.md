# AP1B: AI pilot, stages 2 and 3

2026-12-26. Builds on `AI_PILOT_AP1A.md`. Offline skirmish, desktop only. Stages 4 and 5, the AI commander and Watch mode are not built.

**Read this first.** The one real match after the change found faults that the tests had not. They are fixed and have tests, but the
allowed number of matches was used up. **The final version has not flown a whole match.** The bomber, turret, Nova Bomb and base moments
never came up in that match, so they have only been tested outside a battle.

## What the player sees

- **Alt+P hands over from anywhere in a battle**, with one press and no question. Menus, chat, Options and other panels close; an unsent
  chat line is dropped; a paused battle goes on. The map, the loadout screen and the score stay open. Letters you type are not the key.
- **The line says what the bot does**: "AI PILOT: escorting the bombers (Alt + P)". For the first 6 seconds it says how to take over.
- **F2** switches between your own view and the director while the bot flies on. The director keeps your ship in the picture, and the
  enemy, bomber or base it is busy with. It comes back by itself after each launch.
- **Ctrl+F1** hides the HUD, and the line with it.
- **Taking over** works as in stage 1: fly, or press Alt+P. Your own view and the HUD are back in the same frame.
- The bot calls and orders the other bots as you could: quick chat, and orders they may refuse.
- It is off at the start of every battle. Nothing is saved, and there is no option or command line switch for it.

## The moments

The bot picks one at a time, twice a second. It sees only what your client may show: an enemy that is out of sight does not count.

| Priority | Moment | When |
|---|---|---|
| 110 | Flight home | In the pod, or hull below 35 % with home at most one aleph away (or no friend to hide behind) |
| 100 | Base kill | Enemy base here, damaged or with a friendly bomber at it, and enough friends. 120 when the base is nearly dead |
| 90 | Nova Bomb | Bomb on board, a crowd of enemies, friends near |
| 85 | Repair a bomber | Nanite gun fitted, bomber here and damaged |
| 75 | Bomb run | A friendly bomber is at an enemy base; or the bot flies a bomber itself and has two friends with it |
| 70 | Bomber's turret | A bomber with a free turret in the same hangar |
| 65 | Pod rescue | Pod within 2,500 m, no enemy within 1,500 m |
| 55 | Escort a bomber | Friendly bomber at most two alephs away |
| 50 | Aleph | The first one; later ones only when nothing else has happened for 25 s |
| 45 | Duel | Enemy within 2,500 m |
| 40 | Launch with the fleet | First 15 s after a launch, friends near |
| 35 | Front line | At least two enemies and two friends here |
| 25 | Gathering | Three friends near. 50 when outnumbered or badly hurt |

- **No flicker.** A moment normally lasts at least 6 s. Only a clearly greater one replaces it, and what was left rests for 12 s.
- **Gaps.** After 25 s without a moment, smaller ones will do. With a fight or moving company in the sector, no gap reaches 40 s.
  **Empty sectors are the exception:** there, only alephs count, and a gap can be longer.
- **No suicidal charge.** Outnumbered or badly hurt, the bot goes to its friends or home. With its own bomber it waits for two friends
  one sector before the base.
- **Calls:** at most one every 15 s, not the same one within a minute. **Orders:** at most every 45 s, to at most three bots. These limits
  continue when you hand over again.
- **Next ship:** usually a fighter; a scout with a Nova Bomb after it saw a crowd; a repair ship if a bomber flies; now and then a bomber.
- **In the pod** it calls for a pickup, flies to a rescue ship if that is quicker than home, and asks one to come to the aleph on its way.

## Time line of the match

Both matches were 5 against 5. "Before" is stage 1, 14 minutes. "After" is 31 minutes, **before the last fixes**.

| | Before | After |
|---|---|---|
| Ejected to docked | 246 s | 179, 166 and 188 s |
| Deaths and launches | 1 and 1 | 3 and 3 |
| Quick chat | none | yes |

Three flights against one is a small sample. One of the three was ended by a bot that picked up the pod.

Seconds since the hand-over; the checks of the panels came before the first line:

| Start | Length | Moment |
|---|---|---|
| 65 | 18 | Duel |
| 94 | 23 | First aleph |
| 117 | 15 | Duel, shot down |
| 132 | 179 | Flight home in the pod |
| 311 | 27 | Aleph |
| 338 | 20 | Pod rescue (two pilots picked up) |
| 358 | 77 | Aleph |
| **435** | **114** | **none: on the way** |
| 550 | 8 | Duel |
| 558 | 199 | Flight home for repairs, shot down on the way |
| 756 | 28 | Duel |
| 785 | 13 | Pod rescue |
| **855** | **156** | **none: on the way (the longest gap)** |
| 798 to 1651 | 3 each | Gathering, 18 times, with gaps of about 25 s; three duels of 8 to 21 s between them |
| 1651 | 27 | Duel |
| 1678 | 10 | Gathering, shot down |
| 1688 | 188 | Flight home in the pod |
| 1877 | 21 | Duel |

After the last key press it flew for 30 minutes without any input, through two more deaths, three launches and their purchases.

### What this match showed, and what I changed

| Seen | Cause | Now |
|---|---|---|
| Your ship was missing from the director's pictures | The game hides your hull whenever your own view is the cockpit, even while the director films | Drawn; the cockpit's shaking is off too; the camera is closer |
| "Gathering" lasted 3 s, again and again | It began because nothing else happened, and that reason ended as soon as it began | Lasts up to 40 s |
| Long gaps on the way | Only the first aleph counted | Later alephs count too. Empty sectors can still leave gaps |
| It turned round between two sectors | It chose a new destination too often | Keeps one for 45 s, or until it arrives |
| "Go Go Go!" at every new hand-over | The limits on calls started again | They continue |
| "Launching with the fleet" in the middle of a flight | A new hand-over looked like a launch | Only after a real launch |
| "Flying home for repairs" while in the pod | One check came too early | "In the pod, flying home" |
| It never chose a bomber | It wanted six friends in space; 5 against 5 never has that many | Three |

## Where the key works

**Stage 1 refused** in: the chat line and choosing whom to write to, the quick chat menu, the Escape menu, Controls, the list of player
pings, help, editing your profile text, the wing menu, Options (Ctrl+F6), a paused battle, the question "leave the hangar?", and the
moment between two ships.

**All of these work now.** 27 places are tested without a window, among them flying, an aleph, a turret, the pod and the hangar. In the
real window I pressed the key in 11 panels, in flight and in the pod. The hangar and the turret were not tried in the real window: the
bot leaves the hangar in a fraction of a second, and it never sat in a turret.

**Still refused:** while a change of side or seat is under way, as a spectator, when out of lives, before the start and after the end of
the battle, with a lost connection, in VR, and everywhere outside the offline skirmish.

## Cost

About 1,260 frames each, switched on and off in turns, 1280x720, measured in the "after" match:

| | AI on | AI off | Stage 1, on / off |
|---|---|---|---|
| Game update per frame, median | 0.52 ms | 0.53 ms | 0.51 / 0.51 ms |
| Game update per frame, 95 % | 0.91 ms | 0.82 ms | 0.76 / 0.74 ms |
| Memory per frame, game's thread, median | 89.2 KB | 88.4 KB | 92.8 / 91.9 KB |

The bot thinks on its own thread: 0.18 ms per decision (median), 0.39 ms (95 %). The first decision of a battle took 100 ms there. The
last fixes add no work worth measuring, but I did not measure them again. There is no graphics card here, so drawing time is unknown.

## Proof

- **Tests:** 19 for the choice of moments and what the bot knows, and 36 tests of places, line and camera among the 139 tests around the AI
  pilot and the director, stage 1's included. All passed three times alone. The live test against a local server passed once.
- **Builds:** the whole solution and the proof tool, 0 warnings, 0 errors.
- **One fast suite:** 22,304 tests run, 5 failures, all known: three in `P1098SkyTests` and two in `P1091HudOverlapTests`, with the same
  picture hashes as in `docs/TEST_FLAKES.md`. 26 tests were over the time limit, none of them mine.

- **Pictures:** I looked at the line in both styles; the longest text fits. The corrected director picture comes from a recorded battle
  (`--hud`), with the ship placed in the filmed sector by the tool. The pictures show original art and are not in the tree.
- **The "after" match passed all its automatic checks**, with no plain bot controls sent and 100 random hand-overs in the real window.
  The faults above were found by reading its time line and looking at its pictures.

## What a person has to try

1. Hand over for half an hour and watch with F2. Is it worth watching, and is your ship always in the picture?
2. A larger battle with bombers: escort, repair, turret, bomb run and base kill have never been seen in a real match.
3. Press Alt+P in the hangar and in a turret, then take over again.
4. Are the calls and orders too many, too few, or annoying?
5. Is it right that an unsent chat line is lost when you hand over?

## About the brief

- "The pod's flight home took 3.5 to 4 minutes": confirmed, 246 s in the match before.
- "Resonator shot" is only in the old plan's list, not in the brief's; it is not built.
- An order to pick up a certain pod does not work: the bots ignore it. The pod therefore sends a rescue ship to the aleph instead.

## Seen on the way, not changed

- The ordinary director (F2 without the AI pilot) hides your own ship in the same way when your view is the cockpit.
