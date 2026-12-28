# TF8 — tests that fail now and then

2026-12-24. Test files only; the tree has no server or game change.

How the runs were made: 8-core container, the host's load average was 111 to 112 (24 cores, other lanes at work).
Every run had `ALLEGIANCE_PLAYER_SETTINGS` set to a scratch file ending in `player.json` and artwork
`/srv/corpus/Artwork`. Only `tests/Allegiance.Core.Tests` was built
(`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`), 0 warnings, 0 errors.
"10×3" means ten runs, three at a time; "alone" means three runs, one at a time. Logs of every run:
`~/allegiance-evidence/TF8/logs/`.

## The table

| Test | Cause | Repair | Runs before | Runs after |
| --- | --- | --- | --- | --- |
| `SideEliminationLiveTests.Destroying_last_restart_station_eliminates_side_and_declares_winner` | Two faults. (1) The server tops the file map up with rocks at random places at every boot, so a rock can sit on the shot line and take the missile: `MissionMapGenerator.PopulateFileMapAsteroids` (`src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1275-1296`), seed drawn per boot (`src/Allegiance.Server/Server.Lifecycle.cs:1689`). (2) The round does not start at the ship: `Ship.FireMissile` moves it forward by `InitialSpeed·random(0.1,0.2)` (`src/Allegiance.Core/Sim/Ship.cs:5063,5066`; native `clintlib/clintlib.cpp:3157`), so a shooter parked at 0.55 of the missile's reach sometimes launched the round past the station, and the aim trusted the spawn orientation to survive the ticks before the shot. | `EmptySpace.ClearRocks` after `Boot` in both harnesses (`tests/Allegiance.Core.Tests/EmptySpace.cs:12`); aim at the station's centre and zero the velocity right before firing; `FireGap` now clears the launch jump plus the station's radius and stays inside the missile's reach. | 2 of 10 failed, 3 at a time, "lethal cross-side hit must destroy the station" (30 s, 31 s) | 0 of 10 at 3 at a time, 0 of 3 alone |
| `SideEliminationLiveTests.Side_with_two_restart_stations_survives_losing_one` | Same harness, same two faults. | Same. | 0 of 10 at 3 at a time on the plain code at this moment (not reproduced); 1 of 3 alone after the rocks were cleared, before the aim and gap repairs | 0 of 10 at 3 at a time, 0 of 3 alone |
| `ProbeCombatLiveTests.Lethal_hit_kills_probe_removes_from_sector_and_broadcasts_destroy_to_same_side_peer` | Same two faults: a top-up rock between the enemy and the probe, and `FireGap` at `min(0.3·reach, 150)` with the round jumping up to `0.2·speed` forward, which for a fast missile lands past or inside the probe. | `EmptySpace.ClearRocks` in `SeatThree`; `FireGap` now takes the probe's radius and clears the launch jump. | Plain 0 of 10 at 3 at a time. **Proof of the fault:** with one rock (radius 60) placed 50 m in front of the probe in a scratch copy of the test, it failed 2 of 2 with exactly the ledger's message, "lethal cross-side hit must kill the probe", at 17 s — the ledger has the same failure at 17.5 s. That copy was removed again. | 0 of 10 at 3 at a time, 0 of 3 alone (twice) |
| `ChaffTests.Live_firing_mounted_probe_launcher_creates_probe_decrements_ammo_and_broadcasts` | Suspected, not proven: the shooter sits at the map's origin, where a top-up rock can be placed, and a rock there can take the launch or the probe. Not reproduced. | `EmptySpace.ClearRocks` in `SeatThree`. | 0 of 10 at 3 at a time (not reproduced) | 0 of 10 at 3 at a time, 0 of 3 alone |
| `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` | Suspected, not proven: the class comment says the synthetic rock is the only one in the universe (`tests/Allegiance.Core.Tests/AsteroidMinedLiveTests.cs:34-38`), which is wrong — the server adds rocks at random places at every boot, so the miner can have a second rock in its mining envelope and report it. Not reproduced. | `EmptySpace.ClearRocks` after `Boot`; the test's own rock is placed by the spawner after that and stays. | 0 of 10 at 3 at a time (not reproduced) | 0 of 10 at 3 at a time, 0 of 3 alone |

`SideEliminationLiveTests.AimAndFire` also carries a diagnostic in its assertion now (armour fraction, shield
fraction, missiles left in the sector) — it is the message only, the check is unchanged.

## Not reached

- `BallotVotingLiveTests.Draw_end_to_end_offer_then_accept_then_game_over`: 0 of 10 at 3 at a time, no failure
  seen, no cause found in the time. One suspect, not checked: this file's own `ReceiveThroughCurrentTick`
  (`tests/Allegiance.Core.Tests/BallotVotingLiveTests.cs:88-104`) sends its marker with a plain `Host.Send`, while
  the working helper `ClientReceipt` sends on the stream lane after `FlushBroadcastSnapshots`
  (`tests/_shared/ClientReceipt.cs:14-40`); a marker that overtakes a coalesced broadcast would let the test read
  the client's ballot list early.
- `ShopLauncherMountNumberingLiveTests.ShopBuyOrder_LauncherGrantedAtMount0_LocksAndFires_Live`: not run — the
  `Allegiance.ClientCore.MonoGame.Tests` project was not built (time limit). No cause found.
- Items 3's debug-mode test and item 6's mine twin were not touched.

## Other finds, one line each

- `SideEliminationLiveTests.cs:651` (the debug-mode harness) has no `ClearRocks` either; its ledgered flake can
  have the same cause.
- `ChaffTests`' mine test and the other live tests that place ships at fixed spots on this map (`XXV_simple.igc`)
  can meet the same rocks.
- `AsteroidMinedLiveTests.cs:34-38` states a fact about the map that is false.

## What I did not check

No whole-solution build, no fast tier, no `tools/build-tools.sh`, no AOT publish, no bot matches, no MonoGame or
ClientCore test projects. The before-rates in `docs/TEST_FLAKES.md` were not re-derived here. The two rocks and
launch-jump causes are proven for the side-elimination kill and the probe kill; for the Chaff probe test and the
mining test the cause is a suspicion, given as such.
