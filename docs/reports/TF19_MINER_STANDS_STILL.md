# TF19 — why a miner sometimes never starts

**Verdict: the fault is in the test, not in `src/`. The test is fixed; `src/` is untouched.**
A procedurally placed map rock can sit within mining reach of the test's hard-coded spawn, so the
miner legally mines in place and never travels. The original failure is reproduced, forced, and explained.

## The failure

`NpcPilotTypeGateLiveTests.Miner_idle_npc_still_picks_the_rock`, full suite of 2026-12-24 (`4ef477019`):
the miner had a `MiningAsteroidTarget`, then "travelled 0.0" in 6,000 ticks. Its sibling
`Non_miner_idle_npc_stands_by_despite_minable_asteroid` failed too in my runs ("travelled 26.062" —
the Wingman that must not move, moved).

## What the failing console shows, in order

Captured in-process (`Console.SetOut`, lines in memory, written per failing run, removed after passing
runs; `ConsoleLog.Verbose` on for the capture). 4 copies side by side, the class run until a failure:
miner test 317 iterations, 2 failures; negative test 49 iterations, 4 failures. A further ~2,400
diagnostic iterations (same boot, per-50-tick state sampling of the test's ship object) produced 6
frozen-miner repros: 5 match the mechanism below (mining flags directly in 3, frozen position plus the
target rock's draining ore in 2); 1 (a same-sector target 337 units out, in scanner range) stayed
unexplained — most likely the planner's visibility gate rejecting the rock (`Present`/LOS,
`Ship.NativeGotoPlan.cs:191, 333-351`) — not chased. A failing miner run
(`tf19-miner-…-r046.log`) reads, in order:

1. boot, map drawn: `[boot] game … map file seed=1896560082 (drawn)` … `ready: map=XXV_simple.igc,
   13 sectors, … 322 asteroids` — the map is **procedurally generated with a seed drawn every boot**
   (`Server.Lifecycle.cs:1604`; `GameConfig.MapSeed` is null in the test config, `ServerConfig.cs:209`).
2. bot seats, mission Started; test spawns its miner: `[npc] spawned ownerless NPC ship 8099 … at
   (921, 644, 452)`.
3. immediately: `[mine] ship 8099 began mining asteroid 3 'He7622' … at (884.9, 523.5, 619.4)` —
   a **map** rock 209 units from the spawn, not the test's rock 7861 — and the rock's ore then drains
   (0.951 → 0.033) over ~1,500 ticks while ship 8099 never appears anywhere else.
4. the mission stays Started and ticking to the end (6,028 ticks, paydays, other miners working);
   no `[sideinactive]`, no `[gameover]`, no disconnect. The test's ship never moved: travelled 0.0.

The whole window matters: the clean-up at the end (session lost at disposal) is not the fault, and the
mining lines are not another ship — they are this ship, mining **from its spawn point**.

## The cause (proved)

- The miner's decision cycle picks the **nearest** He3 rock, any cluster
  (`Ship.FindNearestMinableAsteroidAnyCluster`, `Ship.cs:2876`; per-sector search `Ship.cs:2809-2845`;
  commit `DecideMiningOrSelling` → `MiningAsteroidTarget = rock`, `Ship.cs:8192-8205`; idle gate
  `Ship.TickOrder.cs:249-250`). The test's premise "XXV_simple has zero map asteroids, so this is the
  only candidate" (old test comment; the same stale claim sits in `src` at `Mission.cs:1305-1315`,
  left unchanged) is false: ~322 generated rocks, positions random per seed.
- Readiness is radius-only: `IsReadyToMine` = stopped inside `rock.Radius + 0.5*hull length + 30`
  (`Ship.cs:9060-9076`; `MiningProximityPadding = 30`, `Sector.cs:2270`). The generated rocks are big:
  the sampled frozen runs had their target 162-217 units from the spawn and were already `isMining`
  at tick 0 (diag samples: `isMining=True`, ore 0.1 → 62.1, position frozen for 6,000 ticks).
- With readiness true at spawn, `ApplyNpcAutopilot` takes the mining-controls branch
  (`Ship.cs:6726-6730`) → `ApplyMiningControls` (`Ship.NpcUpdates.cs:407-414`): face the rock, roll,
  **throttle cut** — the ship never flies. The decision cycle never re-runs while
  `MiningAsteroidTarget != null` (`Ship.TickOrder.cs:249`), so there is no retry — but none is needed:
  the ship is correctly mining.
- **Native does exactly this**: a miner stopped within `asteroid radius + own radius + 30` of its
  target mines in place (`Igc/shipIGC.cpp:1957-1964`, native corpus). So `src/` behaviour is faithful;
  a player would see a miner that starts next to a big rock simply mining it — correct.
- The negative test's Wingman: same stale premise. A generated rock overlapping/near its spawn
  **pushes** the idle Wingman 22-26 units (collision physics). Dodge cannot move it — with no plan the
  dodge branch applies no thrust (`NativeGotoPlan.cs:135-141`: `if (active) controls = Face(…)`).
  Not force-proved separately (time), but it shares the fix and the verification batch below.

## Forced reproduction (step 3)

Scratch copy of the test: sector cleared to the test rock only, then one synthetic He3 rock (radius
200) placed 220 units from the spawn — inside any hull's mining reach, outside the rock body. Result:
**identical failure** — `miner must travel toward the rock: travelled 0.0`, target the forced rock,
`isMining=True` from the first tick. Scratch files removed afterwards.

## Ruled out (step 1 reading, with the failures' consoles)

- **Match ending (last player left)**: sectors only tick while `Stage == Started`
  (`Mission.cs:1072-1076`); game over is declared on the last-player departure path
  (`Server.Lifecycle.cs:2637+` → `Server.Lobby.cs:567`). The failing runs show the mission Started and
  simulating the whole window — ruled out. (The test's Boot does keep no reference to its bot,
  `NpcPilotTypeGateLiveTests.cs:150-160`, but the bot's keep-alive thread roots it while connected,
  `Bot.cs:85, 1763-1780`.)
- **Ship docked / without a sector**: `SpawnNpcShip` places it flying, undocked, in the sector
  (`Server.cs:1437-1452`); diag samples show `sectorOfShip=1051`, `station=null` throughout.
- **Cross-cluster plan refused and never retried**: possible in shape (a foreign-cluster rock needs a
  warp/ripcord path, `Ship.cs:6926+`, `Ship.NativeGotoPlan.cs:66-84`), but every captured failure had
  a **same-sector** target. (One diag run did end frozen on a cross-sector unload plan after its rock
  tapped out — seen once, not chased; out of scope.)

## The fix (test side)

`tests/Allegiance.Core.Tests/NpcPilotTypeGateLiveTests.cs`, in `Boot`'s ship-spawner callback: after
placing its own rock, the test now removes the generated rocks from the sector under test
(`sector.RemoveAsteroid`, `Sector.cs:638`), restoring the test's original premise — the placed rock is
the only candidate. Both assertions are unchanged (miner must travel > 40; Wingman must not move > 1);
no limit widened, no state waited on — the environment now matches what the test always claimed.
`src/` untouched (the stale doc comment at `Mission.cs:1305-1315` is described above, not changed).

## Verification

- Forced repro fails the original way (above).
- Fixed class, 4 copies side by side, 100 class runs each: **400 runs, 0 failures** (the unfixed class
  failed 6 times in 366 iterations).

## Not checked

- The Wingman push-out was not force-reproduced on its own (inferred from the same premise; the
  verification batch covers the fixed test).
- The one frozen diag sample with a visible 337-unit target and no mining flags (above) — mechanism
  not proven; it is not one of the two original-suite failure modes' consoles.
- Whether a generated **warp** near a spawn could still flake either test (warps are random too; none
  appeared within 300 units in any captured failure; the fix does not address warps).
- The one-off cross-sector unload-plan freeze noted above.
- No fast suite, no bot matches, no `tools/build-tools.sh`, no AOT publish (per the brief). Only
  `Allegiance.Core.Tests` (and its project references) were built.