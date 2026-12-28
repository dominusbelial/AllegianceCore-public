# GH1: destroyed ships no longer come back as ghosts

## What a player gets

- A ship you saw explode, dock or fly through an aleph stays gone. Before, on a slow or busy connection, it could
  reappear and hang in space until the server next said something about it.
- Ships that really come back (respawned, relaunched, warped in, ripcorded, ejected in a pod) appear at once. With
  position updates held back 400 ms, returning ships used to appear up to 9 ticks (0.45 s) later; now it is at most 1.
- A missile that has hit no longer flies on for up to 30 seconds after such a delay.
- Nothing else looks or plays differently, in Classic or Modern HUD. There is no new setting.

## The fault

The server sends in two lanes. Kills and departures go in the ordered lane, positions in a lane where only the newest
counts. The ordered lane is emptied first, so a kill can overtake an older position. The client took any position (176)
as proof that a ship is alive and here, and revived it.

## Which messages bring a ship back

**Native.** "In the sector" is `GetCluster() != NULL`.

| Message | Effect | Native |
| --- | --- | --- |
| Light and heavy position updates | none: a ship in no cluster is skipped | `clintlib/appmsg.cpp:727`, `:813`; gunners `:791-792` |
| SINGLE_SHIP_UPDATE (78) | brings a ship in | `clintlib/appmsg.cpp:1118-1175`, SetCluster `:1160-1170` |
| SET_CLUSTER | brings in your own ship, takes every other out | `clintlib/appmsg.cpp:987-1087`, `:1012-1023` |
| SHIP_DELETE, DOCKED | take a ship out | `clintlib/appmsg.cpp:455-489`, `:1092-1115` |
| EXPORT, SHIP_STATUS, KILL_SHIP, EJECT | do not change the cluster | `clintlib/appmsg.cpp:80-105`, `:2713`, `:2747`, `:170-242` |

**Port, before.** In `src/Allegiance.ClientCore/State/ClientWorld.cs`: 176 cleared both "dead" and "gone"; so did
EXPORT, LOADOUT_CHANGE, SHIP_RESET, EJECT, SET_CLUSTER, relaunch and promote. SINGLE_SHIP_UPDATE did not.

**Port, now.**

| Message | Effect | Port |
| --- | --- | --- |
| 176 | moves a ship that has arrived, never brings one in | `ClientWorld.cs:3478`, `ClientWorld.SectorShips.cs` `AcceptsPosition` |
| Light update | never revived a ship; unchanged | `ClientWorld.cs:3528` |
| SINGLE_SHIP_UPDATE marked as arrival | brings a ship in | `ClientWorld.cs:3307`, `ClientWorld.SectorShips.cs` `ApplyArrival` |
| EXPORT, LOADOUT_CHANGE | still clear "dead", but the ship has no position in the sector and is not drawn | `ClientWorld.cs:3538`, `:4763-4773` |
| SET_CLUSTER, relaunch, promote | bring in your own ship, the launched ship, the promoted gunner | `ClientWorld.cs:2943`, `ClientWorld.FlightInterface.cs:65`, `ClientWorld.Commanding.cs:47` |

## The opposite danger: a ship that stays invisible

**The server did not send what the client would have needed.** Native announces every ship entering a sector to all
players there, and all ships there to a player entering (`FedSrv/fsship.cpp:511-545`, `:747-808`), guaranteed. The port
never did this for other players' ships: the client relied on 176 alone. Fixing only the client would have hidden every
returning ship. So the server now sends it (`src/Allegiance.Server/Server.Arrivals.cs`), just before each position pass.

Measured with a real server and connection, every position update held back 400 ms, one tick = 50 ms
(`GH1GhostShipLiveTests`). "Ghost" is how long a departed ship was still drawn, out of 16 ticks watched.

| Way back | Ghost before | Ghost now | Drawn again now after |
| --- | --- | --- | --- |
| Death, respawn, launch | 15-16 | 0 | 0-1 |
| Aleph | 8-16 | 0 | 1 |
| Dock and launch | 16 | 0 | 0 |
| Ripcord | never left the view | 0 | 1 |
| Gunner, then pod when the carrier is lost | not reached (1) | 0 | 1 |
| Own pod after ejecting | drawn throughout | drawn throughout | - |
| Drone through an aleph | 0-15 | 0 | 1 |
| You leave the sector and return | 0, others drawn after 9 | 0 | 1 |
| Resumed connection | others drawn after 8 | - | 0 |
| Joining during the match | others drawn after 9 | - | 0 |
| Cloaked contact first seen, lost, seen again | not measured | - | 0 |

(1) The old build stopped at an earlier case in that run.

A cloaked enemy your side cannot see is not announced; the test checks that nothing about it is sent.

**Bytes.** Each arrival is one 56-byte message, 65 bytes on the wire. A whole bot match sent the pilot 68-70 of them:
4.4-4.5 KB of 1.4-1.6 MB, 0.3 %. No existing message changed its layout.

## The same mistake elsewhere

| Where | Finding |
| --- | --- |
| Missiles | Same fault, **fixed**: a position after "destroyed" put the missile back for up to 30 s. An ended id now stays ended until it is fired again or you change sector. |
| Light update | Not affected. For an unknown ship it creates an empty record that is not drawn. |
| `IsGone` | Same cause as the ghost ships, fixed with them. |
| Probes, mines | Not affected: unknown ids are ignored. |
| Asteroids, stations | A late update can leave a health value behind for an object that is gone. Nothing is drawn from it. Left as it is. |

## Choices made

- **Arrival mark.** The port already uses SINGLE_SHIP_UPDATE for ordinary positions, so an arrival needs a mark:
  `otTarget = -1`. The message keeps its size.
- **Compare instead of hooking every entrance.** The port has many places where a ship enters a sector. The server
  compares, before each position pass, what it is about to send with what each viewer was told. No position can go out
  unannounced.
- **Older servers and old recordings** send no arrivals. Until the first arrival of a connection, a position still shows
  a ship, but never a dead one. Remaining gap: a pod that dies and relaunches as the same pod can stay hidden from an
  enemy until its next EXPORT, about 30 s.
- **An older client on a new server** treats an arrival as an ordinary position; nothing breaks.
- **The Rust server** does not send arrivals yet, so clients use the older-server rule there.
- **Bots, browser client and recordings** use the same `ClientWorld` and need no code of their own. Bots of one side
  share a world but receive separately, so each connection keeps its own list of arrived ships.

## Tests changed

- `Remote_ship_heavy_ships_update_after_death_clears_the_death_latch` stated the fault as a rule. It is now
  `Remote_ship_arrival_and_not_a_heavy_ships_update_clears_the_death_latch`.
- `DeadLatchRespawnLiveTests`: comments, and the own-ship failure message now says why a pose was rejected.
- `P803TurretGunnerLoopbackLiveTests` required that a gunner in the hangar has no position at all for the pilot's ship.
  That ship flew for a moment before docking, and its position was usually overwritten before it was delivered. An
  arrival is always delivered, so the test now checks that the ship is not shown.
- No other existing test was changed. The tests that pin the server's exact bytes for the position pass pass unedited.
  They call that pass directly, so the arrivals, a separate step before it, are outside what they pin.

## Results

| Check | Before | Now |
| --- | --- | --- |
| TF1's case as a test (heavy at 700, kill, heavy at 701) | - | stays dead, 3/3 |
| Both live tests of `DeadLatchRespawnLiveTests`, 40 runs, four at a time | remote 40/40, own 38/40 | remote 40/40, own 39/40 (see below) |
| Delay provoked on purpose, all ways back | ghosts in both variants | none, 3/3 |
| Bot match, positions 400 ms late: ghosts drawn too long | 37 | 0, 3/3 |
| Bot match, positions 400 ms late: ships in view but not drawn too long | 0 | 0, 3/3 |
| Bot match, no added delay: both counts | 0 | 0, 3/3 |
| P928 goldens | - | 3/3 |

The remote test never failed in 80 old runs here, so only the provoked delay shows the fault reliably. "Too long" is 1 s,
or 1.4 s with the added delay. In the bot matches the test moves the pilot to where the sides meet and shoots down bots
in view, because too few died or returned on their own to prove anything. A typical match: 31 ships seen, 14-28 returns,
5-23 shot down.

- Solution build: 0 warnings, 0 errors. `tools/build-tools.sh`: all built.
- Fast suite, once: 19,637 passed, 27 failed. 21 failures were caused by my first version and are fixed; those tests
  pass 3/3. The other 6 are unrelated: 4 pass 3/3 alone, 2 are the known P1091 difference on this machine.
- The code changed after that suite, so I ran the whole Fast set of the client project again: 2,823 passed, 0 failed.
  The full suite was not repeated.
- Live tests around this change (recordings, reconnect, spectator, cloak, gunners, launches): pass now. They found one
  real fault in my change, fixed: a recording that starts at a connection's second match replayed with one ship too many.
  They also led to the gunner test change above.
- Training tests without the long window proofs: client project 143 passed. In the MonoGame project 207 passed and 2
  failed before I stopped it at 10 minutes; the 2 fail on the old code too. The three-pass training gate was not run,
  since no lesson changed.
- Details of every failure are in `docs/TEST_FLAKES.md`.
- No screenshots: I checked what is drawn through the client's own draw rule, not by eye.

## The own-ship test ("server rejected 1 native poses")

Not related. It has one client and no other ship, and it fails with and without this change: 5 of 80 runs before,
3 of 160 after. Wherever the reason was recorded (6 of the 8) it was the travel limit. An extra 60
instrumented runs of the old code all passed. The test runs the simulation faster than real time while it waits for the
respawn, so the client's clock falls behind the server, up to 0.78 s in those runs. The server then predicts the pose
further ahead and up to 16 m of the 20 m allowance was used. That this tips over the limit under load is the likely
cause; I did not catch a failing run in detail. The test is left as it was.

## What still needs a person

- **Play a match on a poor connection** and look at kills, docking and alephs. I have not looked at a running game.
- **Rust server:** decide who adds the arrivals there. Its schema check (`tools/rs-oracle/schema/check.py`) was already
  out of date before this change. GH1 adds one more difference, the checksum of `SingleShipUpdate.cs`; no message bytes
  differ. I did not refresh it. Its `bundles` and `coverage` checks did not finish in the time I gave them.
- **Crew of a destroyed carrier:** in an ordinary kill the port leaves gunners attached to the dead ship, where native
  gives them pods (`FedSrv/FedSrv.CPP:11678-11684`). This is known and noted in `Server.Conversion.cs`; I left it alone.
- **A broken training test**, `P918TrainingOrderTests.Trainee_side_departure_...`, calls a server method with the wrong
  number of arguments. It fails without this change too.
- The plan (`MODERN_ALLEGIANCE_PLAN.md`) has no entry for GH1 or TF1, and TF1's report was not available to me.
