# SB1 — the server writes down the whole battle

**Both parts are done.** Nothing is committed. Before the 200v200, please do the two things at the end.

## What it holds

Every ship in every sector, twenty times a second (place, attitude, speed, throttle, booster, hull and shield), and every
launch, dock, hull or sector change, eject and death with its killer; every shot and what it really hit; missiles, mines,
probes, explosions; stations, rocks, ore and alephs as they change; sides, map, clocks, start and end. No player names,
chat, addresses or tokens. Sides are called `Team 1`, `Team 2`, because a player can type a side's name in the lobby.
Format: `docs/BATTLE_LOG.md`.

## How to turn it on

In the server's JSON file: `"battleLog": { "enabled": true, "folder": "battle-logs" }`. The files lie in that folder, one
per match: `battle-20261224-193802-game1.albl` (UTC).

In Docker, no JSON change is needed:

    ALLEGIANCE_BATTLE_LOG=/server-identity/battles docker compose up -d server
    docker compose cp server:/server-identity/battles ./battles        # after the match

`/server-identity` is the volume that survives a new container. Check for `[boot] battle log = on` in the server's log.
Then `battle-export battles/<file>.albl out` writes the same six files as before; `docs/BATTLE_EXPORT.md` lists the new
fields. While a match runs, the file shows both sides without fog to anyone who can read the folder.

## How big, how fast

| | 400 ships, 45 minutes | bot match, 63 ships, 4 minutes |
| --- | --- | --- |
| server's file | 144 MB (55 KB/s) | 1.9 MB |
| export, whole match at 30 Hz | 106 s, 1.3 GB, 763 MB memory, about 1.7 GB of temporary disk | 1.6 s, 12 MB |
| export, one minute of it | 3.0 s, 29 MB (one sector: 0.5 s; 60 Hz: 5.7 s) | |

The file ends at 2,048 MB unless `maxFileMegabytes` says otherwise.

## What it costs the server

The tick copies plain values; another thread compares, packs and writes. The 400 ships are synthetic: ordinary hulls of the
stock core on `m2xspiderw`, spread over its 13 sectors, new controls every second or two, the dead replaced, 300 rounds a
second, nobody connected, no tick waiting in real time.

| per tick (budget 50 ms) | log off | log on |
| --- | --- | --- |
| simulation | 1.42 / 1.37 ms | 1.36 / 1.44 ms (no difference beyond noise) |
| copy | – | 0.017–0.019 ms, 99 % under 0.053 ms, worst 0.13 ms |
| memory allocated by the copy, once warm | – | 0 bytes |

Ticks left out: none in 54,000. A test runs the same match with the log on and off: same tick hashes, same packets.

## How exact

A 4-minute bot match, 30 a side, was written by the server and recorded by a client at the same time.

- **Deaths:** all 40 have a sector and a place. 32 fell in the final tick, when the losing side is destroyed. 26 of the 60
  ships lost (deaths and ejects) have no killer in the server's own books.
- **Gaps:** none in the server's export; up to 1.3 s inside a life in the player's, which has only 36 of the 62 ships.
- **Same tick, both files** (79,939 places): typically 0.25 units apart, worst 0.8. That is the rounding on the wire.
- **What the player's screen drew, same moment** (38,581 places): typically 0.8 units, 95 % under 2.8, worst 9.2.
- **Time:** `battle-export --pair <albl> <alrec>` prints what to add to a time in the recording. It fits nine of ten updates
  within -7 and +5 ms. Use its table, one line per five seconds: here the difference grew from 9.6 to 11.7 s, because the match
  clock ran ahead of the real one.

## When it goes wrong

- Last 1,000 bytes missing: the file reads up to 246.0 of 246.2 s and the export calls it `cut off`.
- Full disk (a real 1 MB disk): one console line, the match went on, 18 s were readable.
- Slow disk: whole ticks are left out and counted; the simulation never waits.

## Checks

- Solution build and all 286 tool projects: 0 warnings, 0 errors.
- New tests (19 for the log, 7 for the export): 3 out of 3 runs pass alone.
- Fast suite, run once: 21,146 passed, 4 failed. Two `P1091HudOverlapTests` and `MissileBroadcastTests.Directly_fired…` are in
  `docs/TEST_FLAKES.md` with the same signature (the missile test then passed 3/3). The fourth was my own identity test: it
  ran beside other servers that wrote into its journal file. It now runs in the serial collection like its neighbours and
  passes, alone and with them. I did not run the whole suite again after that.
- Beyond the fast suite: four packet tests (`BroadcastSnapshotTests`) fail on an untouched copy of the base too, against
  outdated expected hashes. Their actual packet hashes are the same with and without my change. Two `P694` tests also fail
  on both; two timing tests in the `Perf` tier failed here and were not compared with the base.
- Config ledger check clean, glossary links and port additions fine. `publish-guard.sh` checks commits, so it was not run; a
  search of the changed files found no home path, address or e-mail.

## What still needs a person

1. **Try it once on the real server** with a short match, then open the export in the Blender template. I had neither the
   template nor the music tools here; I checked that every old field is still there, in its old place.
2. **Docker is not installed on this machine**, so `docker compose config` was not run and the lines above are untested in a
   container. Check that about 200 MB are free in the volume, and 3 GB where you export.

## Noticed, not changed

- Two rounds that hit a pod in the same tick kill it twice on the server (`Server.Combat.cs`, `BroadcastKillShip`), so two
  kill messages go out. The log counts the first only.
- In a player's export, `ShotBursts` splits one shooter's burst when another shooter fires in between, against its own
  description. The export from a server's log does not.
- `docs/BATTLE_EXPORT.md` called an aleph's `target` the destination sector; it is the map's destination id. Corrected.
- The plan (`docs/plans/MODERN_ALLEGIANCE_PLAN.md`, P9) has replays from a player's recording only and lists no server log.

## Review (24 December)

- A second bot match, 3 minutes, 62 ships: the export has every shot, death, launch, docking and sector change with its place; the
  log and the player's recording agree as above (typically 0.25 units at the same tick). Reading the file while the match ran worked too.
- `battle2tfly.py` of the Tumblefly project reads the export and makes a song that loads. The Blender side does not exist yet.
- Merged onto `1e569928a`: builds clean, the new tests pass 3 out of 3. Still open: the real server, and Docker.
- Added in review: `ShipMining` (19) and `mining` in the export, so that a film scene can draw the mining beam. Compared with the falling ore in a
  bot match of 2 minutes.
