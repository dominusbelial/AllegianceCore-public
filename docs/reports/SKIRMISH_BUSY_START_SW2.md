# SW2 — a skirmish also starts on a very busy computer

The fault SW1 found (and did not fix): after the spawn each worker had 2 s to answer
`__state`. A late answer was read as missing bots, and the start ended with
"Skirmish fleet incomplete" although every worker was alive and working.

## What the player sees now

- **Slow bots no longer fail the start.** After the spawn the start waits for each living
  worker's bot list as long as it needs, up to 60 s. The fleet counts are the real ones.
- **A start that gives up names the reason.** If a worker is alive and still has not
  answered after 60 s (and no worker's process ended), the start says:
  "Could not start skirmish: The bots did not answer in 60 seconds. Exit and start a new skirmish."
  It no longer says that bots are missing.
- **A worker whose process ended is still reported as missing bots, at once**, as before:
  the start does not wait for the limit and ends with "Skirmish fleet incomplete: …".
- **A cancelled start ends at once** (Esc while starting): the caller's cancel is no longer
  turned into an error reply, so the game shows "Skirmish cancelled." immediately. Before,
  the old per-worker timeout swallowed the cancel and the start failed with the fleet
  message instead.
- **A normal start is not slower.** The wait ends as soon as every worker has answered;
  the test asserts a quick start finishes in under 3 s (it never reaches the 60 s limit).

## The limit, and why

`WorkerSupervisor.SpawnScenarioAsync` now uses `SkirmishBotsHost.AnswerLimit` — 60 s
(`tools/allegiance-mcp/SkirmishBotsHost.cs:38`), the limit SW1 chose for the heartbeat,
for the same quantity: one answer from bots that run at idle priority on a busy machine.
SW1 measured healthy workers on the same host taking 0.02 s with no load, 3.5 s with four
busy programs per core, 25.6 s with sixteen, and up to **45.8 s** with thirty-two
(`BOT_WORKER_MESSAGE_SW1.md`, "Measurements"). 60 s is above every measured answer.
It is a judgement from those six runs on one machine, not a guarantee (SW1 says the same).

The start's outer budget is 3 minutes (`src/Allegiance.SinglePlayer/SkirmishHost.cs:137`
in-process, `:194` for the child driver); a 60 s spawn wait fits inside it. The whole
wait is one deadline for all workers together, not per worker, so many workers do not
add up.

The limit is a constructor argument for tests (`WorkerSupervisor.cs:33`, internal
`SpawnAnswerLimit`). No player-visible setting is added, so `docs/PORT_ADDITIONS.md` is
not touched.

## The waits on the way from "start skirmish" to "ready"

| Where | Limit | What |
|---|---|---|
| `SkirmishHost.cs:137` | 3 min | in-process bots: the whole start |
| `SkirmishHost.cs:194` | 3 min | child driver: the `ready` message |
| `WorkerSupervisor.cs:49` | 90 s | `__ping` of every worker before the start |
| `WorkerSupervisor.cs:67` | 90 s | `__ping` of the in-process worker |
| `WorkerSupervisor.cs:305` | 35 s | `__ping` when restarting a stopped fleet (`SpawnScenarioAsync`) |
| `WorkerSupervisor.cs:312` | none (caller's cancel only) | `__plan` fan-out |
| `WorkerSupervisor.cs:330` | none (caller's cancel only) | `__hold true` fan-out |
| `WorkerSupervisor.cs:332` | none (caller's cancel only) | the `spawn_scenario` call itself |
| `WorkerSupervisor.cs:341` | **60 s — fixed here** | the `__state` list after the spawn (was 2 s) |
| `WorkerSupervisor.cs:382` | 2 s | `__hold false` in the `finally`; cleaned up, not a start result |
| `SkirmishBotsHost.cs:107` | 1.5 s per beat, 60 s silent | the heartbeat; starts after `ready`, and SW1 made it non-final |

Only the 2 s `__state` wait could turn a living worker into missing bots, so only it is
changed. The others are not undone by the fix: the 3 min outer budget holds 60 s, and the
35 s restart ping is for restarting a stopped fleet (recovery for bots on their own
server), which is not the normal start. The heartbeat is no longer final since SW1.

## Code

- `tools/allegiance-mcp/WorkerSupervisor.cs:335-354` — the `__state` fan-out after the
  spawn: one linked deadline of `_spawnAnswerLimit`; a worker whose process ended is
  reported lost at once (its call fails on its own, no waiting); the caller's cancel is
  rethrown so a cancelled start ends at once; a living worker that reaches the deadline
  returns an error reply marked `noAnswer`.
- `tools/allegiance-mcp/SupervisorResults.cs:15-17, 27-29, 60-61, 80-81` — the merge
  names a living silent worker as "worker did not answer at spawn completion" (a lost
  worker keeps "worker lost or unresponsive"), and adds an `unanswered` list. That key is
  **absent when every worker answered**, so the byte-pinned merge
  (`P927MultiSideTests.Legacy_merged_results_are_byte_pinned_and_have_no_new_keys`) is
  unchanged.
- `tools/allegiance-mcp/SkirmishBotsHost.cs:140-154` — the start's message: silent living
  workers give "The bots did not answer in 60 seconds. Exit and start a new skirmish.";
  a lost worker still gives "Skirmish fleet incomplete". `SpawnForTestsAsync`
  (`SkirmishBotsHost.cs:179-188`) is a test seam for the spawn step alone with a short limit.

The spawn restarts and both driver modes (in-process, and a driver on its own server) use
the same `SpawnScenarioAsync`; with quick workers the start behaves exactly as before.

## Tests

New, 6, in the three test classes the brief names: `SW1BotHealthTests` +4,
`P658SupervisorTests` +1, `P727SkirmishOptionsTests` +1.

| Test | What it proves |
|---|---|
| `SW1BotHealthTests.A_living_worker_that_lists_its_bots_after_five_seconds_still_spawns_the_fleet` | a living worker that answers `__state` after 5 s still yields the true fleet counts, with no failures (a stand-in worker) |
| `SW1BotHealthTests.A_worker_whose_process_ended_is_lost_at_once_during_the_spawn` | a worker whose process ended is lost at once (under 3 s), never reported as silence |
| `SW1BotHealthTests.A_cancelled_start_ends_at_once` | a cancelled start throws at once (under 2 s) instead of failing with the fleet message |
| `SW1BotHealthTests.A_quick_start_goes_on_as_soon_as_every_worker_has_answered` | quick workers: the start does not wait for the limit |
| `P727SkirmishOptionsTests.A_start_that_meets_silent_living_workers_says_they_did_not_answer` | the start's message says the bots did not answer, not "fleet incomplete" (real `SkirmishBotsHost` spawn step, 0.3 s limit) |
| `P658SupervisorTests.MergeSaysALivingWorkerDidNotAnswerInsteadOfBotsMissing` | the merge names silence for a living worker, keeps "worker lost or unresponsive" for an ended one |

Red before, green after (old logic put back by hand for one run, then restored):

| Run | Result | Evidence |
|---|---|---|
| 4 supervisor tests against the old 2 s wait | 2 failed, 2 passed | `~/allegiance-evidence/SW2/red-state-tests.trx` |
| the 5 s list test | failed: "the start did not wait for the late list (00:00:02.1812241)" | same |
| the cancel test | failed: "No exception was thrown; expected OperationCanceledException" | same |
| dead worker, quick start | passed (they worked before; they are guards) | same |
| the 6 new tests before any fix (first run) | 5 failed, 1 passed (the quick start) | console, same run order; the dead-worker test failed on a missing `totals` field in my stand-in, which I then added |

Green, three times, alone:

| Run | `SW1BotHealthTests` + `P658SupervisorTests` + `P727SkirmishOptionsTests` |
|---|---|
| 1 | 71 passed, 0 failed (16 s) — `~/allegiance-evidence/SW2/final-three-classes-run1.trx` |
| 2 | 71 passed, 0 failed (16 s) — `…run2.trx` |
| 3 | 71 passed, 0 failed (16 s) — `…run3.trx` |

Also run (directly affected by the merge, not in the brief's list):
`P927MultiSideTests` 18 passed, once (172 ms; again after the last change, 227 ms).
`SW1BotHealthLiveTests` and `P727SkirmishLiveTests` (Live tier) were not run — the brief
forbids the suite and Claude runs Live.

Builds, only the projects touched, with `--disable-build-servers -nodeReuse:false
-p:UseSharedCompilation=false`:

| Build | Result |
|---|---|
| `tools/allegiance-mcp/allegiance-mcp.csproj` | 0 warnings, 0 errors |
| `tests/Allegiance.ClientCore.Tests` (its dependency chain builds) | 0 warnings, 0 errors |

The tests ran with `ALLEGIANCE_PLAYER_SETTINGS` pointing at a temporary `…player.json`, so
no real profile was read or written. No fast suite, no bot match, no `tools/build-tools.sh`,
no AOT publish (the brief says not to). Evidence and scratch stayed out of the repo
(`.scratch/sw2`, deleted); TRX logs are in `~/allegiance-evidence/SW2/`.

## What I did not check

- No real skirmish was started on a loaded machine. The 60 s limit rests on SW1's
  measurements, not on a new run.
- The Live tests above, the full gate and any load/flake comparison: not run (Claude).
- The wording of the new message was not read by a person.
- Windows: not tried (the tests are platform-neutral; nothing uses signals).
- The outer 3 minute start budget was not exercised with a worker that answers at 59 s.

## Other finds, one line each

- `SpawnScenarioAsync` restarts a stopped fleet with a 35 s `__ping` (`WorkerSupervisor.cs:305`);
  a very busy restart can still fail there (bots on their own server), untouched.
- A worker that answers `__state` with an error (not a timeout) is still merged as
  "worker lost or unresponsive", as before; it is alive but the start cannot confirm its bots.
- `RegisterDesired` needs the `totals` field in a plan reply to rebuild a failed worker's
  partition (`WorkerSupervisor.cs:319`); a real worker sends it, so nothing to fix.
