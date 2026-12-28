# FLAKY_TESTS_TF11 — causes, repairs, proof

Three tests that fail now and then. No commits; changes left in the working tree.
Built only the two touched test projects; ran only the named tests (and my own
diagnostics) alone. No fast suite, no bot matches, no build-tools, no AOT.

The two diagnosis tests named below (`TF11P877DiagTests`, `TF11P467RockDiagTests`) were removed at the merge: they were
made to find the causes and repeat what the repaired tests check. They are in the history of the task's branch.

## 1. P877MineDamageLiveTests.Chased_bot_wake_mine_damages_pursuer — FIXED

Cause (two):
1. A stale process-wide counter. `WeaponCoverage.Global` is a static singleton
   (`tools/allegiance-mcp/WeaponCoverage.cs:35`) and the unit test
   `Coverage_counters_attribute_escape_and_aleph_mine_damage`
   (`tests/Allegiance.ClientCore.Tests/P877EscapeMineTests.cs:300`, asserts
   `EscapeMineHits==1` at :330) leaves it at 1. The live test reads that counter
   (`P877MineDamageLiveTests.cs:172`) for both the loop's early exit (:173) and
   the final `hits>0` assert, so a leftover value lets the loop break and the
   counter assert pass without this run scoring any hit.
2. The test remembers the lowest hull but checks the newest. The loop tracks the
   lowest streamed hull (`pursuerHullAtStart`, :152) but the old assert re-read
   `Latest.HullFraction`. A wake mine can KILL its pursuer; the server then
   re-engages the ship at (near) full hull, so the newest hull snaps back to 1
   ("hull=1") even though the mine plainly hit.

Repair (`P877MineDamageLiveTests.cs`): `WeaponCoverage.Global.BeginRun()` at
start (:51, the same reset the BotManager constructor does, `BotManager.cs:236`);
one extra `SweepBot` after the loop (:178) so the counter reflects this run;
assert the tracked lowest hull (:187) instead of the newest hull.

Proof: 20 runs alone before the fix → 19 pass / 1 fail (run 18: "hull=1", 2 s).
After → 20/20 pass. The exact hull=1 event is ~1-in-20, so I could not force a
deterministic single failure; `TF11P877DiagTests` forces the stale ordering
(seeds the leftover Global) and shows the bounce-back directly — pursuer hull
1 → 0.05 (killed by the mine) → 0.996 (re-engaged), `minHull=0.05` while the
newest hull recovers. The first diag run (before the reset) also showed the
vacuity: the loop broke at tick ~103 with `escapeHits` still the stale 1.

## 2. P467E2eGunDamageDevLiveTests.Completing_dev_143… — FIXED

Cause: the game draws a fresh random rock scatter every boot (XXV_simple.igc,
321 rocks) and `Config()` (`P467SideGaWeaponOutputTests.cs:456`) pinned no seed.
About one boot in three drops a rock across the shooter (0,0,0) → enemy
(0,0,-gap) line (`InjectSpawn`, :500), so the single round hits the rock instead
of the enemy and `SingleRoundDrop` fails "enemy must take the single round's
damage" (:615).

Repair: `MapSeed = 1` in `Config()` (:469) — pins the scatter to a corridor-free
one, the same way the other live file-map tests do
(`NativeOwnShipDockLiveTests.cs:71`).

Proof: `TF11P467RockDiagTests` shows the unseeded scatter really blocks the line
— boot 0 puts rock 229 across it (centre 324.7 u from the fire axis < radius
359, z = −181 inside the shooter→enemy span), 1-in-3 boots; with `MapSeed = 1`
the corridor is deterministically clear (0 rocks, identical across seeded boots).
Test passes 3/3 alone after the fix. I did not catch a pre-fix real-test failure
(its ~1-in-3 rate), so the rock geometry is the proof of the bad rock.

## 3. GameOverPlayersWireTests.Rejoined_player_accumulates… — LEFT (not fixed)

Status: passes alone (8/8 here, and the gate runs). The flake is a joint/sweep
phenomenon (ledger: fails when run with its neighbours); I could not force it
alone, so per the brief I stop here rather than guess a repair.

Which ship / why: the missing ship is Bee's (side 1) — line 471 looks up
`b.ShipAssignment!.Ship.ShipId` in `server.Ships`, which is `_peerShips.Values`
(`src/Allegiance.Server/Server.cs:1015`). Confirmed mechanism in the run logs:
on game over the server migrates peers into a fresh mission and REPLACES their
ships (`[reseat] peer N -> fresh mission: new ship X (was Y)`,
`src/Allegiance.Server/Server.Lobby.cs:1156`); the old ship leaves `_peerShips`,
so a stale `ShipAssignment` lookup throws "Sequence contains no matching
element". The trigger looks like an early elimination — a side momentarily empty
while the mission is `Started` before/while seating completes — which rotates the
match earlier than the test expects. Not confirmed to the exact tick, and I did
not change the test or the game.

## Other finds (one line each)

- P877's "wingman" never actually spawns (the spawner makes only 2 ships), so the
  bot's escape gate is met by low hull, not by being outmatched — the comment
  overstates it.
- GameOverPlayers' `Request()` gives all three bots the same SteamID; harmless
  here (all three seat), but worth noting.

## What I did not check

- The full fast suite, bot matches, `tools/build-tools.sh`, AOT publish (brief).
- A joint-run reproduction of test 3 (brief limits runs to the named tests, alone).
- A pre-fix P467 real-test failure (intermittent; used the rock geometry instead).
