# P1153 — Mission 4 stalls at goal 3.5: the queued goto is never accepted

**Verdict: fixed.** The stall is a P1137 regression in the port's waypoint-buoy
resolution, not a keymap or mission-script change. The Mission-4 commander's queued
goto to the mission's own buoy could not be resolved (P1137 keyed *every* buoy lookup
by the order's sender), so `AcceptQueuedCommand` refused the order as illegal, the client
never sent the accept `ORDER_CHANGE`, and native goal 3.7's
`GetCommandCondition(player, c_cidGoto)` stayed false forever. The accept also never
wrote the `c_cmdCurrent` slot the following `SetAutopilot(true)` plans from, which is why
the headless probe showed `autopilot=True` with `PlanCommandId = -1`.

Both halves are fixed to native: the mission's script buoy is registered under the
commander that names it in the queued order (P1137's provenance rule itself untouched),
and the server's `c_cmdCurrent`/`c_cmdAccepted` write gains the buoy arm of native's
`GetModel` — the accept's current-target `ORDER_CHANGE` already rode the port's existing
`ChangeSelection` path (an existing P1130 test asserts `MyAcceptedCommand == MyCurrentCommand`
and the three native messages), but the server resolved that buoy target to `NULL`, so the
`SetAutopilot(true)` that follows had nothing to plan from (`PlanCommandId = -1`). One
pre-existing parity defect found on the way (P1141 dropped native's `m_bAutopilot` condition
on the accepted-order cascade, which the retained P918 "exactly one hold" test catches) is
also fixed. Red-before/green-after tests for (a) the condition and (b) the autopilot plan;
one Classic and one Modern real Mission-4 window reach goal 3.5, fly the waypoint and aleph
legs, and complete lesson 7.

## Brief items

| # | Item | Verdict | Evidence |
|---|------|---------|----------|
| 1 | Fast deterministic repro of "accept the queued M4 goto and build a plan"; must fail on the base; check both layouts' accept key | **done** | `tests/Allegiance.ClientCore.Tests/P1153TrainingAcceptTests.cs` (production `ClientTrainingSite.CreateWaypoint` → commander's `QUEUED_COMMAND_UPDATE` → `AcceptQueuedCommand`) — **red on base** (`~/allegiance-evidence/P1153/base-red.log`), green after. End-to-end: `tests/Allegiance.ClientCore.MonoGame.Tests/P1153TrainingAcceptWindowTests.cs` builds the real M4 universe + client connection, drives native goals 1–3.5, presses `[` through the production `Game1.HandleCommandActionKeys`, and asserts the condition **and** the plan — red on base (both styles, `base-red-window.log`). Keymap: `Accept_command_key_is_bound_in_both_layouts` (Port = Home, Native = `[`, alternate INSERT via `InputLayouts.Alternates`, `TrainingInputGate.NativeDefaultKeyDown`) — **not** a keymap regression |
| 2 | Bisect from `a6d347a22` (P931) to the base; name the first bad commit; explain the change | **done** | `git bisect run` with the probe in an isolated worktree (`.scratch/p1153-bisect`): **first bad commit `9aaa46e00`** ("WIP p1137", merged by `e4b7c953b` Merge P1137). Full log `~/allegiance-evidence/P1153/bisect.log`, per-step logs `bisect-steps/`. That commit replaced `TryCommandTarget`'s id-only buoy arm with `TryCommandBuoy(command, …)` (sender-keyed), so the mission's locally-registered buoy stopped resolving for the commander's order |
| 3 | Fix to match native (accept path + player autopilot plan), citing both sides, specific defect only, red/green for (a) and (b), keep P931/P1152 fixes | **done** | § *Native intent* / *Modern approach* below: `ClientWorld.RegisterMissionBuoy` + `ClientTrainingSite.CreateWaypoint` (the mission's buoy resolves under the commander that queues it) and `Server.ShipCommands` (buoy arm of native `GetModel`, so the accept's `c_cmdCurrent` names the buoy and `SetAutopilot(true)` gets a plan). P1137's `TryCommandBuoy` and all its tests untouched; P1137/P1145/P918/P931/P1152 suites green (§ *Tests*) |
| 4 | One Classic + one Modern real M4 window: pass goal 3.5, fly waypoint + aleph legs, reach lesson 7 (kills not required) | **done** | `tools/p931-training-qualify.py --runs 1 --jobs 2 --policy hunt --style Classic --style Modern` (2 windows, kept): both pass goal 3.5, fly the waypoint (positions advancing at goal 3.8), transit the aleph (goal 5.10) and reach lesson 7 (`goal=7.7`, cloak on) — then stop on the hunt policy's own kill diagnostic (P1152b, out of scope). Two further windows with the proof's `departure` policy (the native non-kill ending) **complete** lesson 7 and print `P912_LESSON_PASS M4 Classic/Modern departure` (`goal=8.1`, `minerKilled=False targetDeparted=True`). Logs: `~/allegiance-evidence/P1153/hunt1/…`, `departure-*.out`; compact receipt `P1153_assets/windows.json` (§ *Window logs*) |
| 5 | Check Missions 1–3, 5–8 for the same `CommandQueued` + `GetCommandCondition` step; run each affected mission's proof/test | **done** | Only Mission 4 (five queued player orders, `Mission4.cs:285,350,675,705,756`) and Mission 8 (`Mission8.cs:358`, buoy created by `CreateWaypointAction` at `:346`) queue a *player* goto; Mission 5's `GetCommandCondition`s target commanded **drones** (no player accept). Both are covered by the same fix. Existing tests re-run green: `TR2BTrainingHostTests` (M2), `TR3TrainingMissions34Tests` (M3/M4), `TR4TrainingMissions56Tests` (M5/M6), `TR5TrainingMissions810Tests` (M8/M10), `P885Mission4NativeKeysTests`, `P881aTrainingMissionsTests`, `P918TrainingOrderTests`, `P931TrainingPilotTests` |

## The first bad commit

`a6d347a22` (P931) passes; every commit from **`9aaa46e00`** ("WIP p1137 (hermes lane,
spark deepseek-v4.1-flash) — pending Claude review", merged as `e4b7c953b`, *Merge P1137:
ripcord anchor parity (nearest station, min-debt ship) + waypoint-buoy ID collisions*) to
the base is bad. `git log -S "TryCommandBuoy(QueuedCommandState command"` names the same
commit as the only one that introduced the sender-keyed lookup.

What it changed (`src/Allegiance.ClientCore/State/ClientWorld.Orders.cs`, then ~line 219):

```csharp
-            case IgcObjectType.Buoy when _commandBuoys.TryGetValue(command.TargetId, out var buoy):
+            case IgcObjectType.Buoy when TryCommandBuoy(command, out var buoy):
```

and `TryCommandBuoy(short sender, short id, …)` returns true only when the sender's own
provenance entry exists — `_senderBuoys[(sender, id)]`, or a shared id-table entry owned
by that same sender. That is correct for a **received** buoy (two clients' provisional
waypoint ids collide, P1137's actual subject), but it was applied to *every* buoy,
including the buoys this client created itself.

Why that blocks Mission 4 goal 3.5, in the port's order:

1. Mission 4 goal 3.3 (`Mission4.cs:284-285`) runs `CreateWaypointAction` +
   `SetCommandAction(player, CommandQueued, OT_buoy 700, CmdGoto)`. The waypoint is
   registered **locally** (`ClientTrainingSite.CreateWaypoint` → `RegisterCommandBuoy(buoy)`,
   provenance `Na`, `ClientWorld.Orders.cs:166-168`); the queued order goes through the
   embedded server (`TrainingHost.IssueCommand` → `Server.QueueCommandForPlayer` →
   `QUEUED_COMMAND_UPDATE`) stamped with `SenderId = CommanderShip.Id` (`990`).
2. On the accept key, `CommandActionInput.Step` calls `ClientWorld.AcceptQueuedCommand`
   (`ClientWorld.Orders.cs:67`), which requires `LegalQueuedCommand(command)`
   (`:234-259`) — native's `pmodel && LegalCommand(cid, pmodel)` gate.
3. `LegalQueuedCommand` → `TryCommandTarget` → the buoy arm → `TryCommandBuoy(command)`
   with sender `990`. The mission's buoy is stored under `Na`, so the lookup misses and
   the order is declared illegal: `AcceptQueuedCommand` returns `null`, consumes nothing,
   and `CommandActionInput` builds no `OrderChange`. The server's queued slot is never
   promoted and `GetCommandCondition(player, c_cidGoto)` (native mission goal 3.5,
   `mission4.cpp:348`) never fires — the 1200 s stall P1152 measured.
4. Independently, the accept's `c_cmdCurrent` `ORDER_CHANGE` (native `SetTarget`) reaches
   the server, but the server resolved a **buoy** target to `NULL`
   (`EquipmentTarget.Resolve` only walks sector models; this port keeps buoys in the
   mission's buoy registry), so the current slot's target was cleared. The following
   `SetAutopilot(true)` (`mission4.cpp:370`) copies `c_cmdCurrent` into the plan
   (`shipIGC.cpp:3974-3978`), so with a NULL current target it had nothing to plan — the
   P1152 headless probe's `autopilot=True` with `PlanCommandId = -1`.

The keymap is *not* involved: `[` and INSERT are still the native accept keys and the
training gate still routes them (`P1153TrainingAcceptWindowTests.Accept_command_key_is_bound_in_both_layouts`).

## Native intent

* **The mission's buoy is a real mission model.** `training/mission4.cpp:317` takes the id
  from the mission's one counter (`Igc/missionigc.h:852-855`), `:336` creates the waypoint,
  `:337` queues `SetCommandAction(pShip, c_cmdQueued, OT_buoy, buoyID, c_cidGoto)` directly
  on the player's own ship copy. A buoy id is unique mission-wide
  (`Igc/buoyigc.cpp:58`), so the **identity of the ship that issued the order plays no part
  in resolving the target**.
* **The accept gate is model + legality only.** `WinTrek/WinTrek.cpp:10652-10656`:
  `cid != c_cidNone`, `pmodel = GetShip()->GetCommandTarget(c_cmdQueued)`,
  `pmodel && GetShip()->LegalCommand(cid, pmodel)`. No provenance, no sender check.
* **Accept moves both slots.** `WinTrek.cpp:10682-10683` `SetTarget(pmodel, cid)` then
  `SetAccepted(pmodel, cid)`; each writes its client slot and sends its own `ORDER_CHANGE`
  (`SetTarget` `:8823-8849`, `SetAccepted` `:8877-8906`), and the queued slot is cleared
  afterwards (`:10696`).
* **The ship's plan comes from the current slot.** `Igc/shipIGC.cpp:3974-3978`
  `SetAutopilot(true)` → `SetCommand(c_cmdPlan, m_commandTargets[c_cmdCurrent],
  m_commandIDs[c_cmdCurrent])`, and `ResetWaypoint` (`:3984-4151`) turns that into the
  execution goals the autopilot flies. Mission 4 goal 3.8/3.9 keeps calling
  `SetAutopilotAction(player, true)` while the ship approaches the buoy
  (`training/mission4.cpp:368-371`).
* **The accepted cascade needs autopilot.** `Igc/shipIGC.h:766-773`:
  `case c_cmdAccepted: if (m_bAutopilot && (m_pilotType < c_ptPlayer)) { SetCommand(current…); SetCommand(plan…); }`.
* **The server resolves any mission model.** `FedSrv/FedSrv.CPP:7337-7339`:
  `pmodel = pMission->GetModel(pfmOC->objectType, pfmOC->objectID);
  pship->SetCommand(pfmOC->command, pmodel, pfmOC->commandID)` — spans ships, stations,
  asteroids, warps **and buoys**.
* **The goal condition reads accepted OR current.** `training/GetCommandCondition.cpp:49-51`.

## Modern approach

The port's queued slot lives on the server (`Ship.QueuedCommandId`) and reaches the client
on `QUEUED_COMMAND_UPDATE` (215), which needs a provenance for the target id; that wire
divergence is a retained P424/P1137 design, so the fix keeps provenance but states it
truthfully for the mission's own buoys:

1. `ClientWorld.RegisterMissionBuoy(buoy, sender)` (`ClientWorld.Orders.cs:200-207`) — a
   buoy this client's own mission created **and** a commander orders it to is registered
   twice: as the LOCAL mission buoy (`Na`, resolvable by id like native's single id space —
   the client autopilot and by-id readers use this) and under the ordering sender's
   provenance (the key `TryCommandBuoy(sender, id)` consults). The shared id entry a local
   buoy already owns is never overwritten, and P1137's lookup rule is unchanged.
2. `ClientTrainingSite.CreateWaypoint` (`:471-485`) uses it with `CommanderId` — the same
   ship the embedded host stamps on the queued order (`TrainingHost.IssueCommand` →
   `QueueCommandForPlayer(..., CommanderShip.Id)`). With no embedded host (`CommanderId
   = -1`) it degenerates to the previous local-only registration.
3. `Server.ShipCommands` (`:1469-1483`) adds the buoy arm of native `GetModel` for the
   real-player current/accepted slots: a waypoint buoy is not a sector model in this port
   (it lives in the mission's buoy registry, `Igc/buoyigc.cpp:58`), so without it the
   accept's `c_cmdCurrent` to a buoy wrote a NULL target and the plan had nothing to copy.
   Native's `GetModel` spans the mission. (The `c_cmdCurrent` `ORDER_CHANGE` itself was
   already sent on accept: `CommandActionInput` returns `ChangeSelection` for a plain
   accept, and `HandleCommandActionKeys` then runs `SendCurrentCommandToServer` — the
   existing `P1130CommandsTests` asserts `MyAcceptedCommand == MyCurrentCommand` and the
   three native messages, so this task did **not** add a second accept message.)
4. `Ship.SetCommand` `c_cmdAccepted` (`src/Allegiance.Core/Sim/Ship.cs:2020`) restores
   native's `m_bAutopilot` half of the cascade condition (`Igc/shipIGC.h:766-773`) **for
   training**, where this port really maintains the flag (`TrainingHost.SetAutopilot` →
   `Ship.Autopilot`, every training drone created `Autopilot = true`). Outside training the
   port keeps P1141's convention — NPC autopilot is implicit in their goal slots and
   `Ship.Autopilot` stays false (`Ship.cs:1679-1683`) — so gating on it there would freeze
   every server NPC ordered by a commander (P817's miner cycle, `NpcWingmanLeadLiveTests`).
   P1141 dropped both halves, so a **paused** training drone still cascaded: three buoy
   consumers where native keeps one, the retained `P918TrainingOrderTests` "exactly one
   hold" assertion (red on the base 3/3).

## Files changed

| File | Change |
|------|--------|
| `src/Allegiance.ClientCore.Game/Training/ClientTrainingSite.cs:471-485` | `CreateWaypoint` registers the mission's buoy through `World.RegisterMissionBuoy(…, CommanderId)` |
| `src/Allegiance.ClientCore/State/ClientWorld.Orders.cs:177-207` | new `RegisterMissionBuoy` (local mission buoy + the ordering sender's provenance); `TryCommandBuoy` untouched |
| `src/Allegiance.Server/Server.ShipCommands.cs:1470-1483` | the buoy arm of native `GetModel` for real-player `c_cmdCurrent`/`c_cmdAccepted` writes |
| `src/Allegiance.Core/Sim/Ship.cs:2005-2025` | the training-scoped `m_bAutopilot` condition on the accepted-order cascade |
| `tests/Allegiance.ClientCore.Tests/P1153TrainingAcceptTests.cs` | new repro (production site + accept, plus the P1137-priority guard) |
| `tests/Allegiance.ClientCore.MonoGame.Tests/P1153TrainingAcceptWindowTests.cs` | new end-to-end M4 accept + plan test (Classic/Modern) and the keymap-in-both-layouts check |
| `P1153_REPORT.md`, `docs/reports/P1153_assets/windows.json` | this report and its compact window receipt |
| `docs/TEST_FLAKES.md` | P1153 gate/flake entry |
| `docs/reports/P1152_REPORT.md` | one-line pointer under § *Window blocked* noting the fix |

Nothing under `src/Allegiance.Server.Rust`, `tests/Allegiance.Server.Rust.Tests`,
`tools/rs-*` or `docs/plans/rust-server` was touched (Rust frozen).

## Tests

| Check | Result |
|-------|--------|
| `P1153TrainingAcceptTests` (repro, alone 3×) | **3/3 green**; red on base 1/3 with the artwork case, 2 passing structure cases (`~/allegiance-evidence/P1153/base-red-final.log`, run on the base commit `9d5358e58` in an isolated worktree) |
| `P1153TrainingAcceptWindowTests` (real M4 universe + client, Classic+Modern, 3×) | **3× green** (2 window cases + the layout case); red on base 2/2 `GetCommandCondition(c_cidGoto) never fired` (`base-red-window.log`) |
| P1137 / P1145 / ClientWorld queued / P1130 command-handler suites (3×) | green — P1137's provenance rule untouched, P1145's release unchanged, and P1130's three native accept messages (affirmative, queued ack, current target) unchanged |
| `P918TrainingOrderTests` (3×) | **16/16 green 3×** after the `m_bAutopilot` gate fix (was 3/3 red on the base — pre-existing P1141 regression) |
| P1141 drone-order + P918 command-slot suites (3×) | **27/27 green 3×** |
| P928 Live goldens (3× — `src/Allegiance.Core` changed) | **2/2 green 3×** |
| P881a M3 real-loopback (3× alone) | **pass 3/3** (the single failure inside the 97-case batch was load) |
| Missions' existing suites (M2/M3/M4/M5/M6/M8/M10 + M4 keys + keymap) | **28/28** ClientCore; 94/97 MonoGame (the 3 reds: 2 = the pre-existing P918 case now fixed, 1 = load flake; see *Flakes*) |
| Whole-solution build (`dotnet build AllegianceCore.slnx`, shared-compilation off) | **0 warnings / 0 errors** |
| `tools/build-tools.sh` (every `tools/*/*.csproj`) | **all 221 tool projects built**, exit 0 |
| AOT publish (`src/Allegiance.Server`, Release linux-x64 self-contained) | **succeeded**, no IL2026/IL3050 (`~/allegiance-evidence/P1153/gate-build.log`) |
| One fast-tier sweep (`tools/run-tests.sh --tier fast`) | **18,076 cases: 18,073 passed / 3 failed / 7 not executed**, 650.1 s (`~/allegiance-evidence/P1153/fast-tier.log`, `TestResults/tiers-20261219T182421.881106Z/`). All three reds are ledgered families on untouched paths: `P1091HudOverlapTests` Classic+Modern (host software-GL RGBA signature `C100F69A43C7A4E8` vs `DEAF3D5912741439`) and `LiveRipcordTests.Ship_anchor_reaching_zero_relocates_near_target_and_pays_energy` (**pass 3/3 alone**, 0.5 s each). |
| Showcase never-parks 5× | **4 batches green, 1 red** (12 m 19 s / 9 m 14 s / 7 m 35 s / 9 m 49 s / 8 m 55 s); the one red is the ledgered arrival-window objective (`P924_swapped_…`, `reached=18/30` at the 480 s cap) while the never-park predicate held (0.802 s). Same base rate as the P1141/P1145/…/P1154 entries (`docs/TEST_FLAKES.md`) |

## Window logs

Both windows are fresh real-window M4 runs on the final tree
(`tools/p931-training-qualify.py --runs 1 --jobs 2 --policy hunt --style Classic
--style Modern --output .scratch/p1153/hunt2`), logs at
`~/allegiance-evidence/P1153/hunt2/…` (copied receipts: `P1153_assets/windows.json`).

goal 3.5 now passes on the accept tap, and the autopilot flies the waypoint — Classic
(the Modern log is identical in structure):

```
[p912] M4 goal=3.3 elapsed=67.3
[tproof] M4 state goal=3.3 ... queued=QueuedCommandState { CommandId = 5, TargetType = Buoy, TargetId = 700, SenderId = 990 } autopilot=False
[p912] M4 goal=3.4 elapsed=70.7
[training] prompt: Press the INSERT or '[' key to accept the command.
[p912] M4 goal=3.5 elapsed=71.2
[p912] M4 goal=3.6 elapsed=71.3                       <- accepted (pre-fix: stuck at 3.5)
[p912] M4 goal=3.7 elapsed=72.8
[tproof] M4 state goal=3.7 ... target=AutopilotTarget { Kind = Buoy, Id = 700, Name = waypoint, CommandId = 5, Sender = 990 }
[monogame] training: autopilot autopilot ON → target 700 (Buoy#700)
[p912] M4 goal=3.8 elapsed=78.9
[tproof] M4 state goal=3.8 ... pos={ X = 172.31, Y = 80.95, Z = 67.72 } ... autopilot=True
[tproof] M4 state goal=3.8 ... pos={ X = 523.71, Y = 448.85, Z = 368.25 } ... autopilot=True   <- waypoint leg flown
[p912] M4 goal=4.1 elapsed=94.0                       <- goal 3.8 arrived inside 100 m
```

and the aleph leg + cloak + miner lesson:

```
[p912] M4 goal=5.5 elapsed=160.1                      <- fly to the aleph (warp 1030 'Mars')
[p912] M4 goal=5.10 elapsed=206.5                     <- transit to Mars (1031)
[p912] M4 goal=6.1 … 6.12                             <- cloak lesson
[p912] M4 goal=7.7 elapsed=310.1
[tproof] M4 state goal=7.7 sector=1031 ... cloak=True <- lesson 7 (miner hunt in Mars)
```

Both windows then end on the hunt policy's own diagnostic, not on the lesson graph:
`InvalidOperationException: M4 7.7: all four living miners left Mars without a kill; the
local hunting window was missed` (`tools/p912-training-proof/Program.cs:300`, exit −6,
399.7 s Classic / 399.2 s Modern). That is P1152b's subject (hunt kill rate, explicitly out
of scope here); the brief asks only that lesson 7 be reached.

### Lesson 7 completed through the native non-kill ending

To show lesson 7 is not merely *entered* but *completed* without a kill, the same proof
binary was run with its `departure` policy (the native ending is "ANY miner destroyed OR
the current target leaves Mars", `training/mission4.cpp:821-825`), one window per style
on the final tree (`~/allegiance-evidence/P1153/windows/final-Classic-run.log`,
`final-Modern-run.log`, outputs `final-*.out`):

```
[p912] M4 goal=3.5 elapsed=72.0                        <- Classic; Modern 71.8
[p912] M4 goal=3.6 elapsed=72.1                        <- accepted; Modern 71.9
[monogame] training: autopilot autopilot ON → target 700 (Buoy#700)
[p912] M4 goal=5.10 elapsed=207.2                      <- aleph leg: Neptune -> Mars (1031)
[p912] M4 goal=7.7 elapsed=310.8
[p912] M4 goal=7.8 elapsed=399.2                       <- lesson 7 ended natively
[p912] M4 goal=8.1 elapsed=399.7
[p912] M4_BRANCH minerKilled=False targetDeparted=True killedInMars=
P912_LESSON_PASS M4 Classic departure                  <- (Modern: identical, 71.8/207.0/399.6)
```

`complete.txt`: `M4 Classic: lesson 7 completed through its native prefix` /
`M4 Modern: lesson 7 completed through its native prefix`, both exit 0 in 400.1 s / 400.0 s.
Compact receipt: `docs/reports/P1153_assets/windows.json`.

(Kill rates are unchanged from P931: Classic 4/10, Modern 5/10 — not re-measured here.)

## Anything unfinished

* P1152b (≥8/10 M4 hunt kills per style) remains out of scope: this task only proves
  lesson 7 is reached/completed. Hunt-kill rates are still P931's measured 4/10 Classic,
  5/10 Modern (the two hunt windows here ended on that same kill diagnostic; no rate was
  re-measured, no criterion was loosened).
* TRN-0111 / TRN-0118 stay `partial` (P1152's criterion needs the kill rate); the accept
  blocker described in P1152 § *Window blocked* is removed by this change (pointer added
  there).
* No `docker-compose.yml` / service / port / env change was needed, and `GLOSSARY.md` was
  not extended (no new subsystem or term — the fix reuses `RegisterCommandBuoy`'s existing
  provenance model).
* The three Fast-sweep reds and the two triage reds are ledgered families (P1091 host
  software-GL RGBA, `LiveRipcordTests`, NPC miner/wingman live timing); each isolated
  re-run passed 3/3 or is the recorded host signature — see `docs/TEST_FLAKES.md` (P1153
  entry).
