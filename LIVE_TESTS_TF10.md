# TF10 — more live tests that fail now and then

2026-12-24. Test files only: `tests/Allegiance.Core.Tests/BallotVotingLiveTests.cs` and
`tests/Allegiance.Core.Tests/SideEliminationLiveTests.cs`. No server, sim or game change.

How the runs were made: this container (16 cores), host load average 38 to 63 while the runs went on.
Every run had `ALLEGIANCE_PLAYER_SETTINGS` set to a scratch file ending in `.player.json`, artwork
`/srv/corpus/Artwork`, `TMPDIR` and all build output inside `.scratch/` of this worktree. Only
`tests/Allegiance.Core.Tests` and `tests/Allegiance.ClientCore.Tests` were built
(`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`), 0 warnings, 0 errors.
"10×3" means ten runs, three at a time; "3 alone" means three runs one at a time.

## The table

| Test | Cause | Repair | Runs before | Runs after |
| --- | --- | --- | --- | --- |
| `NpcWingmanDefendLiveTests.Defender_disengages_when_chased_enemy_flees_and_returns_to_charge` | **Already repaired** by TF1: a top-up rock could sit on the chase/return line; the harness clears them (`tests/Allegiance.Core.Tests/NpcWingmanDefendLiveTests.cs:120`, `EmptySpace.ClearRocks`). Ledger's newest row for it is TF1's own (0 of 750 boots). Nothing newer is listed. | None (skipped). | 3 alone: pass 3/3 (5 s each) | — |
| `MissileLockLiveTests.MissileLock_BuildsPartialThenFull_AndPosts_Tips_OverTheWire` | **Already repaired**: P1020 closed it (read the lock under the session's `Gate`; ledger, "P1020 missile-lock partial-tip test — RESOLVED", and TF1's provoked 21/40 → 0/40). Every ledger row says "Resolved by P1020". | None (skipped). | 3 alone: pass 3/3 (5 s each) | — |
| `P739TimerLiveTests.Warp_bomb_notice_matches_captured_blast_deadline_and_stays_in_mission` | **Already repaired** by P1056: the deadline is compared as production's own `clock + slot 32` expression through `TimerBounds.WarpBombDeadlineMatches` (`tests/Allegiance.Core.Tests/P739TimerLiveTests.cs:81-88`), which ends the one-ULP 5/7/10 s boundary failures. Newest ledger row for it is P1056's (2026-11-19); nothing newer. | None (skipped). | 3 alone: pass 3/3, all three delay rows (5 s each) | — |
| `BallotVotingLiveTests.Draw_end_to_end_offer_then_accept_then_game_over` | **Suspected, mechanically shown, not reproduced live**: the test's own `ReceiveThroughCurrentTick` sent its phase marker with a plain `Host.Send` (ordered lane, `coalesceKey == 0`), after `FlushBroadcastSnapshots` had put the accept-draw broadcast on the *stream* lane. The peer sender drains the ordered lane first and the stream lane second (`src/Allegiance.Core/Transport/TcpTransport.cs:1802-1821`), so the marker overtook the broadcast and the test read `a.Ballots`/`b.Ballots` before it had been filled — the ledger's "empty collection" at the accept-draw assertion. TF8 ran 10 at 3 a time without a failure and named this suspect. | `ReceiveThroughCurrentTick` now calls `ClientReceipt.Drain` with a per-bot predicate on `Pings` (`tests/_shared/ClientReceipt.cs:31-44`): the marker rides the stream lane under its own key **after** the flush, so it leaves behind everything already sent, and the test waits until every bot has decoded it. No tick count, pause or weaker check. | 10×3 pass 10/10 (TF8 and here); failure not seen, so no before-rate of my own | 10×3: pass 10/10 (5 to 7 s); 3 alone: pass 3/3 (5 to 6 s) |
| `DeadLatchRespawnLiveTests.Remote_client_sees_victim_again_after_death_and_respawn` | **Not found; described, test left as it is.** TF1 judged it a game fault (ledger, "Not solved … is a **game fault**") and the test already avoids the one test-side trap it had: it drains the already-sent TCP death frames without advancing a tick (`tests/Allegiance.ClientCore.Tests/DeadLatchRespawnLiveTests.cs:87-95`), so a respawn loadout EXPORT cannot clear `IsDead` before the poll sees the death. The remaining risk is on the server/receive side (the kill's KILL_SHIP reaching the same-sector peer), which this lane may not touch. | None (no test-side cause found in the time). | 3 alone: pass 3/3 (5 s each) | — |
| `SideEliminationLiveTests.Debug_mode_elimination_still_declares_winner_with_zero_players` (the debug harness) | **Proven for the shot, by the two causes TF8 proved in the same file.** (1) The debug harness booted the file map without clearing the random top-up rocks (`MissionMapGenerator.PopulateFileMapAsteroids`, `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1275-1296`, called from `src/Allegiance.Core/Model/Mission.FileMap.cs:42`), so a rock could sit on the shot line and take the no-Dispersion Combo round. (2) The round does not start at the ship: `Ship.FireMissile` places it `InitialSpeed · random(0.1, 0.2)` ahead (`src/Allegiance.Core/Sim/Ship.cs:5063,5066`; native `clintlib/clintlib.cpp:3154`), so the old gap (`min(0.55·reach, 170)`, `SideEliminationLiveTests.cs:104-105` before) could launch the round past a radius-40 station or inside it. | `EmptySpace.ClearRocks` after `Boot` in the debug harness; `FireGap` now clears the launch jump plus the station's radius and stays inside the missile's reach; `AimAndFire` stops the shooter and aims it at the station's centre instead of trusting the spawn orientation. The same two `ClearRocks` calls were added to the `Seat` and `SeatThree` harnesses because the shared `FireGap`/`AimAndFire` change puts their shots on this code too (same proven cause, same file). | 3 alone: pass 3/3 (0.35 s each); before the repair `Side_with_two_restart_stations_survives_losing_one` failed 1 of 3 alone (29 s, "first station must be destroyed") | Debug harness: 10×3 pass 10/10 (5 s); 3 alone pass 3/3 (4 to 5 s), then **1 of 3 failed again** after only a comment change (17 s, "lethal hit must destroy the debug station") — a cause remains, not found. `Destroying_last_restart_station…`: 3 alone pass 3/3. `Side_with_two_restart_stations…`: 10×3 pass 10/10, 3 alone **still 1 of 3 failed once** (20 s, same "first station must be destroyed") |

## What I did not reach

- `SideEliminationLiveTests.Side_with_two_restart_stations_survives_losing_one` is not in this brief, but
  the shared `FireGap`/`AimAndFire` repair lands on its shot: after the repair it passed 10 of 10 at 3 a
  time and 2 of 3 alone. Its one remaining failure (20 s, "first station must be destroyed") was not
  root-caused. TF8 saw the same 1-of-3 rate for it after clearing the rocks and before its aim/gap repair;
  with the aim/gap repair in place here it still failed once, so a third cause remains (not found).
- The debug harness of `SideEliminationLiveTests` still failed 1 of 3 alone once after the repair
  (17 s, "lethal hit must destroy the debug station", `SideEliminationLiveTests.cs:706`). With the
  rocks cleared and the shot aimed, a third cause remains: I did not find it. The armour/shield state
  and the missiles left in the sector were not printed (TF8 added such a diagnostic to the two-station
  test only).
- `DeadLatchRespawnLiveTests` item was not root-caused; see the table.

## Other finds, one line each

- `BallotVotingLiveTests.cs` `Flush` still uses a fixed 40 ticks before the receipt; harmless now that the
  receipt orders correctly, not changed.
- `SideEliminationLiveTests.Eliminating_side2_sends_side_only_gameover_to_it_alone` shares the `SeatThree`
  shot; it was not run (quarantined by `Trait("Lane", "LiveTiming")`).

## What I did not check

No whole-solution build, no fast tier, no `tools/build-tools.sh`, no AOT publish, no bot matches, no
MonoGame/browser test projects. The before-rates in `docs/TEST_FLAKES.md` were not re-derived. The
Ballot cause is a mechanism (lane order) that I did not make fail in a run. The rocks/launch-jump cause
is proven for this file by TF8's scratch-rock experiment, not re-proven here. Host load during the runs
was 38 to 63, so "pass 3/3 alone" is weak evidence for the two skipped items.

## At the merge

This work started before TF8 was merged. TF8 has the same missile gap and aim repair, so only two things were taken: the ballot repair and `ClearRocks` in the debug harness.
