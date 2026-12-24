# TF1: tests that failed only on a busy machine

2026-12-23. Only tests changed. The game itself behaves as before.

## What a player gets

Nothing to see today. But a full test run used to end red with 5 to 10 failures that meant nothing, and a real failure could hide
among them. Most of those are now fixed at the cause, so a red test says more.

The search also found **one real fault in the game** (next section): a ship that was just destroyed can come back as a ghost.

## A fault found in the game (not fixed)

**On a slow connection, a destroyed ship can reappear and fly on, although its pilot is dead.** It stays until the server's next
status message about that ship. The test that shows it is `DeadLatchRespawnLiveTests.Remote_client_sees…`. The test is right; I left it alone.

- **Cause:** the server sends in two lanes, and important messages overtake position updates (`TcpTransport.cs:1793-1818`). So "ship 9 was
  killed" can arrive before an older "ship 9 is here". The client takes any position update as proof that the ship is alive again
  (`ClientWorld.cs:3473`). The comment above that line says "TCP delivers in order". That stopped being true when the second lane came (P634).
- **Native does not have this fault.** Its client ignores position updates for a ship that is in no sector (`Allegiance/src/clintlib/appmsg.cpp:726`,
  `:812`), and a kill takes the ship out of its sector (`:473-475`).
- **How often:** 24 of 180 deaths in a loop on this busy machine. In real play it needs a connection or a server that is more than one tick behind.
- **Shortest reproduction**, for `DeadLatchRespawnTests`:

      w.Apply(OwnSetCluster(myId: 7));
      w.Apply(HeavyFor(sectorShipId: 9, time: 700));
      w.Apply(KillShip.FromVictim(9, IgcObjectType.Ship, 8));
      w.Apply(HeavyFor(sectorShipId: 9, time: 701));   // sent before the kill, arrives after it
      Assert.True(w.Ships[9].IsDead);                  // fails

- **Suggested fix:** follow native, so only a status, export or sector message brings a ship back. The existing test
  `Remote_ship_heavy_ships_update_after_death_clears_the_death_latch` asserts today's behaviour and has to change with it.

## What was wrong with the tests

Plain = the test as it was and as it is now, 40 runs each, four at a time. Provoked = the suspected delay put in on purpose, in a scratch
copy, 40 runs each. The numbers are failures, before → after.

| Test | What went wrong | Plain | Provoked |
|---|---|---|---|
| `BallotVoting` Draw | read the client's list before the message arrived | 13 → 0 | 40 → 0 |
| `BallotVoting` Resign, Mutiny (not on the list) | same | 2 → 0, 3 → 0 | 1 → 0, 10 → 0 |
| `DockedStationUpdate`, both tests | same, and counted on an update that a busy server may leave out | 3 → 0, 3 → 0 | 31 → 0, 40 → 0 |
| `ShopLauncherMountNumbering` | read the loadout too early | 5 → 0 | 40 → 0 |
| `LivePositionRequest` Empty side | counted before the last message arrived | 2 → 0 | 0 → 0 |
| `WarpTransitServer` | looked between two messages that belong together | 0 → 0 | 12 → 0 |
| `MissileTracking` | server ran ahead of what the client had read | 0 → 0 | 16 → 0 |
| `P761bCommandRelay` QueuedStation | saw the order before its text was filled in | 0 → 0 | 36 → 0 |
| `MissileLock` | saw a half-filled lock | 0 → 0 | 21 → 0 |
| `ChatTargetCompose` | three players joined at once and got seats by luck | 0 → 0 | see below |
| `P974SessionOwnership` | no free thread, so a join that had not begun looked stuck | 0 → 0 | 25 and 20 → 0 (two methods) |
| `P1097SectorTexture` | same, with picture decoding | 0 → 0 | 40, 40, 40 and 4 → 0 (four methods) |
| `FO1FlareOcclusion` Refresh rate | one 20 ms pause makes the flare check turn itself off | 0 → 0 | 40 → 0 |

Mutiny did not fail in the first 40 runs. Its 3 failures came in a second 40, before I had changed that test.

**A rock in the way.** `NpcWingmanDefend`, `AsteroidCombat`, `P590PodRescue` and `P780PodRescue` fly or shoot along a fixed line on a map
without rocks. The server puts 321 rocks at random places into such a map at every boot, as native does (`Allegiance/src/Igc/missionigc.cpp:3978-4007`).
Now and then one is in the way. In 750 boots (150 for each of five tests) 10 failed: Defender 1, Lethal hit 3, Same side 5, P590 1, P780 0.
Without the rocks: 0 of 750. P780 never failed by itself; with a rock put in the pod's way it fails with the message from the ledger.

**ChatTarget.** In 120 boots with the old way of joining, the first player got the second seat 16 times. That is the order that breaks the test.

**Three tests that demand "zero bytes allocated"** (`P1066NativeScene`, `P1066BrowserScene`, `JetTargetLock`). An earlier study (P1060) found that a garbage
collection during the measurement can add bytes that nobody allocated, and made a guard for it. These three did not use the guard; now they do.
Plain: 0 → 0. This is my weakest proof: with forced collections only `P1066NativeScene` failed, 2 times in 280 runs, once with the ledger's exact 3,056 bytes.
The other two never failed here.

**The changed tests still catch real faults.** I broke each tested behaviour once in the scratch copy, and every changed test failed.

**What I could not show:** where Plain says 0 → 0, the old test did not fail by itself in 40 runs here. The proof is then the provoked
column, which gives the same message as the ledger. `LivePositionRequest` is the other way round: seen in plain runs, not provoked.

## The two HUD pictures (`P1091HudOverlapTests`)

I did not change the hashes. The layout checks pass everywhere. Only "every pixel is identical" fails.

| Software drawing against the stored picture | Pixels that differ | Largest difference |
|---|---|---|
| Modern 1920x1080 | 8,006 of 2,073,600 | 2 of 255 |
| Classic 1920x1080 | 467 | 2 of 255 |
| Modern 1280x720 | 9,754 of 921,600 | 2 of 255 |
| Classic 1280x720 | 381 | 2 of 255 |

The differences sit on the edges of letters and cannot be seen. Pictures, difference made 100 times stronger:
[Modern](docs/reports/TF1_assets/hud-1920-modern-card-software-difference.png), [Classic](docs/reports/TF1_assets/hud-1920-classic-card-software-difference.png).
A second software renderer (softpipe) gives a third pair of hashes, so a hash for each renderer would not end.

**Proposal:** keep the hash as the quick pass. If it does not match, compare with a stored picture and fail when any pixel differs by more than 4.
That passes here with room to spare. A letter moved by one pixel changes 44 (Classic) or 61 (Modern) pixels by more than 4 in the typical case.
A few very small or faint letters stay under the limit, so this rule is a little weaker than the hash. softpipe would still fail (7 and 49 pixels).

It needs one thing I cannot make here: a stored picture of **Classic without artwork from a real graphics card**. The stored Classic pictures are with artwork.

## Choices made

- **One helper for "has the client read it?"**, `tests/_shared/ClientReceipt.cs`. It sends a marker behind everything else and waits until the client has
  read it. It runs no extra game tick.
- **Rocks are removed in those tests only.** The game keeps adding them, as native does.
- **`P974` and `P1097` now run alone**, after the other tests of their project. In a normal run of the client project a queued job waited 7.2 seconds for a
  thread, longer than those tests wait. In the MonoGame project I measured at most 1.5 seconds, with four processors as on
  GitHub. (I stopped both measuring runs after 15 minutes, before the projects were finished.)
  So for `P1097` (2 seconds) the cause is shown by provoking it, not by catching it.
- No time limit, retry, sleep or weaker check was used.
- `docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no TF1 task. I followed its general rules.

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 247 tool projects build |
| Changed test classes, three times alone | 196 of 196 each time |
| One Fast suite | **FAIL**: 19,380 tests, 4 failed, 9 not executed, 1,064.6 s |
| Glossary links | OK |
| `scripts/publish-guard.sh` | Not run: it checks commits, and nothing is committed. A search of the changed files for home paths, addresses and emails found nothing. |

**The four failures.** None is in a changed test. Two are the HUD pictures, with the same hashes as before. The other two were in the ledger already and passed
three times alone: `NpcAutoLaunchLiveTests.Docked_npc_miner…` (the miner did not dock in time) and `P1042bScreenChromeTests.View_and_career_chrome…` (8,016 bytes
instead of 0). The second one is another zero-byte test without the guard.

20 tests went over the Fast time limit (15.2 s in this run). None of them is in a changed class. One suite is not proof that later runs stay
quiet; the 40-run counts above are the evidence.

## What still needs a person

1. **Decide on the ghost ship.** I recommend fixing it as its own task.
2. **Decide on the HUD picture rule**, and make the Classic picture on a machine with a graphics card.
3. **One test I did not solve.** `DeadLatchRespawnLiveTests.Own_ship_sim_resumes…` failed 2 of 40 ("server rejected 1 native poses"). It is not on the
   list and I do not know the cause. And if one of the three zero-byte tests fails again, the guard was not the whole answer.
4. **Other tests on `XXV_simple.igc`** that fly or shoot, for example `NpcWingmanAttack` and `DroneSpawnLoadout`, may have the rock problem too. Not checked.
5. **For information:** in the game, one 20 ms pause turns the flare check off until the game is restarted (`FlareOcclusion.cs:108`). That is on purpose, but slow
   machines will often lose it.
6. **Before a push:** leave out `TF1_BRIEF.md`; the publish guard refuses a brief.
