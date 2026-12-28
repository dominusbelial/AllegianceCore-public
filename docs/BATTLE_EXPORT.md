# BATTLE_EXPORT — a recorded match as data for Blender and for the music

TR4A (ships and places) and TR4B (shots, missiles, explosions and the battle's events). `tools/battle-export` plays a
match recording with no window and no graphics and writes six files:

    battle-export <file.alrec | file.albl> <out folder> [--from s] [--to s] [--sector id] [--rate 30]

    battle.json             the places of the match: sectors, stations, asteroids, alephs, sides, rate and times
    ships.ndjson.gz         one line per ship and life: its hull, its model, and a pose at the fixed rate
    shots.ndjson.gz         one line per shot: where it started, how it flew, where it ended
    missiles.ndjson.gz      one line per missile: its launcher, target, type, samples and its end
    explosions.ndjson.gz    one line per blast: when, where, how big, and what blew up
    events.json             the battle's events, merged and sorted, with a loudness and a per-second count

**Never commit a recording or an export of it.** A recording holds what real players did; an export repeats their
positions. Ship names in the data are `ship <id>` and nothing else.

**Two sources, the same six files.** A player's recording (`.alrec`) shows what that player's client received. A
server's battle log (`.albl`, `docs/BATTLE_LOG.md`) holds the whole battle. `source` in `battle.json` says which one was
used: `player recording` or `server log`. This page describes the export of a player's recording; what is different with
a server's log is in ["From a server's battle log"](#from-a-servers-battle-log-sb1) below.

## How the export is made

1. `MatchReplay` checks the whole file and plays it into an offline `ConnectionSession`, block by block:
   `MatchReplay.AdvanceTo(session, microseconds)` — `src/Allegiance.ClientCore/Replay/MatchReplay.cs:117-130`, which also
   sets the world's clock to the recording's position (`:129`).
2. The core the match names is loaded through `World.MissionCoreResolver` (the artwork path,
   `src/Allegiance.ClientCore/State/ClientWorld.MissionEntry.cs:11-12`, applied on `JOINED_MISSION` at `:33-106`).
3. At each frame the tool asks `ClientWorld.TryGetRenderPose` for every ship.

## The pose: the smooth one the client draws

`TryGetRenderPose` (`src/Allegiance.ClientCore/State/ClientWorld.cs:1337-1350`) is the world's render seam: it runs the
per-ship **dead-reckoner**, which replays the real flight model forward from the last server pose with that pilot's
controls (`Flight/ShipDeadReckoner.cs:237-290`, native `Igc/shipIGC.cpp:3244-3297` via `CalculateShip`). Extrapolation
is capped at 1.5 s, native's own acceptance window for a ship update (`ShipDeadReckoner.cs:68`,
`Igc/shipIGC.cpp:3113-3115`).

The client itself draws through it in the same way:

- desktop flight view: the per-frame pose gather calls `RemoteShipDrawPose` for each ship it draws
  (`src/Allegiance.ClientCore.Game/Game1.FlightInput.cs:2798-2816`, `:2987-2997`), which ends in
  `world.TryGetRenderPose(...)` (`:3021`);
- Browser flight view: `src/Allegiance.ClientCore.Game.Browser/Game1.Flight.cs:745`.

The hull statistics the reckoner needs come from the recording's own core, times the ship's side global attributes —
the client's rule (`Game1.Prediction.cs:380-395`, `ShipDeadReckoner.cs:100-115`). The afterburner is treated as absent
for ships whose parts the client never sees, exactly as the client does.

Playback has no own-ship simulation, so the local ship is dead-reckoned from its updates like every other ship; that is
what the rewatch does (`src/Allegiance.ClientCore.Game/Game1.Rewatch.cs:194`).

**Gaps are real.** A ship is sampled only when it is (a) drawable in its sector — `ShipEntity.CanDrawInSector`, the
render gate (`src/Allegiance.ClientCore/State/ShipEntity.cs:110-113`) — and (b) posed within the last 1.5 s of match
time. A ship the recording's player could not see therefore has no sample: the time it is missing appears in that
life's `gaps` and in the holes between `samples` times. Nothing is interpolated across a gap.

## Axes, handedness and units

All positions are world units (metres) as the simulation holds them; time is milliseconds into the match, except the
`times` of `battle.json` and the `times` of `events.json`, which are seconds.

A ship's attitude is the sim `Orientation`, a 3×3 whose **rows** are right, up, backward (`−forward`)
(`src/Allegiance.Core/Sim/Orientation.cs:39-42`, `:59-69`). The sim builds it from forward and up with
`right = forward × up` (`:135-139`), so as a ship frame (forward, up, right) it is **left-handed** (class doc `:16-27`);
read as (right, up, backward) the very same three directions are a **right-handed** basis, because
`right × up = backward = −forward`. That is the frame the export writes. The drawn matrix puts exactly those rows in
place (`src/Allegiance.ClientCore.Game/Rendering/PoseConverter.cs:25-35`), and the ship model is swung 180° about Y so
its nose, authored on model +Z, lies on **−Z** (`Rendering/NativeShipResolver.cs:35-41`,
`Rendering/NativeShipRenderer.cs:59-61`).

The export writes that attitude as a **quaternion `[w,x,y,z]` in the ordinary (right-handed) rotation sense**, built
from the same basis: its columns are right, up, backward, so its determinant is +1. Applying it to the model's local
axes therefore gives

    local +X  ->  ship's right
    local +Y  ->  ship's up
    local -Z  ->  ship's forward (the nose)

and **X × Y = Z** for the three images of the local axes, which a test checks
(`tests/Allegiance.ClientCore.Tests/TR4ABattleExportTests.cs`). In Blender that is the usual convention (nose along −Z,
up +Y); import the model unrotated and apply the quaternion.

The game's own convention, in one sentence: it computes `right = forward × up`, so its (forward, up, right) ship frame
is left-handed, while the export's (right, up, backward) triple describes the same attitude as a right-handed basis —
only the labels differ.

Stations, asteroids and alephs use the same quaternion convention, built from their `Forward`/`Up` pair, and their
quaternions are rounded to 4 decimals (R4), as a ship's are: 2 decimals is up to about half a degree out and not unit
length.

## battle.json

Top level:

| field | unit | meaning |
| --- | --- | --- |
| `format`, `version` | — | `"allegiance-battle-export"`, `1` |
| `map`, `madeByVersion` | — | what the recording's own header says, verbatim |
| `source` | — | `player recording` or `server log` (SB1) |
| `rate` | samples/s | the fixed rate used (default 30) |
| `times.from`, `times.to` | s | the window exported |
| `times.duration` | s | the whole recording |
| `axes` | — | the words above, in the file, so an importer need not read this page |
| `shipSampleFields` | — | the 15 names, in order, of one sample in `ships.ndjson.gz` |
| `sides[]` | — | `id`, `race` (civilisation id), `raceName`, `colour` (r,g,b 0..1) from `SIDE_ROSTER(211)` (`src/Allegiance.Core/Wire/SideRoster.cs:53-58`); empty when the recording holds none |
| `sectors[]` | — | the map as the client knew it at the end of the window |

`sectors[]` entries: `id`, `name` (from `OT_cluster`, `src/Allegiance.Core/Data/DataClusterIGC.cs:31-47`), then:

- `stations[]`: `id`, `side`, `model` (the station type's `ModelName`), `position` `[x,y,z]`,
  `orientation` `[w,x,y,z]`, `radius` (the station type's `Radius`). Geometry from `OT_station`
  (`Data/DataStationIGC.cs:21-32`), model and radius from the core's station type (`Data/DataStationTypeIGC.cs:21-40`).
- `asteroids[]`: `id`, `model` (`OT_asteroid`'s `ModelName`), `position`, `orientation`, `spin`, `radius`.
  `spin.axis` is the unit axis, `spin.rate` the radians a second (from the record's `Rotation` quad) and `spin.atMs`
  the moment in the match when `orientation` was true; the attitude at time T is `orientation` turned about
  `spin.axis` by `rate × (T − atMs)`. The client does exactly that: `Angle = rate × elapsed`
  (`src/Allegiance.ClientCore.Game/Rendering/AsteroidSpin.cs:26-37`, used at `Game.Browser/BrowserRockSpins.cs:19,31-34`),
  with elapsed from `ClientWorld.AsteroidSpinSeconds` (`State/ClientWorld.RockSpin.cs:55-60`).
- `alephs[]`: `id`, `target` (the map's own destination id, usually the aleph at the other end), `position`, `radius`
  (`src/Allegiance.Core/Data/DataWarpIGC.cs:22-33`).

## ships.ndjson.gz

One JSON object per line, sorted by ship id and life. It is a real gzip (a fixed header, so the same recording gives the
same bytes). Fields:

| field | unit | meaning |
| --- | --- | --- |
| `id` | — | ship id on the wire |
| `name` | — | `"ship <id>"` — never a player's name |
| `life` | — | 0 for the ship's first life, then 1, 2… A new life (or another hull) starts a new line |
| `side` | — | side id |
| `hull` | — | hull id (`OT_hullType`) |
| `hullName`, `model` | — | the hull record's `Name` and `ModelName` — the model the client draws: it looks the mesh up by this stem, also for a replacement model (`Game.Browser/Game1.Flight.cs:762-767`, `Rendering/NativeShipRenderer.Looks.cs:104`) |
| `scale` | world units | the hull's `Length`: the client draws the mesh at `mesh.ScaleForLength(hull.Length)`, i.e. native's `m_scale = (0.5·Length)/m_radiusMesh` (`Rendering/NativeShipResolver.cs:25-33`, native `thinggeo.cpp:1185-1187`, `shipIGC.cpp:1419`) |
| `startMs`, `endMs` | ms | the life's first and last moment in the export window |
| `ended` | — | `destroyed`, `docked`, `left view`, `hull change` or `end` (still alive when the window closed) |
| `gaps` | ms | `[[fromMs,toMs],…]` — moments inside the life with no sample, because the player could not see the ship |
| `samples` | — | arrays in `shipSampleFields` order |

One sample is a 15-number array:

    [timeMs, sector, x, y, z, qw, qx, qy, qz, vx, vy, vz, throttle, booster, hullShare]

- `timeMs` — milliseconds into the match; strictly increasing within a line (the fixed rate).
- `sector` — the sector the pose belongs to.
- `x, y, z` — the drawn position, world units.
- `qw, qx, qy, qz` — the drawn attitude, as above.
- `vx, vy, vz` — the velocity that belongs to that pose: the reckoner's own (`TryGetRenderVelocity`,
  `ClientWorld.cs:1354-1360`), so it matches the integrated position rather than the last message.
- `throttle` — −1 (full reverse) … +1, from the last `ServerShipUpdate`'s controls
  (`src/Allegiance.Core/Sim/ControlData.cs:6-17`, native `igc.h:1662-1671`).
- `booster` — 1 when the afterburner button bit is set in `stateM` (`ShipControlState.AfterburnerButton` = 1024,
  `src/Allegiance.Core/Sim/ShipControlState.cs:24`, native `igc.h:803-835`), else 0.
- `hullShare` — hull hit points left, 0..1, from the update's hull fraction byte
  (`src/Allegiance.Core/Wire/ServerShipUpdate.cs:75-76`).

Positions, velocities and quaternions are rounded to 2–4 decimals so that two runs give identical bytes (positions and
velocities are R2, controls R3, quaternions R4).

## shots.ndjson.gz (TR4B)

One JSON object per line, in the order the recording delivered the rounds. A shot flies straight — native projectiles
move linearly in a vacuum over a short life (`State/ProjectileEntity.cs:63-67`) — so a round is **one line, never a
sample**: its muzzle, its velocity and its life are enough to place it at any moment.

| field | unit | meaning |
| --- | --- | --- |
| `startMs` | ms | the moment the recording delivered the round (the first moment the client could draw it) |
| `sector` | — | the shooter's sector, or the recording's own ship's sector when the shooter is not placed |
| `shooter`, `shooterKind` | — | the launching object's id (`ProjectileInstance.LauncherId`) and `ship` or `probe` |
| `side` | — | the shooter's side (the recording player's side when the launcher is unknown) |
| `type` | — | the projectile type id (`OT_projectileType`) |
| `model`, `texture` | — | the type's `ModelName` and `TextureName` from the recording's core |
| `colour` | r,g,b 0..1 | the colour the client draws the bolt with: `ProjectileStyle.For` (`src/Allegiance.Core/Visual/ProjectileStyle.cs:56-70`), the type's own colour when it is not black, else the amber tracer |
| `width` | world units | the bolt's cross-section the client uses (the type's `Width`, else 0.35) |
| `position` | world units | the muzzle |
| `velocity` | units/s | the inherited launch velocity |
| `life` | s | the type's lifespan (the round is gone after this) |
| `ended` | — | `ran out`, `hit`, or `flying` (the window closed first) |
| `endMs` | ms | when it ended: `startMs + life × 1000`, or the instant of the hit |
| `endPosition` | world units | `position + velocity × life` for `ran out`, the impact point for `hit` |
| `flyingAtFrom` | — | `true` only on a round already in the air when `--from` opened (it was fired before the window) |

A station never fires a round: the wire's launcher is a ship or a probe (`ProjectileInstance.LauncherType`), which is
why `shooterKind` has those two values and no third.

**A round shorter than one playback step is not lost.** Rounds are taken from the message
(`FM_CS_PROJECTILE_INSTANCE(12)`, also inside `GUNFIRE_BATCH`), not from a frame sample, so a 10 ms round that starts
and ends between two 1/30 s frames is one line like any other; a test exports one.

**A hit is a best guess.** The wire carries no round id: `PROJECTILE_HULL_HIT(213)` names the shooter
(`SourceId`, `src/Allegiance.Core/Wire/ProjectileHullHit.cs:97`) and the impact point, so a hit is paired with the
shooter's open round nearest the impact point (within 250 world units, inside the round's flight time). A round with no
such hit ends `ran out`. Nothing is invented: an unpaired hit leaves the round as `ran out`.

## missiles.ndjson.gz (TR4B)

One JSON object per line, sorted by missile id. Missiles carry a real object id on the wire, so a missile is one entry
with samples: `FM_CS_FIRE_MISSILE(70)` creates it and `FM_S_MISSILE_UPDATE(205)` refreshes its position every sim tick
(`State/MissileEntity.cs:5-30`).

| field | unit | meaning |
| --- | --- | --- |
| `id` | — | the missile's object id |
| `launcher` | — | the launching ship id, or `-1` for a missile first seen in flight |
| `target`, `targetType` | — | the target's object id and `IgcObjectType`, or `-1` |
| `side` | — | the launcher's side, or `-1` when it is unknown |
| `type` | — | the missile's expendable type id (`OT_missileType`) |
| `model` | — | the type's `ModelName` from the recording's core |
| `sector` | — | the sector the launcher fired in (`FireMissile.ClusterId`) |
| `startMs` | ms | the moment the recording delivered the launch |
| `endMs` | ms | when it ended; `-1` while `flying` |
| `ended` | — | `hit` (a blast at its end point: the client's own rule, `ClientWorld.cs:4208-4213`), `expired` (destroyed with no blast), or `flying` (the window closed first) |
| `start`, `end` | world units | the launch point and the point it ended at |
| `samples` | — | arrays `[timeMs, sector, x, y, z, fx, fy, fz]` at the fixed rate — the position the client draws (`MissileEntity.Position`) and the heading it draws it with (`Forward`, unit) |

A missile that was already flying at `--from` (or whose `FIRE_MISSILE` the recording does not hold) is taken from the
per-tick update stream: its `launcher` and `target` are then `-1`, its `startMs` is the first update in the window.

## explosions.ndjson.gz (TR4B)

One JSON object per line, sorted by time. One line per `EXPLOSION_EVENT(207)` the client accepted; the seven native
categories and their sizes are the client's own preset table (`State/ExplosionPreset.cs:94-113`, native
`trekigc.cpp:95-177`).

| field | unit | meaning |
| --- | --- | --- |
| `timeMs` | ms | the moment the recording delivered the blast |
| `sector` | — | the blast's sector |
| `position` | world units | the blast centre |
| `size` | world units | the preset's fireball radius (`RadiusExplosion`) |
| `shockRadius` | world units | the preset's peak shock-wave radius, 0 when the category has none |
| `kind` | — | the preset's category: `mine`, `missile`, `small ship`, `big ship`, `small station`, `large station`, `asteroid` |
| `blewUp`, `id` | — | what the client can name, and its id or `-1`: `ship` (the blast the client claimed for a ship, `State/ClientWorld.ShockRing.cs:44-57`), `station`, `missile`, `mine`, `projectile` (a round's impact), `asteroid`, `unknown` (an aleph bomb, or a removal the client cannot place) |
| `type` | — | the category's number (`Allegiance.Core.Sim.ExplosionType`) |

A ship's death appears **once**: the client claims one blast for one `KILL_SHIP` (`_endedShip`), so `blewUp: "ship"`
with that ship's id is one line per removal the player saw. A claimed blast covers a death and an in-space eject alike —
the eject's ship flies on as a lifepod, which is why `events.json` takes its deaths from `KILL_SHIP` instead.

## events.json (TR4B)

The battle as a list for a composer, plus a per-second tally. Times are seconds in `times`, milliseconds in the events,
as everywhere else.

- `format`, `version`, `rate` — as in `battle.json`.
- `times` — `from`, `to` (seconds): the window exported.
- `strength` — one line per kind saying how that kind's 0..1 loudness is computed, in the file itself:
  `shot` is `min(1, rounds in the burst / 15)`; `missileLaunch` 0.35, `missileHit` 0.6, `shipDestroyed` 0.7,
  `stationDestroyed` 1.0, `stationCaptured` 0.5, `sectorChange` 0.3, `launch` 0.35, `dock` 0.25 — fixed numbers, a
  hand-set scale, not a measurement.
- `events[]` — sorted by `timeMs` (stable, so ties keep the recording's order). Each is
  `{timeMs, sector, kind, strength, position, side, id}` with `position` in world units and `side` the side the event
  belongs to (the shooter's, the victim's, the station's new owner, or the recording player's own).
  Kinds and their `id`: `shot` (the shooter), `missile launch`/`missile hit` (the missile), `ship destroyed` (the
  victim), `station destroyed` (the station), `station captured` (the station), `sector change` (the ship),
  `launch` (the ship), `dock` (the station).
- A `shot` event is a **burst**: one shooter's rounds with less than 0.25 s between them are one event, with
  `lengthMs` (from the first round to the last) and `count` (the rounds in it).
- `perSecond[]` — one row per second of the window: `second`, `counts` (how many of each kind began in that second,
  keys `shot`, `missile_launch`, `missile_hit`, `ship_destroyed`, `station_destroyed`, `station_captured`,
  `sector_change`, `launch`, `dock`) and `shipsInSector` (`[{sector, ships}]`, the distinct ships the `ships.ndjson.gz`
  samples place in that sector that second — so the composer sees the loud and the quiet parts, and how many hulls
  stood there).

- `ship destroyed` comes from `KILL_SHIP(105)` with `bDeathCredit` set — the client's own reading of a true death
  versus an in-space eject (`ClientWorld.Apply(KillShip)`, `ClientWorld.cs:5222-5236`). `KILL_SHIP` is a whole-mission
  broadcast, so a death the recording player could not see is in `events.json` with `sector: -1` and a zero position:
  the music hears it, the trailer has no place for it.
- `sector change` (`SET_CLUSTER(7)`), `launch` (`RELAUNCH_SHIP(192)`) and `dock` (`DOCKED(61)`) reach only the peer
  they concern, so in a recording they are the **recording player's own** moves.

## From a server's battle log (SB1)

`battle-export match.albl out` writes the same files with the same old fields in the same order, so a reader of a
player's export reads these too. New facts are in new fields after the old ones.

**No gaps.** The log has every ship at every tick (20 a second), so `gaps` is empty unless ticks were left out. A frame
between two ticks lies on the straight line between the two known places, the attitude on the shortest turn between them;
over left-out ticks a curve with the known speed at both ends. Nothing is guessed forward. A jump stays a jump: when the
sector, the hull or the life changes, or the way between two ticks does not fit the ship's speed (a push off a rock, a
ripcord), the ship stands at the last tick's place until the next one. The last frames of a life lead to the place of the
death.

**Exact instead of guessed.** Every shot says what it hit, every death has its place and, where there was one, its killer,
in every sector. `sector change`, `launch` and `dock` are there for every ship, not only the recording player.

| where | new field | meaning |
| --- | --- | --- |
| `battle.json` | `core`, `startedUtc` | core file name; start of the match, UTC |
| | `log` | `status`: `whole`, `cut off`, `ended by a disk error`, `ended at its size limit`; `ticksMissed` in the window |
| | `clock[]` | every 10 s: match time `timeMs`, real time `wallMs`, the wire's `tick` |
| | `timeScale[]` | `[ms, scale]` at each change (1 = normal speed) |
| | `matchEnd` | `timeMs`, `winner` (side or -1), when the end is in the file |
| | `mines[]`, `probes[]` | id, side, type, place, `setBy`, `startMs`, `endMs`, `ended` |
| `sides[]` | `name` | `Team 1`…, never a typed name |
| `sectors[]` | `removedStations[]`, `removedAsteroids[]` | those gone by the window's end; `stations[]` and `asteroids[]` hold the rest, as before |
| stations | `builtMs`, `endMs`, `ended`, `by` | when built in the match; when and how it went, and by whom |
| | `health[]`, `owners[]` | `[ms, hull, shield]` and `[ms, side, ship]` at each change |
| asteroids | `endMs`, `ended`, `station`, `ore` | when and how it went, the station it became, `[ms, share]` of ore |
| alephs | `targetSector` | the sector at the other end |
| `ships` | `shield` | `[ms, share]` at each change |
| | `mining` | `[from ms, to ms, asteroid]` for each time the ship mined; the game draws the mining beam then |
| | `ejected`, `endSector`, `endPosition`, `killedBy` | how the life ended; `killedBy` is `{kind, id, side}` |
| `shots` | `hit` | `{kind, id, side}` of what it hit |
| `missiles` | `flyingAtFrom`, `hit`, `shotDown` | as for shots; `shotDown` when it was shot |
| `explosions` | `aleph`, `velocity`, `radius` | the aleph that was bombed; the speed of what blew up; the size the server gave. `blewUp` can also be `probe` |
| `events.json` | `ship`, `fromSector`, `by` | the docking ship, the sector it came from, the killer |
| | `ejects[]` | a ship lost whose pilot flew on in a pod; `ship destroyed` holds only real deaths, as before |

When a match ends, the server destroys the losing side's ships in the last tick. They are in the export, many of them
without a killer, all at the same moment.

**Time and size.** The samples go through a temporary file (`samples.tmp`) in the output folder. For 45 minutes with 400
ships it grows to about 1.7 GB or more and is removed at the end. Measured numbers: `docs/reports/BATTLE_LOG_SB1.md`.

**A recording and a log of the same match.** `battle-export --pair match.albl match.alrec` prints what to add to a time in
the recording to get the time in the log, for every five seconds, and how well the two agree. Every ship update carries
the server's tick, and the log knows the match time of each tick, so nothing is matched by eye. Use the table, not one
number: the match clock and the real clock run apart when the server hurries or lags.

## Version

`version` stays **1**. A reader of version 1 breaks on none of this: `battle.json` only gains nothing it must parse
(it loses nothing either), the four new files are new names, and `ships.ndjson.gz` keeps its 15-number samples. Two
things did change in place, both text or precision, not meaning: `axes.handedness` now says `right-handed` (the
numbers always were a right-handed rotation), and a station's, rock's or aleph's quaternion is now written at R4
instead of R2, so it is a unit rotation to within a rounding step instead of up to half a degree out. A reader of
version 1 that trusted the old word `left-handed` was reading a mislabel, not data.

## What the export does not contain

- **Shots outside the recording player's view.** The server relays `PROJECTILE_INSTANCE` only to the peers in the
  shooter's sector (`src/Allegiance.Server/Server.Combat.cs:69`), so the tail of the fight in another sector, and every
  sector the player was never in, has no shots, no hull hits and no missiles at all. A trailer therefore shows the
  firefights the player's camera was in, not the whole battle's fire.
- **The other side's missiles and blasts**, for the same reason: they are relayed per sector, and `EXPLOSION_EVENT` is
  not sent for a sector the player is not in.
- **Which round hit what.** No wire message carries a round id, so `ended: "hit"` is a pairing by shooter, time and
  impact point (above), not a fact.
- **Where a death outside the view happened.** `KILL_SHIP` is mission-wide but the pose is not; such an event has no
  sector and no position.
- **A missile's launcher** when the launch message is not in the recording (it was fired before the window).
- **Chat, player names, addresses, kills/credits and the shop.** Nothing personal leaves the recording; the export
  reads ids, geometry, hulls, sides, projectile and missile types.

## Limits of what is checked

- The exported pose is the dead-reckoner's, not the own-ship predictor's: a rewatch has no own-ship simulation.
- Ships in a sector the player was not in at the time have a gap, even if their last known pose is still held: the
  freshness window is what decides, not the sector.
- The rock attitude's start is not carried, so a trailer must spin rocks from the recording's start (see above).
- A round's `startMs` is the recording's delivery instant, not its server tick: in playback the world's clock is the
  match time, so the tick-to-clock estimate a live connection keeps (`ClientWorld.EffectAge`) is meaningless here. The
  muzzle is still the server's creation pose, so the two differ by one server tick of travel at most.
