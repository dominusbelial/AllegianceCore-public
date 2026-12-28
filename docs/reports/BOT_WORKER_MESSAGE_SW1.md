# SW1 — "A bot worker stopped" only when one did

## What a player gets

- **Bots that are only slow show nothing.** On a busy PC the bots may take seconds to report in. The match goes on, the numbers stay as they
  were, and a pause or seat change that is waiting is not failed.
- **Bots that really stopped are reported as before**, within about 2 seconds: "A bot worker stopped. Exit and start a new skirmish."
- **Bots that are there but stay silent for 60 seconds** are reported: "The bots are not answering. If this message stays, exit and start a
  new skirmish." The message goes away by itself if they answer again.
- **If the bots are ever being restarted**, the bar says "The bots are restarting. The match goes on." It never asks the player to leave.
  Skirmish does not restart bots today (see "Where the brief and the code differ"), so nobody will see this yet.

The bar at the top is the same in the Classic and Modern HUD, in flight and in the hangar.

## The fault, confirmed

1. `get_perf_stats` waited 1.5 s for all workers together. One late worker turned every worker's answer into an error.
2. The heartbeat read "all answers are errors" as "not healthy".
3. `SkirmishHost.ReadHealth` called `Fail`, which is final and also ends waiting commands.

On the untouched code, a worker frozen for 6 s in a real skirmish gave the false message. The same test passes now.

## Measurements

Real skirmishes on 4 cores, with extra programs that use a full core each. The bots run at idle priority, so every other program goes first.

| Extra programs | Match | Watched | Slowest answer | Bots at the end |
|---|---|---:|---:|---|
| none | 5v5 | 35 s | 0.02 s | 10 of 10 |
| 4 (1 per core) | 5v5 | 35 s | 3.5 s | 10 of 10 |
| 8 (2 per core) | 15v15 | 50 s | 10.5 s | 30 of 30 |
| 16 (4 per core) | 5v5 | 50 s | **25.6 s** | 10 of 10 |
| 16 (4 per core) | 5v5 | 200 s | 21.1 s | 10 of 10 |
| 32 (8 per core) | 5v5 | 200 s | **45.8 s** | 7 of 10 |

One program per core is already enough for the old false message.

**Why 60 s.** I first tried 30 s, native's own limit for a silent connection (`src/clintlib/clintlib.cpp:2047`). The last run broke it twice
with workers that were still working. 60 s is above everything measured. It is a judgement from six runs on one machine, not a guarantee, so
the message is not final.

## Proof in a real skirmish

| What was done | Result |
|---|---|
| Worker frozen for 5 s | Late from 3.4 s to 5.4 s, no message. The match ran 30.3 s in 30 s, with 10 of 10 bots |
| Worker killed | Message after 2.0 s in both runs. The untouched code took 0.5, 1.3 and 1.9 s; both look every 2 s, so it depends on the moment |
| Worker frozen for good | Message after 63.0 s |

I took 20 captures of the real window, at 1920x1080 and 1024x768, in Classic and Modern, and looked at nine of them. Late (normal bar),
restarting, silent and killed were each seen in both styles. The late and killed states were real. **Restarting and silent were put into the host by hand** for the picture. The files are in
`.scratch/sw1/`, which git ignores.

## Choices

- **A late question stays open.** Its answer still counts when it comes. A machine that needs 5 s for every answer is slow, never silent.
- **One late worker no longer hides the others.** This also holds for the `get_perf_stats` tool outside Skirmish.
- **Requests are written whole.** Giving up on a request while the pipe was full could leave half a line, which would have ended a worker that
  was only slow.
- **The pause command waits 60 s instead of 15 s**, the same limit as the message.

## Everything else that took a late answer for a death

Fixed:

| Where | Was |
|---|---|
| `SkirmishHost.Failure` | "Bot driver has not responded for 15 seconds"; now 60 s and the same "not answering" text |
| `SkirmishHost.SetPausedAsync` | Failed after 15 s |
| `tools/p1007-skirmish-proof/MatchRun.cs` | Worked around the fault. It still writes down the first late reply, for `late_reply_s` |
| Benchmark, sizing, smoke run and the proof tools that stop on `BotsAlive` or `Failure` | Fixed through the host, no edits |

Read the numbers only, nothing to fix: `tools/p928-allocation-proof/showcase.py`, `P900FleetRecoveryLiveTests`.
`tools/p1106-home-proof/summarize.py` counts unhealthy heartbeats; a slow one is no longer among them.

**Found, not changed** (they do not use the heartbeat):

- **Starting a skirmish on a very busy PC can still fail.** After the spawn each worker has 2 s to list its bots
  (`WorkerSupervisor.SpawnScenarioAsync`). A late list counts as missing bots, and the start ends with "Skirmish fleet incomplete".
- A pause that fails after 60 s may still reach the bots later, while the match runs. This was so before, after 15 s.
- The server drops a connection that is silent for 30 s. Probably that is how 3 of 10 bots were lost in the heaviest run; I did not check.
- Recovery gives new workers 35 s to start and then tries again, up to its own deadline.

## Where the brief and the code differ

- **Skirmish never uses recovery.** Both ways of running the bots switch it off, and `docs/MCP_FLEET_RECOVERY.md` says so. Recovery is for
  bots on a separate server. I kept it off and made the message right for the day it is used; a test runs a real recovery with stand-in workers.
- A dead worker does not start a recovery; only losing the server does. So it is still reported as stopped.
- `docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no SW1 task. The nearest is MA-033, which found the fault. Native has no built-in skirmish, so
  there is no native rule to match.

## Tests and gates

New: `SW1BotHealthTests` (7) and `SW1BotHealthLiveTests` (1, real worker processes). They cover one late reply, several late then good ones,
a killed worker beside a late one, a worker that hangs, a recovery, the perf tool and a full pipe. With the old logic put back, 6 of the 7
fail; the killed worker passes, because that always worked. The live test fails on the untouched commit with the false message.

| Gate | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 258 projects |
| New tests alone | 8 of 8, three times |
| `P658SupervisorTests`, `P727SkirmishTests` | green, not edited |
| `P900` real recovery | 11 of 11, but only with missing assemblies copied in for the run (known problem, not mine) |
| `P1114`, `P1116` | green |
| `P1093` stop tests | "slow" and one other case fail now and then; the untouched commit does the same |
| Fast suite, one run | **not green: 4 of 19,841 failed** |

The four: two known `P1091` picture differences, one known `ChaffTests` flake (3 of 3 alone), and my recovery test, which expected the old
workers to be gone too early. I corrected that test and it passed 3 of 3 alone. I did not run the whole suite again after that.
19 more cases passed over the 10 s limit on the shared machine and were fast alone. Details are in `docs/TEST_FLAKES.md`.

## What still needs a person

- Decide whether the failed start on a very busy PC gets its own task.
- Read the two new messages and say if the wording is right.
- Windows was not tried. The freeze and full-pipe tests do nothing there.
