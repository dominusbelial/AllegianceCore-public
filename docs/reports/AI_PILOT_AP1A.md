# AP1A: AI pilot, stage 1

2026-12-25. In an offline skirmish you can hand your ship to a bot and take it back at any moment. Stages 2 to 5, the AI commander
and the Watch mode are not built.

## What the player sees and does

- **Alt+P** gives the ship to a bot. The key can be changed in the key map (group SYSTEM). The game page of Options has a row that
  explains it; the row opens the key map. It is not a switch.
- While the bot flies, a small line on the left says **"AI PILOT - fly or fire to take over (Alt + P)"**, amber in Classic, blue in
  Modern. The autopilot's "on" sound plays when the bot takes over, a short click when you have the ship again.
- **You take over by flying.** Any key that moves, shoots, handles cargo or picks a target, a flight mouse button or movement, the
  stick, the throttle or a trigger. It works in the same frame, that input already counts, and the camera returns to your own view
  (cockpit or chase, whichever you used last). Alt+P works too. Speed, course, throttle, cloak, weapons, target and cargo stay.
- The bot flies to where your side fights, fights there, flies its pod home, buys and launches again. The screens follow.
- **It is off at the start of every battle.** It ends at game over, on leaving, on a lost connection, on a new match, on a change of
  side and on closing. Death, pod and relaunch do not end it. Nothing is saved, and there is no "always on" and no command line switch.
- Everywhere else the key only says "The AI pilot is only available in the offline skirmish." That includes online and LAN games,
  challenges, training, replays and benchmarks. VR has its own message. The browser does not list the key.

## Design

**Why the brain is in the game's process.** A skirmish runs its bots in a program of their own by default (`InProcessBots` is off).
That program cannot reach the player's connection, but the game already links the bot code. So the game makes a second, tiny
`BotManager` with exactly one bot: the player's ship. It opens no connection, starts no program and leaves the other bots alone.
Moving all bots into the game would have changed every skirmish; sending controls between two programs would have added delay.

**The lease** (`src/Allegiance.ClientCore/Session/ConnectionSession.PilotLease.cs`) is the player's session, lent to the brain's
thread. It has two paths:

| What the bot does | Where it goes |
|---|---|
| Stick, throttle, trigger, booster | Stays in the lease. The game's flight step reads it in one place (`AiPilotCommand`), where the player's own command would be. Prediction, poses and the server's checks are unchanged. **It is never sent.** |
| Missile, chaff, target, buying, launch, orders | The same session methods the player's keys use, but only while the lease is valid |

**Taking over** revokes the lease under the session's lock. When that returns, nothing the bot is still doing can reach the server or
the ship, even from the middle of a decision. The next hand-over starts a new bot that looks at the ship as it is then.

**Thresholds** (`src/Allegiance.ClientCore.Game/Flight/AiPilotTakeover.cs`). Native's autopilot also gives way to any flight button,
and to a stick moved by two dead zones from where it stood (`WinTrek/WinTrek.cpp:8272-8300`). Here a stick counts after a tenth of
its way past the dead zone, measured from where it rested. A key held during the hand-over counts only when pressed again.

**If the brain falls silent**, the trigger and booster are let go after 0.4 s and the stick after 1 s.

**Where things are:** the game's part is in `Game1.AiPilot.cs`, the brain's in `tools/allegiance-mcp/BotManager.Adopt.cs`, the
battle's in `src/Allegiance.SinglePlayer/SkirmishHost.AiPilot.cs`. Shared files have only small hooks.

## Proof

**Tests.** 20 in `AP1AiPilotTests` and one live test against a real local server without other bots. All passed three times alone.
They cover:

- 1,000 random hand-overs over flying, fighting, aleph, docking, hangar, pod and turret: no frame with the controls of both.
- Every end listed above, and a profile written while it was on.
- No plain bot controls sent, and nothing sent after the end.
- Ten minutes of idle stick noise at five rest positions; a bumped and a creeping mouse.

**Two bot matches, one after the other, both used.**

- **Match 1 found a real bug.** The bot had no destination and drifted out of the map. It read a copy of the world that is switched
  off by default. Now it reads what the other bots read. The live test fails on the old code and passes on the new.
- **Match 1's packet check failed because the counter was wrong:** both kinds of message have number 24. The counter now tells them
  apart by content.
- **Match 2 passed every check.** Seconds since the hand-over:

| Time | Event |
|---|---|
| 0 | Flying, home sector |
| 21, 58 | Through two alephs |
| 84 | Fires at an enemy |
| 97 | Shot down, in the pod |
| 352 | Pod docks; bought and **launched again** at once |
| 572 | Fires at an enemy, two sectors away |
| 577 | Shot down, in the pod |
| 791 | Pod docks; **launched again** |
| 810 | Fires again |

In those 13 minutes it sent 5,060 poses, 0 plain controls and 2 missiles. Then came 1,000 more random hand-overs in the real window
(275 in the ship, 725 in the pod): every take-over in the frame of the key, no frame with the controls of both. A forced game over
switched it off, and the key did not start it again on the result screen.

**Pictures.** I looked at both styles. The line first covered the chat, then the target's data and the kill messages, so it moved
twice. Its final place was set after match 2. The pictures of that place come from a recorded battle (`--hud`), not a live match.
At 800x480 in Modern it touches the ammunition gauge; at 1280x720 and 1920x1080 it touches nothing. The pictures show the original
art, so they are not in the tree; the tool makes them again.

**Gate.** The whole solution and the two tools build with 0 warnings and 0 errors. One fast suite, 22,224 tests, 7 failures:

| Failure | What it is |
|---|---|
| `AutopilotDisengageSoundTests`, 1 | **Mine, fixed.** I had used a sound that only the autopilot may play; now it is the click. 3 of 3 pass |
| `P1100RenderSnapshotTests` classic, 1 | Known in `docs/TEST_FLAKES.md` with the same difference at position 238. 3 of 3 pass alone |
| `P1091HudOverlapTests`, 2 | Known, the same picture hashes as recorded there |
| `P1098SkyTests`, 3 | Known, the same picture hashes as recorded there for the untouched code |

The suite was not run again after the sound fix, only the tests in the first two rows and the new ones.

To repeat it: `tools/ap1-pilot-proof` (the first lines of `Program.cs` say how).

## Cost

Match 2, 1280x720, about 1,200 frames each, switched on and off in turns:

| | AI on | AI off |
|---|---|---|
| Game update per frame, median | 0.89 ms | 0.88 ms |
| Game update per frame, 95 % | 1.53 ms | 1.47 ms |
| Memory allocated per frame on the game's thread, median | 85.6 KB | 84.7 KB |
| Same, 95 % | 111.3 KB | 118.5 KB |
| All threads, median | 95 KB | 94 KB |

- The bot thinks 20 times a second on a thread of its own with lower priority, never on the game's thread. A decision takes 0.23 ms
  (median) or 0.50 ms (95 %). The first one of a battle took 163 ms because it reads the game's data.
- The first hand-over of a battle costs the game's thread 11 to 21 ms once, about one frame. Later ones cost nothing measurable.
- With the AI off, the added work is a few checks per frame; the brain does not exist before the first hand-over.
- The machine has no graphics card and was busy with other work. Drawing time and 4K were not measured.

## What a person has to try with a real stick

1. Hand over with the stick at rest, hands off for some minutes. It must stay on. The noise in the tests is modelled, not recorded.
2. The same with a throttle lever left half open, and with a worn stick that does not return to its centre.
3. Move the stick gently, then firmly. Does it take over when you mean it, and only then?
4. Take over in a dogfight, in an aleph, in the pod and in the launch view. Does the ship go on smoothly?
5. Bump the desk and the mouse.
6. Listen to the two sounds; this machine has none.

## Good to know

- Keys count only while no menu, chat or map has them. With the mouse as a pointer, only its right button takes over.
- Flight keys take over in every camera view, the free camera too.
- A pod's flight home took 3.5 to 4 minutes in match 2. That is the game's normal way, but dull to watch.
- The bot takes a turret only if you already sit in one.

## What stage 2 can build on

- `PilotLease.Target` says whom the bot attacks. The brain also knows its sector and its duty; one more field beside `Target` is
  enough for a line such as "escorting the bombers".
- `AiPilotLine` makes the HUD text, and the HUD layout already keeps its place free (`HudModel.KeepClear`).
- `ReturnToOwnView` already brings the camera back from the director, so the director can run while the bot flies.
- `WhereTheSideFights` is the one place that picks a destination: the place for stage 3's key moments.
- `WhyNoAiPilot` is the one place that says where it is allowed: the place for stage 4's server setting.
