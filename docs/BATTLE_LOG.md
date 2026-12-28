# BATTLE_LOG — the server writes down the whole battle (SB1)

A server option, **off by default**. When it is on, the server writes one file per match with everything that flew,
fired and blew up, in every sector, twenty times a second. `tools/battle-export` turns such a file into the six files
of `docs/BATTLE_EXPORT.md`. The game itself does not change: not a byte on the wire, not a random number, not an id.

**Never commit a battle log or an export of one.**

## Turning it on

In the server's JSON file:

```json
"battleLog": { "enabled": true, "folder": "battle-logs", "maxFileMegabytes": 2048 }
```

`folder` may be left out (`battle-logs` in the working directory). Or by the environment, which wins over the file:
`ALLEGIANCE_BATTLE_LOG=1` (also `true`, `on`), `=0` (`false`, `off`), or `=<folder>`. Empty means "not set".

In Docker, set it for `docker compose`; `/server-identity` is the volume that survives a new container:

```bash
ALLEGIANCE_BATTLE_LOG=/server-identity/battles docker compose up -d server
docker compose cp server:/server-identity/battles ./battles      # fetch the files
```

The server says `[boot] battle log = on` at its start and `[battle-log] recording to …` when a match begins. The file is
`battle-<yyyyMMdd-HHmmss>-game<N>.albl`, the time in UTC. A match ends its file; so does a server that is shut down.

The log shows both sides at once, without fog. While a match runs, whoever can read the folder can see everything.

## What it does not hold

No player name, chat, address, token or lobby name: ships are numbers. A side is written as `Team 1`, `Team 2`…, because
a player can type a side's name in the lobby (`FedSrv/fsmission.cpp:1564-1600`).

## When something goes wrong

- **Slow disk:** the simulation never waits. When 64 ticks are queued, whole ticks are left out. The console says so once;
  the file says where (`TicksMissed`) and how many (head).
- **Full disk or any other write error:** the log stops, one console line, the match goes on. The file stays readable up
  to its last whole block.
- **Size limit** (`maxFileMegabytes`, 2048 by default): the file ends there, the match goes on.
- **Killed server or a cut file:** a block is closed every 40 ticks (2 s), and after 2.5 s at the latest when ticks come
  slowly. Everything up to the last whole block is readable.

## The file

Little-endian. A file head, then blocks. `src/Allegiance.Core/Recording/BattleLogFormat.cs` is shared by writer and reader.

**File head, 64 bytes:** `ALBATTLE`, version u16 (1), status u8 (0 open, 1 closed, 2 disk error, 3 size limit), pad 1,
missed ticks u32, last tick u32, pad 4, last match time f64 (ms), good length i64, zeros, CRC-32C u32 at 60. It is written
again in place after every block; if it is damaged the blocks can still be read.

**Block head, 52 bytes:** `BLK1`, kind u8 (1 map, 2 events, 3 poses), pad 3, packed length i32, raw length i32, first
tick u32, last tick u32, from f64, to f64 (ms), CRC-32C of the packed bytes u32, pad 4, CRC-32C of the head u32. The
contents follow, packed with Brotli. A reader finds any time by walking the heads.

Numbers inside a block are variable-length: seven bits a byte, low first; signed ones are zigzag. Match time is in
1/100 ms and starts at 0 with the file. Places and speeds are in 1/100 unit.

**Map** (first block): JSON with `startedUtc`, `map`, `core`, `server`, `firstTick`, `serverSeconds`, `sides`, `sectors`,
`stations`, `asteroids`, `alephs`. `firstTick` is the tick on the wire (`ServerShipUpdate.Time`).

**Poses** (40 ticks): per tick the wire tick, match time, real time since the start (ms) and time scale (1/10000), each as
the difference to the tick before. Then the runs: thing, id, side, type (hull or missile type), sector, first tick,
number of ticks. A run is one ship or missile through consecutive ticks with the same side, type and sector. Then 14
columns, each over all runs: velocity x y z, position x y z, which quaternion part is left out (0 w, 1 x, 2 y, 3 z), the
other three × 46340, throttle, hull share and shield share in 1/1000, flags (1 booster, 2 pushed off something). Each
number is the difference to what the ticks before let one expect (`BattleLogWriter.Expect`). Attitude columns are right,
up, backward, as in `docs/BATTLE_EXPORT.md`. Only ships in space have poses.

**Events:** kind u8, a bit set of the fields that follow, the time as a difference, then the fields present in this order:
serial, id, sector, side, type, other (kind and id), other's side, ending, position, velocity, forward and up (× 30000),
value, value 2 (1/1000).

| kind | what | fields worth knowing |
| --- | --- | --- |
| 1 ShipNew, 7 ShipGone | a ship exists / no longer | station or carrier in `other`; Gone: value 1 = was in space |
| 2 ShipLaunch, 3 ShipDock, 9 ShipBoard | left a base, docked, became a passenger | `other` = station or ship |
| 4 ShipHull, 5 ShipSide, 6 ShipSector | another hull, side, sector | the old one in `otherId` / `otherSide`; for 6, `velocity` holds the place it left |
| 8 ShipLost | a kill | ending 5 destroyed, 6 ejected, 4 taken away quietly; `other` = killer; the place |
| 10 ShotStart, 11 ShotEnd | a round | start: shooter, type, muzzle, velocity, value = life in s. End: 1 hit (`other` = what), 2 ran out, 4 removed |
| 12 MissileStart, 13 MissileEnd | a missile | start: value = launcher, `other` = target. End: 1 hit, 2 ran out, 3 shot down, 4 removed. Its poses carry the serial |
| 14 MineSet, 15 MineGone, 16 ProbeSet, 17 ProbeGone | placed things | launcher in `other`, value = radius |
| 18 Blast | an explosion | id = native explosion type, `other` = what blew up, value = size |
| 19 ShipMining | a miner starts on a rock or stops | `other` = the rock; nothing when it stops |
| 20 StationNew, 24 StationGone | built, destroyed | |
| 21 StationHealth, 22 StationSide, 23 StationType | only when changed | value hull, value 2 shield; 22 with ending 9 = captured by `other` |
| 25 RockNew, 26 RockOre, 27 RockGone | rocks | ore once a second when changed; Gone: 5 destroyed, 8 became the station in `other` |
| 28 AlephNew, 29 AlephGone | alephs | |
| 40 TicksMissed | ticks left out before this one | id = how many |
| 41 MatchEnd | the match is over | side = winner |

Things have the numbers 1 ship, 2 station, 3 rock, 4 aleph, 5 probe, 6 mine, 7 missile.

Three details. A round's hit is timed where its path meets the target, which can be up to one tick (50 ms) after the tick
that counted it. When several rounds kill one pod in the same tick, only the first counts here. The tick that ends the match
has events but no poses: the server clears the match in the middle of it.

## How it works

`src/Allegiance.Server/BattleRecorder.cs` copies plain values into reused frames after the tick
(`Server.BattleLog.cs`, `RecordBattles`); a few moments known only inside the tick come through one null-tested hook
(`IBattleObserver`: a model added or removed, a contact). `BattleLogWriter` compares, packs and writes on its own thread.
`BattleLogReader` reads. Measurements: `docs/reports/BATTLE_LOG_SB1.md`; proof tool: `tools/sb1-battle-log-proof`.
