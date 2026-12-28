# AC1: AI commander, switched during the battle

2026-12-26. In an offline skirmish you can hand your side's command to the AI and take it back at any moment.

**Please try handing back first.** The one real battle allowed after the change found a fault there: the money and the server's
leadership stayed with the player. It is repaired and tested, but no full battle has run since. See "Proof".

## What the player sees and does

- **Alt+E** gives the command to the AI, or takes it back. It works at once and asks nothing: flying, dead, in the pod, in the hangar,
  on the map, with the Esc menu, the buy panel or the chat open. It can be changed in the key map (group PANES / MENUS). The game page of
  Options has a row that explains it.
- A small line on the left says who commands: **"AI COMMANDS - Alt + E: you"** or **"YOU COMMAND - Alt + E: AI"**, amber in Classic,
  blue in Modern. When the AI pilot flies, it stands under the pilot's line. The status bar at the top follows too.
- **You also take the command by commanding:** buy something, order a miner, builder or fighter, or type `#mutiny`. Flying, shooting,
  an order to your own ship and quick chat do not count.
- **While the AI commands, the side's money is not in your purse.** If you buy then, you get the command, the money follows, and the
  purchase is made as soon as it is there (at most ten seconds; otherwise it is dropped).
- **When you take over,** the AI buys and orders nothing more. What is paid for or under way goes on.
- **When you hand back,** the AI goes on from what it finds:
  - It does not buy again what you researched, built or bought.
  - A builder you sent to an asteroid keeps that asteroid. One you sent elsewhere stays there, and the AI does without it.
  - A bot pilot finishes your order before the AI gives it a new one. Miners are never ordered by the AI.
- **Every battle starts as "Commander" in the skirmish menu says.** The change ends with the battle, on a new match, on a change of
  side and on leaving. Nothing is saved.
- Everywhere else (online, LAN, challenges, training, replays) the key says "The AI commander is only available in the offline skirmish."
  The browser does not have it.

## Design

**How the two starts differed.** The game told the bot program once, at its start, whether a person commands.

| Menu | Bot commander | Money |
|---|---|---|
| You | never created | all bots give their pay to the player; those donations also make the player the server's team leader |
| AI | created | all pay goes to the team leader, which is a helper bot that never spends; the commander has only its own share |

**What moved the seat before.** Only `#mutiny`: a vote of about 30 seconds (`FedSrv/fsmission.cpp:6098-6143`). It changed the server's
leader, but the bot commander did not know and went on buying: two commanders. The code in `BotManager.HumanSide.cs` is only for
servers with humans against AI, not for the skirmish.

**One seat, one message.**

1. The battle itself (`SkirmishHost.Command.cs`) keeps the one answer to "who commands". It dies with the battle, so nothing can be left on.
2. The game tells the bot program with one new message: "the player commands", or "the AI commands", with the player's last orders to
   builders. The newest wish wins; it is repeated until answered.
3. The bots **park** the commander, or resume the same one. It buys and orders only under one lock, and the change takes that lock. So
   once a change is through, no purchase or order can follow. A second commander is never made.
4. Leader and money follow with the game's ordinary messages (`FedSrv/FedSrv.CPP:7624-7687` and `:5516-5658`). The server's rules are
   unchanged.

**Where things are:** the key, line and acts in `Game1.AiCommander.cs`; the bots' seat in `BotManager.PlayerCommand.cs`; going on after
the player in `ResearchCommander.Handover.cs`. Shared files have only small hooks.

## Proof

**Tests: 29 new, passed three times alone.**

- 1,000 random changes on a real local server with the real bot commanders, no fleet: always one commander, and not one coin spent by
  the AI while the player commanded. The server's leader followed within 0.7 s to the player and 0.06 s to the AI.
- 1,000 random changes beside the running purchase loop, 1,000 against the donation rules (no money lost), 1,000 random acts in the game.
- After handing back: research, ships, builders and asteroids as listed above.
- The key in every state and panel, both menu starts, every end of a battle, the online message, a profile written while it was changed.

**Before (unchanged game, menu "AI"):**

| Time | |
|---|---|
| 25.0 s | the player types `#mutiny`; a helper bot holds 14,000 |
| 54.9 s | the player becomes the server's leader |
| 59.1 s | the **AI** still pays 10 for Weedcore 03 |
| 69.3 s | the **AI** still pays 65 for .TowerAC |

**After (the real game window, menu "AI", seven changes):**

| Time | |
|---|---|
| 22.0 s | Alt+E in the hangar: the player commands; bots told in 35 ms; leader and 14,000 there within 0.3 s |
| 23.3 s | the **player** pays 10 for Weedcore 03; the AI pilot then flies the ship, the player still commands |
| 26.6 s | Alt+E in space: the AI commands. **Fault: leader and 13,990 stay with the player** |
| 59.2 s | the **AI** pays 75 for .TowerAC from its own small share |
| 60.9 s | the player buys: the player commands and pays 925 for .TowerAC |
| 69.9 s | Alt+E with the Esc menu open: the AI commands (same fault) |
| 84.2 s | an order to a miner: the player commands |
| 89.2 s | Alt+E: the AI commands (same fault) |
| 100.5 s | `#mutiny`: the player commands at once |
| 101.6 s | game over: back to the menu's "AI"; the key does nothing; the profile still says "AI" |

- In none of the player's turns did the AI buy anything.
- **The fault:** the game shows bots under friendly names ("Raptor_bot") and so did not find the commander by its real name. It now asks
  the battle's own server. The live test had missed it because it used the real names; it now uses the friendly ones, as the game does.

**Pictures** in both styles, looked at. In the first version the line covered the last chat row when the pilot's line was on; that is
why it now stands below it. The final pictures are over a recorded battle. Not photographed: the Options row, windows other than
1280x720, and Modern's weapon panel with both lines on.

**Gate.** Solution build: 0 warnings, 0 errors. One fast suite, 22,288 cases: 6 failed.

- Five are the known picture mismatches in `docs/TEST_FLAKES.md`, with the same checksums.
- **One was mine:** the new key's row made the second key help page too full at 720 lines. The row now stands under PANES / MENUS with a
  short text, and the page fits; the test's limits are unchanged.
- 38 tests ran over the time limit, one of them mine (39.9 s for the 1,000 changes). Its loop starved the test on a busy machine; that is
  fixed, and it takes 0.9 s alone.

After these fixes I rebuilt (0/0) and ran the help, key, Options and AC1 tests three times alone, all passed. The whole suite was not
run a second time, because the brief allows one.

To repeat it: `tools/ac1-commander-proof` (the first lines of `Program.cs` say how; `--hud` makes only the pictures).

## What a person has to try

1. **Hand back in a real battle:** command, save up some money, press Alt+E. Your money must go to 0 and the AI must start buying big things.
2. Take over in the middle of a fight, on the map and in the hangar. Is it at once?
3. Buy something while the AI commands. Is the short wait clear enough?
4. Send a builder to an asteroid of your choice, hand over, and watch whether it builds there.
5. Play ten minutes with several changes. Does the AI's plan stay sensible after yours?
6. Is the line clear, and is Alt+E comfortable? Listen to the click; this machine has no sound.

## Where the brief is wrong or contradicts itself

- The plan at its end says the AI commander is off at the start of every battle. Scope 6 says each battle starts as the menu says, and
  the menu's default is "AI". I followed scope 6.
- `BotManager.HumanSide.cs` does not move the seat in a skirmish (see above).

## Noticed, not changed

- **In an "AI" start the side's money lies unused** with a helper bot (14,000 in both runs) until the command moves for the first time.
  After that the AI has all of it, so it will play stronger than in a battle where you never press the key.
- Under very heavy load a bot program can need seconds to answer. The key's effect on the bots waits for that as well.
