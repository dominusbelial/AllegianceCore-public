# MP1 — mines and probes now tell the client when they were made

## What a player sees

A mine field or a probe you meet **later** than it was laid now shows its real
age instead of looking brand new (or absurdly old): the radar contact's
lifetime fill bar starts part-used, and it empties when the object really
expires. Before this, every send stamped the server's tick counter into the
field the client reads as a time, so the same field showed a different age to
the player who laid it, to a teammate, and to an enemy who found it a minute
later. Freshly laid objects look the same as before. Nothing on screen moves
or changes shape; positions, ids, strengths and the message layout are
unchanged.

## What was wrong

The wire field `time0` of `DataMineExport` / `DataProbeExport` is _when the
object was created_, in server simulation milliseconds:

- native writes `pdme->time0 = m_time0` — `src/Igc/mineigc.cpp:167`, `probeigc.cpp:542`;
- the receiver converts it back — `m_time0 = ...ClientTimeFromServerTime(dataMineBase->time0)` — `mineigc.cpp:44`, `probeigc.cpp:51`;
- `m_time0` is the layout/deploy instant and is also what expiry uses (`m_timeExpire = m_time0 + lifespan`, `mineigc.cpp:113`, `probeigc.cpp:133`).

Every sender in the port passed `(uint)TickIndex` instead — the tick it was
sending on — so the value changed with every audience and with every send:
`Server.Combat.cs:714` (mine creation), `:871`/`:894` (probe creation),
`Server.FireAudience.cs:294` (first-sight probe export),
`Server.Broadcast.cs:2153` (cross-side mine discovery), `:2365`
(`ProbeDiscoveryPacket`), `Server.Lobby.cs:6082` (join export).

## The fix

One clock, already present, now used everywhere. `Mine.DeployTime` /
`Probe.DeployTime` are `m_time0` (`Sim/Mine.cs:104`, `Sim/Probe.cs:72`; the
dispenser path sets the native `GetLastUpdate() + 3` delay for mines,
`Ship.Equipment.cs:160` = `FedSrv.CPP:5725`, and `LastUpdate` for probes,
`Ship.Equipment.cs:181` = `FedSrv.CPP:5746`). No second clock was added.

- `Mine.CreationTimeMilliseconds` (`Sim/Mine.cs:147-159`) and
  `Probe.CreationTimeMilliseconds` (`Sim/Probe.cs:114-127`) turn `DeployTime`
  into server ms through the mission's `IIgcSite.ServerTimeFromClientTime`
  (the same shape as `Sim/Treasure.cs:49`) and through `IgcTime.ToMilliseconds`
  (native Time rounding, `zlib/ztime.h:144-159`).
- `ExportMine.FromMine` (`Wire/ExportMine.cs:81`) and `ExportProbe.FromProbe`
  (`Wire/ExportProbe.cs:138`) lost their `timeCreate` parameter and read the
  model: every sender — creation, cross-side discovery, first sight, join —
  now carries the same creation instant automatically.
- `createNow` is now **false**. Native sets `m_bCreateNow` only for the SQL
  map-instance load (`SetCreateNow`, `FedSrv.CPP:10001`, `:10072-10073`), which
  this port has no path for; a live-laid mine/probe has `m_bCreateNow == false`
  (`mineigc.cpp:23`, `probeigc.cpp:26`) and the live deploy paths never set it
  (`FedSrv.CPP:5725-5749`, `:5749-5771`). With `createNow` true the client
  ignored `time0` and stamped its own reception time, which is exactly the
  wrong age for a late joiner.
- Comments that said "uint Time = the server tick, this project's uint-Time
  convention" for mine/probe were corrected (`ExportMine.cs:57`,
  `ExportProbe.cs:110`, `Server.Combat.cs:712` region, `Server.Broadcast.cs:2363`).

`SkirmishObservationSampler.cs` and the P1099 observation oracle were switched
to the same factories (they passed `DeployTime * 1000`, which the factory now
does itself).

No wire layout change; the Rust server is untouched.

## What the client uses the time for today

- Radar/Nav contact lifetime fill: `Game1.RadarRoster.cs:585` (probes) and
  `:629` (mines) call `HudWireValues.ProbeMineTimeFraction(Time0ClientSeconds,
  lifespan, now)` — the native `GetTimeFraction`
  (`probeigc.h:271-279`, `mineigc.h:183-191`). This is the visible change.
- The declaration/strength fraction and the strength-wears-down decal count are
  separate (`MineEntity.Strength`, `MINE_STRENGTH`), untouched.
- Teleport-probe ripcord readiness reads `probe.Time0ServerSeconds`
  (`Flight/AutopilotRipcord.cs:283`, native `probeigc.h:248-254`).
- The training hunt checks a mine's arming with `Time0ServerSeconds + 1 s`
  (`Game1.TrainingProof.Hunt.cs:133`).
- Client-side conversion: `State/ClientWorld.cs:3897-3899` (mine) and
  `:3846-3848` (probe), plus the first-PING rebase at `:2290-2294`.

## Tests

New (both pass 3× alone):
- `tests/Allegiance.Core.Tests/MineProbeCreationTimeTests.cs` — a new mine and
  probe export their creation time in ms (1234500 for 1234.5 s), `createNow`
  false; the same instant is still exported 60 s later, and the age read from
  the wire is 60 s ±0.2 s.
- `tests/Allegiance.ClientCore.Tests/MineProbeCreationTimeClientTests.cs` — an
  export laid 60 s ago gives an age of 60 s ±0.2 s on the client, and an export
  that arrives before the first PING is rebound to the session epoch.

Updated to the correct behaviour (they asserted `createNow == true`):
`MineBroadcastTests`, `ProbeBroadcastTests`, `MineCrossSideVisibilityLiveTests`
(the last one now also proves a later discoverer gets the creator's instant).
All three pass 3× alone.

Recorded-bytes tests the brief named — **none fail, so no values were taken**:
`P1168bReturnPinTests`, `P1189ModeOffPinTests`, `MA042*` (86 tests in
Core.Tests) and `MA039BRecordedLayoutTests` (3 in ClientCore.Tests).

## What I did not check

- A real late join over the lobby (a third peer connecting 60 s after the lay)
  was not exercised end to end — the value is derived from the model in every
  sender, and the discovery-path live test covers the "met it later" case.
- No full-solution build, fast suite, AOT publish or bot match (the brief's
  limits). Built: Core, Server, SinglePlayer, Core.Tests, ClientCore.Tests —
  0 warnings, 0 errors.
- Both HUD styles were not screenshotted; the change is in the shared model and
  the fill calculation is style-independent.

## Other finds (one line each)

- `ProjectileInstance.cs:86` and `Server.Combat.cs:56,366` still stamp
  `(uint)TickIndex` into a `Time` field (projectiles/missiles) — the same class
  of bug, outside this brief.
- `HudWireValues.ProbeMineTimeFraction`'s parameter is named
  `timeNowServerSeconds` but callers pass the client clock
  (`FlightRenderSnapshot.cs:126` `SimSeconds = ClientSimulationTimeSeconds`);
  the pair used is consistent, only the name is loose.
