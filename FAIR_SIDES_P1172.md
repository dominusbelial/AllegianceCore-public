# P1172: the sides stay fair after a conversion

2026-12-23. Only in zombie games with the `--humans-vs-ai` bot driver. No new option, no server change. Nothing is committed.

## What players see

- **A conversion no longer makes the hive bigger.** The converted pilot arrives and an AI pilot leaves, usually within a second or two.
- **It does not make the hive smaller either.** Before, the AI side was sized as if the converted human had gone home: with 8 humans, three
  conversions would have shrunk it from 12 to 8 half a minute later.
- **The human side gets a bot back only up to three seats.** From 8 humans down to 3, every conversion is a real loss.
- **The last humans are not left alone.** Their replacement wingman comes at once. A player who only lost their connection still
  has their seat kept for 30 seconds.
- **AI pilots on a strike keep flying** as long as another one can leave. The AI commander, miners and builders always stay.
- **Next match:** everybody is human again and both sides are back at their starting sizes, within 12 seconds for 8 humans.

## The table

Real driver, real server, loopback. Each conversion is the server's own: an infecting hit fills the meter, the ship explodes, the server moves the
pilot. The test only launches the victim and applies that hit. "Settled" is the time from the hit to the final sizes.

| Humans in the game | Converted | Human side: humans + bots | Hive: AI + converted | Settled |
| --- | --- | --- | --- | --- |
| **1** | 0 | 1 + 2 | 5 + 0 = **5** | |
| | 1 | 0 + 3 | 4 + 1 = **5** | 1.2 s |
| | next match | 1 + 2 | 5 + 0 = **5** | 2.2 s |
| **3** | 0 | 3 + 1 | 5 + 0 = **5** | |
| | 1 | 2 + 1 | 4 + 1 = **5** | 1.2 s |
| | 2 | 1 + 2 | 3 + 2 = **5** | 0.3 s |
| | 3 | 0 + 3 | 2 + 3 = **5** | 0.2 s |
| | next match | 3 + 1 | 5 + 0 = **5** | 4.7 s |
| **8** | 0 | 8 + 1 | 12 + 0 = **12** | |
| | 1 | 7 + 1 | 11 + 1 = **12** | 1.5 s |
| | 2 | 6 + 1 | 10 + 2 = **12** | 0.2 s |
| | 3 | 5 + 1 | 9 + 3 = **12** | 0.2 s |
| | 4 | 4 + 1 | 8 + 4 = **12** | 0.2 s |
| | 5 | 3 + 1 | 7 + 5 = **12** | 0.2 s |
| | 6 | 2 + 1 | 6 + 6 = **12** | 0.2 s |
| | 7 | 1 + 2 | 5 + 7 = **12** | 0.3 s |
| | 8 | 0 + 3 | 4 + 8 = **12** | 0.2 s |
| | next match | 8 + 1 | 12 + 0 = **12** | 11.4 s |

At every step the hive was one larger for a moment and never smaller, and no new bot joined it.

**In quick succession** (one run of about two minutes, 7 humans at the start):

| What happened | Human side | Hive | New bots in the hive |
| --- | --- | --- | --- |
| Start | 7 + 1 | 11 + 0 = 11 | |
| Three converted in one tick, an eighth human joins, two more converted, another drops out and returns after 8 s | 3 + 1 | 7 + 5 = 12, at most 16 for a moment | 1, the seat the eighth human brings |
| A converted pilot drops out and returns to the hive | 3 + 1 | 7 + 5 = 12, 11 while they were away | 0 |
| The last three converted in one tick | 0 + 3 | 4 + 8 = 12 | not counted |

## When the last human is converted

This is what the server does today; who should win is still the owner's decision 5.

- **With this driver the match simply goes on.** Bots are connected players, so the human side is not empty: a commander and two wingmen hold it
  against the hive, in which all the humans now fly. I watched it for 35 seconds: nobody won, and both sides stayed active.
- It then ends like any match: a side loses its bases, the time runs out, or the hive's finale is decided.
- **Without connected bots on the human side the hive wins at once**, "by outlasting all other sides", as in native
  (`Allegiance/src/FedSrv/fsmission.cpp:1147-1149`). That also happens if the driver is down at that moment.

## Choices

- **8 humans who have become 5 + 3 still count as 8**, so the hive's target stays 12. The sizes answer "how many people are playing"; whom they
  play for is what the conversion decides. The hive still gets stronger, because people replace AI pilots.
- **The filler comes at once after a conversion**, not after the 30-second grace: that grace keeps a seat for somebody who may return.
  If another human dropped out in the last 30 seconds, the driver cannot tell whose seat is free and waits.
- **A human who joins during a conversion** raises the target five seconds later. The driver sends no bot away that it would miss then.
- **The hive keeps one seat free below `maxPlayersPerTeam`** in zombie games. The server converts nobody into a full side, so a hive filled
  to the limit by bots would have made conversions impossible.
- **"On a strike"** means a committed wave with its escorts, a raid, or the finale's bombers and escorts. A pilot already in a pod is not. If
  everybody is on a strike, one of them goes.
- **A cured human** is the same rule backwards: the hive gets its AI pilot back at once and the filler leaves. P1189 is not in this base, so I tested it
  with the server's ordinary change of side: both sides were right after 0.2 s.
- **The driver knows a zombie game from the server's own `zombie` ruleset** (MA-042). Elsewhere it behaves and prints as before.
- **The log line** counts all humans and ends with the converted ones, in zombie games only:
  `[humans-vs-ai] humans 8 ai target 12 ai now 12 filler 1 converted 3`

This is port behaviour; native has no conversion and no such driver. `MODERN_ALLEGIANCE_PLAN.md` had no entry for P1172; I added it to the line of MA-036.

## Needs a person

1. **Decision 5: what happens when the last human is converted.** See above. Today it depends on whether bots are connected.
2. **Is it fun?** With 8 humans converted, the 12 seats of the hive are 8 people and 4 AI against 3 bots. That ends quickly, or it is
   a long hunt; only playing it will tell.
3. **Leave room in `maxPlayersPerTeam`.** At the limit, two pilots infected in the same second share one free seat: the second loses the ship and
   stays human. With the default 32 this starts at 21 humans.
4. **Restart the driver with the new build.** The server needs no update for this. I deployed nothing.
5. **An old test is out of date**, unrelated to this task (see the gate): `P1071PerpetualLiveTests.Public_example_boots…` expects 32 connections per
   address, while the example file has said 64 for some time.

Limits to know: a converted player marked AFK does not count as a human, as on the human side.

## Gate

| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 261 tool projects built |
| New tests, 3 times alone | all passed each time: 8 without a server, 7 with the real driver and server |
| P1156B1's own tests, 3 times | all passed each time, the three live ones included |
| Older backfill, bot login and ruleset tests, once | 51 of 52. The one failure is the outdated test in "Needs a person" |
| Port additions, glossary links, server option record | clean; no server option changed |
| Fast suite, once | **not green:** 20,074 passed, 6 failed, 9 not executed |

- **None of the six failures is in code I changed.** Five are in the flake ledger with the same symptoms: two are the known HUD picture hashes, which fail
  every time on this machine, and three pass 3 of 3 alone. The sixth, `P847MissionRulesCertifyTests.Side_leave_pays_the_leavers_money_out_immediately`, timed
  out connecting under load and passes 3 of 3 alone. I added it to `docs/TEST_FLAKES.md`.
- 52 tests also ran over the suite's time limit, none of them mine. Other work kept the load average around 80.
- **One of my own checks was wrong at first:** a line I added to a P1104 test counted a raid's home defender as being on a strike. I corrected the test, not the
  driver, and ran that group three times again.
- **"3 times alone"** means that nothing else of mine was running. Within a round I ran the scenarios side by side, each with its own server.
- **Set by the test, not flown:** the victim's launch, the infecting hit, the end of the match, and which pilots are on a strike in the live strike test. No whole
  zombie match has been played with this driver.
- **Not run:** the training tests (no lesson changed), `docker compose config` (compose file unchanged), and the publish guard, which checks commits. I searched
  the changed files for home paths and emails: none. No pictures, because nothing on screen changed.

## Where to look

`tools/allegiance-mcp/BackfillDriver.cs` (counting and targets), `BackfillSeats.cs` (who goes, when a seat is filled), `BotManager.Backfill.cs` (zombie game,
strikes), `HumansVsAiMode.cs` (the free seat). Tests: `tests/Allegiance.ClientCore.Tests/P1172FairSidesTests.cs`. Setup guide:
`docs/PUBLIC_PERPETUAL_BATTLE.md`.
