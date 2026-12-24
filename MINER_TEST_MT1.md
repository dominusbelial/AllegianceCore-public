# MT1 — the mining test that fails when the computer is busy

## Outcome

**No change was made.** The named test `MinerDecisionCycleLiveTests.Idle_npc_autonomously_mines_full_bag_and_sells_at_friendly_station`
never failed during this session (60+ runs), so I could not show a bad run of it and could not verify a repair.
I did reproduce the same dock/sell failure family in its sibling test under concurrency, and recorded a good-run
trace that pinpoints the mechanism. The tree is back to its found state: the temporary diagnostic test I added was
deleted, `dotnet build tests/Allegiance.Core.Tests` succeeds with 0 warnings, and `git status` shows only this brief.

## What the test depends on besides the simulation

Read in `tests/Allegiance.Core.Tests/MinerDecisionCycleLiveTests.cs`:

- The pump (`MinerDecisionCycleLiveTests.cs:91-95`) ticks the server and sleeps 1 ms per tick — a wall-clock wait,
  but the loop bound is the tick count, so load only makes the wall time longer, not the tick count smaller.
- Tick budgets: 600 ticks to target a rock, 20 000 to begin mining (`:181`), 30 000 to fill (`:190`), 20 000 to
  dock and sell (`:208`). A good run finishes the whole cycle in ~730 ticks, so the budgets are not "only just
  enough" — a failing run burns the full budget with the ship stalled.
- The spawn is fixed (`:176`, `:306`); there is no random start in the test itself. But `Mission.Random` defaults
  to `Random.Shared` (`src/Allegiance.Core/Model/Mission.cs:35`), a time-seeded global RNG the sim uses for
  collision separation (`src/Allegiance.Core/Model/Sector.cs:3066`) — a genuine run-to-run variation source.
- One bot connects over loopback TCP; its packets are applied by the per-tick drain, so their arrival tick varies
  with load. The bot's ship sits far from the action and never flies.

## Cause found (for the dock/sell text, in the P817 native-goto path)

Reproduced bad runs: running the whole file's classes (6 tests, parent + `P817NativeMinerDecisionCycleLiveTests`)
as 4 concurrent processes, `P817NativeMinerDecisionCycleLiveTests.Idle_npc_repeats_mine_sell_cycle_indefinitely_after_first_sell`
failed with "cycle 1: miner should have docked and sold (sells 0)" in 2 of 3 rounds (2 of 12 instances), while
passing 3/3 alone. The named test passed in every one of those runs.

A per-tick trace of a good P817 run (temporary diagnostic test, now deleted; trace excerpt below) shows why this
leg is fragile:

1. The full-bag miner gets `PlanTarget` = the sell station and the P817 native path
   (`src/Allegiance.Core/Sim/Ship.NativeGotoPlan.cs:172`) plans an **Enter** objective to it, feeding the
   station type's landing-bay geometry to the planner (`Ship.NativeGotoPlan.cs:86`, `:301-312`).
2. For the test's station type the first bay point lies ~400 units from the station centre
   (trace: the ship parks at dSta ≈ 400 and holds there for ~100 ticks at near-zero velocity).
3. The dock pass requires the ship inside a collision sphere before it even tests `InGarage`
   (`src/Allegiance.Core/Model/Sector.cs:5013-5022`: `contactRadius = rt.Radius + 0.5f * ship.HullType.Length`,
   station runtime radius here ≈ 300, so contact ≈ 315-320; the bay at ≈ 400 is outside).
4. The plan completes at the bay, the ship hovers, and it docks **only if it happens to drift into the sphere**
   (trace: the ship slowly rises and docks at dSta ≈ 319.8 — right at the contact radius — at t = 732).

So in the P817 path a full-bag miner can end up parked at a bay point that the dock pass cannot reach, and the
test's "docked and sold" budget is the only thing that ends the wait. Whether the ship drifts in is not under the
test's control. This matches the reproduced stall; I did not capture a failing trace myself (my diagnostic passed
every time it ran), so the stall-side of the mechanism is inferred from the good-run geometry plus the reproduction
counts, not observed directly.

The "NPC should have begun mining, got ore 0" text (mining leg, seen for both classes in
`docs/TEST_FLAKES.md`) is **not** explained by this and was never reproduced here.

Good-run trace excerpt (tick, position, ore, plan, distance to station centre):

```
t=204 ore=90/90 mine=7711 plan=8011(5) pos=(837.1,829.5,487.2) dSta=399.8   (bag full at the rock, sell planned)
t=551 ore=90/90 mine=7711 plan=8011(5) pos=(477.9,898.2, 59.3) dSta=403.0   (arrived at the bay point, 400 below centre)
t=651 ore=90/90 mine=7711 plan=8011(5) pos=(451.0,905.0, 60.8) dSta=400.3 vel=1.74  (hovering outside the dock sphere)
t=701 ore=90/90 mine=7711 plan=8011(5) pos=(450.4,905.3, 94.5) dSta=367.8 vel=24.0  (drifting up toward the station)
t=732 ore= 0/90 mine=7711 plan=-      pos=(449.6,905.8,141.2) dSta=319.8 dock=8011  (docked at the contact radius, sold)
```

## Numbers, before and after

There is no "after": nothing changed. Before (machine load average ≈ 65-100 on 8 cores during the session):

| Run | Result |
| --- | --- |
| Named test, alone, 20× | 20/20 pass (~1 s each) |
| Named test, 4 concurrent × 10 rounds | 40/40 pass |
| Named test child class (P817), alone, 3× | 3/3 pass |
| Whole file (6 tests incl. child), 4 concurrent × 3 rounds | named tests 24/24 pass; sibling `Idle_npc_repeats…` (P817) 10/12 pass — 2 fails "cycle 1: miner should have docked and sold" |
| Sibling `Idle_npc_repeats…` (P817), alone, 3× | 3/3 pass |
| `Accepted_return_to_base_slot_cleared_on_dock`, alone, 3× | 3/3 pass |

The brief's "10 rounds of four at the same time" for the named test alone produced no failure; the family only
reproduced when the whole file ran concurrently, which also suggests the full-suite context (other tests in the
same process, or sustained load) matters and was not isolated further.

## Paragraph for docs/TEST_FLAKES.md (not edited, per the brief)

> `P817NativeMinerDecisionCycleLiveTests.Idle_npc_repeats_mine_sell_cycle_indefinitely_after_first_sell` (sibling of
> the ledgered `Idle_npc_autonomously_mines…` family) failed 2 of 12 instances under four-way concurrent whole-class
> runs and passed 3/3 alone. A good-run per-tick trace shows the mechanism: with the P817 native goto plan, the
> full-bag miner targets the unload station with an Enter objective and flies to the station type's landing-bay
> point (Ship.NativeGotoPlan.cs:86,301-312), which for this station type sits ~400 u from the station centre —
> outside the dock pass's collision-sphere prerequisite (Sector.cs:5017-5018, contact ≈ 315 u for this hull). The
> miner's plan completes at the bay and it hovers; it docks only when it drifts into the sphere (observed dock at
> ≈ 320 u). A run whose ship does not drift in within the tick budget fails "should have docked and sold". The
> "ore 0" variant (mining leg, both classes) is not explained by this and was not reproduced (named test 20/20
> alone, 40/40 four-concurrent within the MT1 window).

## Ruled out, and how

- **Wall clock inside the sim**: `TickSim` → `SimPass` advances the sim clock by a fixed period per call
  (`src/Allegiance.Server/Server.Broadcast.cs:147-153`, `src/Allegiance.Server/Server.Timescale.cs:312`);
  a grep of `src/Allegiance.Core` for `Stopwatch`/`DateTime`/`TickCount` finds reads only in Profiling,
  Transport and ConsoleLog, never in the ship/mining/dock model.
- **Time dilation (P618)**: default mode is `"auto"` (`src/Allegiance.Server/ServerConfig.cs:571`), but the
  controller is fed only from `TickWork` (`src/Allegiance.Server/Server.Lifecycle.cs:1843`); the test drives
  `TickSim` (`src/Allegiance.Server/Server.Lifecycle.cs:1857`), so `_timeScale` stays 1.0 regardless of load.
- **Determinism tape**: `ClockTape` is null on this path (`src/Allegiance.Server/Server.cs:264`; no recorder is
  configured by the test), so sim dt is the plain period.
- **Random start**: spawn positions are constants in the test; `Random.Shared` does feed collision separation
  (`Mission.cs:35`, `Sector.cs:3066`) — a real variation source, but the traced stall geometry is deterministic.
- **Tick budget barely enough**: good runs complete in ~730 ticks against 20 000-30 000 budgets.
- **State left by other tests**: not observed — the named test passed in processes that also ran the other file
  tests — but not fully ruled out (see below).

## What I did not check

- I never captured a failing trace with my own diagnostic (it passed every run); the stall mechanism is inferred,
  as stated above.
- The "ore 0" mining-leg variant was never reproduced, in any configuration.
- Native C++ parity for the bay-vs-collision-sphere question (`Igc/shipIGC.cpp:843`, `clusterIGC.cpp:298-315`)
  was not examined — no time; a fix must compare with native first.
- The parent-class `Idle_npc_repeats…` alone 3× was not run (only the P817 variant alone).
- No fast suite, no bot matches, per the brief. Claude runs the full gate.

## Other finds (one line each)

- `Mission.Random = Random.Shared` (`Mission.cs:35`) puts a time-seeded global RNG inside the sim; any test that
  relies on collision outcomes inherits cross-run variation.
- The P817 native path has no logic that docks a ship at the bay point once the plan completes; docking depends
  entirely on the separate collision-sphere pass, which the bay can sit outside.
- The sibling cycle test reproduces the family without a full suite (4 concurrent whole-class runs), which gives
  a cheaper repro harness than the full sweep for whoever picks this up.
