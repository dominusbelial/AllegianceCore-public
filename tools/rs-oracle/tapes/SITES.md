# RS-H03 — time and random sample inventory (`sites.csv` is the data)

Every RNG draw, clock read, GUID and time-scale sample **reachable from the server
process** — `src/Allegiance.Server` plus the Core sim/model/mapgen code the server
runs — one row each, with the stream it belongs to, its operation and bounds, how it
is seeded, and its disposition. `sites.csv` is the machine-readable twin of the table
below. `site_code` in the CSV is the numeric `site` field the tape writes
(`../journal/README.md`, `RngDraw` 0x0101 / `TimeSample` 0x0100); `site_id` is the
row number of this inventory (the row that names the `file:line`, operation, bounds
and seeding for that code).

## How the list is derived (the counts must match)

Three greps from the repository root, deduplicated by `file:line`; comment-only
lines are dropped. The union is exactly the row set of `sites.csv`. Command D is
the plain-receiver check: it must be **empty**, because a draw through the plain
`System.Random` API on a receiver the recorder wraps (`_rand`, a `Random stream`)
would be recorded at the `Unrouted` catch-all instead of a named site.

```sh
grep -rn --include=*.cs -E 'new Random\(|Random\.Shared|DateTime\.UtcNow|DateTimeOffset\.UtcNow|Stopwatch\.(GetTimestamp|StartNew)|Environment\.TickCount(64)?|Guid\.NewGuid|RandomNumberGenerator' src/Allegiance.Server src/Allegiance.Core | grep -v '/Determinism/'
grep -rn --include=*.cs -E '\.(Next|NextDouble|NextSingle|NextBytes|NextInt64)\(' src/Allegiance.Core/Model/Mission.Treasure.cs src/Allegiance.Core/Sim/Weapon.cs src/Allegiance.Core/Sim/Ship.cs src/Allegiance.Core/Sim/Station.cs src/Allegiance.Core/Collision/Separate.cs src/Allegiance.Core/MapGen/MapRandom.cs src/Allegiance.Core/MapGen/MissionMapGenerator.cs src/Allegiance.Core/MapGen/MapGenContext.cs src/Allegiance.Core/Model/Mission.cs src/Allegiance.Core/Model/AlephExit.cs src/Allegiance.Server/Server.Lifecycle.cs src/Allegiance.Server/MapRotationConfig.cs
grep -rn --include=*.cs -E 'TapeClock\.|TapeSites\.|Rng\.(Next|NextDouble|NextSingle|NextGuid|NextBytes)' src/Allegiance.Server src/Allegiance.Core | grep -v '/Determinism/'
grep -rn --include=*.cs -E '(\b_rand|\bstream)\.(Next|NextDouble|NextSingle|NextBytes|NextInt64)\(' src/Allegiance.Server src/Allegiance.Core | grep -v '/Determinism/'
```

| Command | Rows | What it finds |
|---|---:|---|
| A (source patterns) | 160 | RNG construction, ambient `Random.Shared`, UTC/monotonic reads, GUIDs, CSPRNGs |
| B (draw calls on taped generators) | 53 | `Next`/`NextDouble`/`NextSingle`/`NextBytes` in sim, treasure, weapon, station, collision, mapgen, server streams |
| C (seam emissions) | 53 | every `TapeClock`/`Rng`/`TapeSites` call outside the seam itself |
| D (plain draws on a taped receiver) | 0 | must be **0**: a `_rand`/`stream` `System.Random` draw left unrouted |
| duplicates removed (same `file:line` in two commands) | 34 | |
| **Union** | **232** | **over 52 files — 90 taped, 134 diagnostic, 8 security** |

`sites.csv` has exactly this many rows (header excluded): 160 + 53 + 53 + 0 - 34 = 232.
Line numbers are the tree
after the RS-H03 changes; re-running `python3 tools/rs-oracle/tapes/gen_sites.py`
regenerates both files.

## Dispositions

| Disposition | Meaning |
|---|---|
| `taped` | Sim-affecting: the value changes a decision or a byte downstream, so the site reads through `Allegiance.Core.Determinism` and the value is written as a typed record. |
| `diagnostic` | Logging/metrics/telemetry only: printed, counted or stored in a telemetry row; it cannot change a simulation decision or a wire byte. The `why` column in `sites.csv` says why per site. |
| `security` | Real OS entropy (CSPRNG bytes, an authenticating GUID, an auth expiry clock). Plan §4 keeps it with the OS; the seed's effects are taped where they matter. |

## Streams (`RngDraw.stream`)

A stream is one **generator**: the id follows the `Random` instance, because the
draw *order* is what a replay reproduces. The subsystem is the site id, so
weapon-spread, treasure and chatter draws that share the mission generator keep one
ordinal sequence (native seeds one `rand()` per mission — `zlib/zmath.h:114-129`,
`FedSrv/FedSrv.CPP:10245`).

| Stream | Logical stream | Generator and seeding | Site codes |
|---:|---|---|---|
| 1 | mission | `Server._rand` = `new Random(benchmarkSeed)` else `new Random()`; each mission's `Random` (native process `rand()`) | 1–17, 35–41 |
| 2 | warp | `ServerHost.WarpExitRandom` = `new Random(benchmarkSeed ^ 0x57415250)` (aleph exit, `FedSrv/fsship.cpp:96-132`) | 18 |
| 3 | map | the generated-map stream: `SeededMapRandom(pmp.Seed)` or `Random.Shared` (`Igc/mapmakerigc.cpp` `srand(iSeed)`) | 19–23 |
| 4 | civ | per-game `_civSeedStreams` and `MatchCivilizations.Resolve` (seed = `game.CivSeed` or an OS draw) | 24–26 |
| 5 | goals | `showcase.goalRotation` selection stream | 27 |
| 6 | cadence | `UpdateCadenceNow` monotonic seconds (`TimeSample`, not a draw) | 29 |
| 7 | timescale | sim dt / time scale samples and the P618 wall delta (`TimeSample`) | 30–32 |
| 8 | cookie | the mission's `ResearchEpoch` GUID (two 64-bit halves) | 28 |
| 9 | rotation | `showcase.mapRotation` entry + seed stream | 33–34 |

## Taped sites by subsystem

| Subsystem | Sites | Draws per event | Native rule |
|---|---|---|---|
| mission generator | 1–3 | construction / installation | `FedSrv/FedSrv.CPP:10245` |
| mission wall clock | 4 | one UTC sample at mission creation | `Igc/missionigc.cpp:4225-4230` |
| weapon / spread | 5 | `NextDouble` ×2 per shot (r, a) | `Igc/weaponIGC.cpp:262-267` |
| treasure | 6–12 | set choice, z/angle/distance, amount, lifetime, neutral pick | `Igc/missionigc.cpp:4125-4214`, `Igc/treasureIGC.cpp:46-92` |
| ship hull / chaff / chatter | 13–15 | 2 / 1 / 1 draws | `zlib/vector.cpp:37-46`, `FedSrv.CPP:5697-5705`, `Igc/shipIGC.cpp:2308-2350` |
| station launch | 16 | up to 5 `NextDouble` | `Igc/stationIGC.cpp:299-382` |
| collision direction | 17 | 2 `NextDouble` on coincident centres | `zlib/vector.cpp:37-46` |
| warp exit | 18 | 5 `NextSingle` (pitch, yaw, roll, up, right) | `FedSrv/fsship.cpp:113-132` |
| map | 19–23 | seed draw + every map-generator draw | `Igc/mapmakerigc.cpp`, `Igc/common.cpp:3052-3080` |
| civ / goals / rotation | 24–27, 33–34 | entry/seed/selection draws | `FedSrv.CPP` mission setup |
| cookie | 28 | one GUID at mission creation | port-only (research epoch identity) |
| clocks | 29–32 | one sample per site; sim dt + scale per tick | `FedSrv/FedSrv.CPP` tick loop; P612/P618 |
| server loot / respawn / relaunch | 35–41 | part/ammo/fuel 1-in-5, pedestal pick, random civ, jitter ×3, eject ×2 | `FedSrv.CPP:11686-11728,13906-13920,12965-12967`; `teamscreen.cpp:1065-1067`; `vector.cpp:37-49` |

The map generator draws through the `IMapRandom` interface, so its records carry the
wrapper's method-level site (21 `Next()`, 22 `Next(min,max)`, 23 `NextDouble()`); the
caller `file:line` rows below are still listed, so a divergence names both the
method-level site and the source line in this table.

## Seeds

| Stream | Seeded by | Reproducible without a tape? |
|---|---|---|
| mission | `benchmarkSeed` config / CLI; else OS entropy | yes when a seed is set |
| warp | `benchmarkSeed ^ 0x57415250` | yes when a seed is set |
| map | `mapSeed` / `--map-seed N` / per-game config seed | yes (`P811`) |
| civ | `game.CivSeed`, else `RandomNumberGenerator.GetInt32` (security) | only with `CivSeed` |
| goals / rotation | configured `goalRotation` / `mapRotation` seed, else OS | only with a configured seed |
| cookie | OS entropy | no — the tape carries the value |

## Full inventory

| # | file:line | stream / code | disposition | sample |
|---:|---|---|---|---|
| 1 | `src/Allegiance.Core/Collision/Separate.cs:164` | mission / 17 | taped | `dP = RandomDirection(random ?? Random.Shared);` |
| 2 | `src/Allegiance.Core/Collision/Separate.cs:248` | mission / 17 | taped | `double u = Rng.NextDouble(random, TapeSites.CollisionDirection) * 2.0 - 1.0;` |
| 3 | `src/Allegiance.Core/Collision/Separate.cs:249` | mission / 17 | taped | `double phi = Rng.NextDouble(random, TapeSites.CollisionDirection) * 2.0 * Math.PI;` |
| 4 | `src/Allegiance.Core/ConsoleLog.cs:304` | - | diagnostic | `var deadline = Environment.TickCount64 + timeoutMs;` |
| 5 | `src/Allegiance.Core/ConsoleLog.cs:305` | - | diagnostic | `while (Environment.TickCount64 < deadline` |
| 6 | `src/Allegiance.Core/Discovery/DiscoveryProtocol.cs:153` | - | security | `Random.Shared.NextBytes(b);` |
| 7 | `src/Allegiance.Core/Identity/JoinTokens.cs:142` | - | security | `now.ToUnixTimeSeconds() + LifetimeSeconds, Guid.NewGuid().ToString("N"), squads);` |
| 8 | `src/Allegiance.Core/MapGen/MapGenContext.cs:116` | map / 22 | taped | `int n = _rng.Next(0, _clusterNamesLeftCount);` |
| 9 | `src/Allegiance.Core/MapGen/MapRandom.cs:36` | map / 21 | taped | `public int Next() => Random.Shared.Next();` |
| 10 | `src/Allegiance.Core/MapGen/MapRandom.cs:37` | map / 22 | taped | `public int Next(int min, int max) => Random.Shared.Next(min, max);` |
| 11 | `src/Allegiance.Core/MapGen/MapRandom.cs:38` | map / 23 | taped | `public double NextDouble() => Random.Shared.NextDouble();` |
| 12 | `src/Allegiance.Core/MapGen/MapRandom.cs:51` | map / 21 | taped | `public int Next() => _rng.Next();` |
| 13 | `src/Allegiance.Core/MapGen/MapRandom.cs:52` | map / 22 | taped | `public int Next(int min, int max) => _rng.Next(min, max);` |
| 14 | `src/Allegiance.Core/MapGen/MapRandom.cs:53` | map / 23 | taped | `public double NextDouble() => _rng.NextDouble();` |
| 15 | `src/Allegiance.Core/MapGen/MapRandom.cs:90` | map / 21 | taped | `int value = _inner.Next();` |
| 16 | `src/Allegiance.Core/MapGen/MapRandom.cs:92` | map / 21 | taped | `Allegiance.Core.Determinism.TapeSites.MapRandomNext, _ordinal++,` |
| 17 | `src/Allegiance.Core/MapGen/MapRandom.cs:99` | map / 22 | taped | `int value = _inner.Next(min, max);` |
| 18 | `src/Allegiance.Core/MapGen/MapRandom.cs:101` | map / 22 | taped | `Allegiance.Core.Determinism.TapeSites.MapRandomNextMax, _ordinal++,` |
| 19 | `src/Allegiance.Core/MapGen/MapRandom.cs:108` | map / 23 | taped | `double value = _inner.NextDouble();` |
| 20 | `src/Allegiance.Core/MapGen/MapRandom.cs:110` | map / 23 | taped | `Allegiance.Core.Determinism.TapeSites.MapRandomNextDouble, _ordinal++,` |
| 21 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:377` | map / 22 | taped | `StarSeed: (uint)rng.Next(),` |
| 22 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:383` | map / 22 | taped | `Debris: (short)rng.Next(250, 751),` |
| 23 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:384` | map / 22 | taped | `Stars: (short)rng.Next(250, 751),` |
| 24 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:386` | map / 22 | taped | `PosterName: "globe" + rng.Next(1, 9),` |
| 25 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:387` | map / 22 | taped | `PlanetName: MapGenContext.PlanetNames[rng.Next(0, MapGenContext.PlanetNames.Length)],` |
| 26 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:390` | map / 22 | taped | `PlanetRadius: (byte)rng.Next(50, 101),` |
| 27 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:402` | map / 22 | taped | `StarSeed: (uint)rng.Next(),` |
| 28 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:408` | map / 22 | taped | `Debris: (short)rng.Next(250, 751),` |
| 29 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:409` | map / 22 | taped | `Stars: (short)rng.Next(250, 751),` |
| 30 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:411` | map / 22 | taped | `PosterName: "globe" + rng.Next(1, 9),` |
| 31 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:415` | map / 22 | taped | `PlanetRadius: (byte)rng.Next(50, 101),` |
| 32 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1269` | map / 22 | taped | `return count != 1 ? rng.Next(1, count + 1) : 1;` |
| 33 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1360` | map / 22 | taped | `int n = _rng.Next(3, 6);   // randomInt(3,5) inclusive` |
| 34 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1379` | map / 22 | taped | `short radius = (short)rng.Next(def.Radius, 2 * def.Radius + 1);` |
| 35 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1442` | map / 23 | taped | `double u = _rng.NextDouble() * 2.0 - 1.0;   // z ∈ [-1, 1]` |
| 36 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1443` | map / 23 | taped | `double phi = _rng.NextDouble() * 2.0 * Math.PI;` |
| 37 | `src/Allegiance.Core/MapGen/MissionMapGenerator.cs:1491` | map / 23 | taped | `float distance = radius * MathF.Cbrt((float)_rng.NextDouble());` |
| 38 | `src/Allegiance.Core/Model/AlephExit.cs:175` | warp / 18 | taped | `=> Rng.NextSingle(rng, TapeSites.WarpExitSeed) * (max * (1f - 1.19209290e-7f) - min) + min;` |
| 39 | `src/Allegiance.Core/Model/Mission.Treasure.cs:41` | treasure / 6 | taped | `int choice = Rng.Next(random, TapeSites.TreasureChoice, 1, total + 1);` |
| 40 | `src/Allegiance.Core/Model/Mission.Treasure.cs:58` | treasure / 7 | taped | `float z = (float)(2 * Rng.NextDouble(random, TapeSites.TreasurePositionZ) - 1);` |
| 41 | `src/Allegiance.Core/Model/Mission.Treasure.cs:59` | treasure / 8 | taped | `float angle = (float)(2 * Math.PI * Rng.NextDouble(random, TapeSites.TreasurePositionAngle));` |
| 42 | `src/Allegiance.Core/Model/Mission.Treasure.cs:61` | treasure / 9 | taped | `float distance = radius * MathF.Pow(0.001f + 0.999f * (float)Rng.NextDouble(random, TapeSites.TreasurePositionDistance), 1f / 3f);` |
| 43 | `src/Allegiance.Core/Model/Mission.Treasure.cs:74` | treasure / 10 | taped | `amount = (short)Rng.Next(random, TapeSites.TreasureAmount, 1, launcher.Amount + 1);` |
| 44 | `src/Allegiance.Core/Model/Mission.Treasure.cs:77` | treasure / 10 | taped | `? (short)Rng.Next(random, TapeSites.TreasureAmount, pack.Amount / 2, pack.Amount + 1) : (short)0;` |
| 45 | `src/Allegiance.Core/Model/Mission.Treasure.cs:81` | treasure / 11 | taped | `code == TreasureCode.Flag ? 10f * 24 * 3600 : 300f + 300f * (float)Rng.NextDouble(random, TapeSites.TreasureLifetime),` |
| 46 | `src/Allegiance.Core/Model/Mission.Treasure.cs:129` | treasure / 12 | taped | `return neutral.Length == 0 ? null : GenerateTreasure(now, neutral[Rng.Next(random, TapeSites.TreasureNeutralPick, neutral.Length)], -2, random);` |
| 47 | `src/Allegiance.Core/Model/Mission.cs:35` | mission / 2 | taped | `public Random Random { get; set; } = Random.Shared;` |
| 48 | `src/Allegiance.Core/Model/Mission.cs:112` | mission / 4 | taped | `public DateTimeOffset CreatedWallTime { get; internal set; } = DateTimeOffset.UtcNow;` |
| 49 | `src/Allegiance.Core/Model/Mission.cs:871` | cookie / 28 | taped | `public string ResearchEpoch { get; internal set; } = Guid.NewGuid().ToString("N");` |
| 50 | `src/Allegiance.Core/Model/Mission.cs:995` | mission / 3 | taped | `Random = random ?? Random.Shared,` |
| 51 | `src/Allegiance.Core/Model/Mission.cs:1002` | cookie / 28 | taped | `if (random is TapedSource taped) mission.ResearchEpoch = Rng.NextGuid(taped, TapeSites.ResearchEpoch).ToString("N");` |
| 52 | `src/Allegiance.Core/Profiling/ThreadPoolTelemetry.cs:10` | - | diagnostic | `private long _windowStart = Stopwatch.GetTimestamp();` |
| 53 | `src/Allegiance.Core/Profiling/ThreadPoolTelemetry.cs:24` | - | diagnostic | `long now = Stopwatch.GetTimestamp();` |
| 54 | `src/Allegiance.Core/Profiling/ThreadPoolTelemetry.cs:33` | - | diagnostic | `_elapsed = Stopwatch.GetTimestamp() - _queuedAt;` |
| 55 | `src/Allegiance.Core/Profiling/ThreadPoolTelemetry.cs:41` | - | diagnostic | `long now = Stopwatch.GetTimestamp(), completed = ThreadPool.CompletedWorkItemCount;` |
| 56 | `src/Allegiance.Core/Profiling/TickProfiler.cs:148` | - | diagnostic | `_windowStartUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();` |
| 57 | `src/Allegiance.Core/Profiling/TickProfiler.cs:323` | - | diagnostic | `if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - _windowStartUnix >= _reportIntervalSeconds)` |
| 58 | `src/Allegiance.Core/Profiling/TickProfiler.cs:336` | - | diagnostic | `return new ProfilerScope(p, bucket, Stopwatch.GetTimestamp());` |
| 59 | `src/Allegiance.Core/Profiling/TickProfiler.cs:462` | - | diagnostic | `double seconds = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - startUnix;` |
| 60 | `src/Allegiance.Core/Profiling/TickProfiler.cs:463` | - | diagnostic | `_windowStartUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();` |
| 61 | `src/Allegiance.Core/Profiling/TickProfiler.cs:603` | - | diagnostic | `_p.Record(_bucket, Stopwatch.GetTimestamp() - _start);` |
| 62 | `src/Allegiance.Core/Sim/Ship.cs:4757` | mission / 13 | taped | `double u = Rng.NextDouble(Mission?.Random ?? Random.Shared, TapeSites.ShipHullVector) * 2.0 - 1.0;   // z ∈ [-1, 1]` |
| 63 | `src/Allegiance.Core/Sim/Ship.cs:4758` | mission / 13 | taped | `double phi = Rng.NextDouble(Mission?.Random ?? Random.Shared, TapeSites.ShipHullVector) * 2.0 * Math.PI;` |
| 64 | `src/Allegiance.Core/Sim/Ship.cs:5299` | mission / 14 | taped | `var r = rng ?? Mission?.Random ?? Random.Shared;` |
| 65 | `src/Allegiance.Core/Sim/Ship.cs:5310` | mission / 14 | taped | `float roll = (float)(Rng.NextDouble(r, TapeSites.ShipRoll) * cm);` |
| 66 | `src/Allegiance.Core/Sim/Ship.cs:8803` | chatter / 15 | taped | `_complaintInterval *= 1.5f + Rng.NextSingle(Mission?.Random ?? Random.Shared, TapeSites.ShipChatter);` |
| 67 | `src/Allegiance.Core/Sim/Ship.cs:8821` | chatter / 15 | taped | `_complaintInterval *= 1.5f + Rng.NextSingle(Mission?.Random ?? Random.Shared, TapeSites.ShipChatter);` |
| 68 | `src/Allegiance.Core/Sim/Station.cs:96` | mission / 16 | taped | `random ??= ship.Mission?.Random ?? Random.Shared;` |
| 69 | `src/Allegiance.Core/Sim/Station.cs:98` | mission / 16 | taped | `float Jitter() => (float)(Rng.NextDouble(random, TapeSites.StationLaunch) * (2 * maxOffset) - maxOffset);` |
| 70 | `src/Allegiance.Core/Sim/Station.cs:110` | mission / 16 | taped | `double z = Rng.NextDouble(random, TapeSites.StationLaunch) * 2 - 1;` |
| 71 | `src/Allegiance.Core/Sim/Station.cs:111` | mission / 16 | taped | `double angle = Rng.NextDouble(random, TapeSites.StationLaunch) * 2 * Math.PI;` |
| 72 | `src/Allegiance.Core/Sim/Weapon.cs:440` | weapon / 5 | taped | `private float NextRandom(float min, float max) => min + (float)(Rng.NextDouble(_rng ?? _ship.Mission?.Random ?? Random.Shared, TapeSites.WeaponSpread)` |
| 73 | `src/Allegiance.Core/StaticCoreText/StaticCoreRoundtrip.cs:263` | - | diagnostic | `int ver = version ?? unchecked((int)DateTimeOffset.UtcNow.ToUnixTimeSeconds());` |
| 74 | `src/Allegiance.Core/Transport/EgressAccounting.cs:17` | - | diagnostic | `private long _windowStart = Stopwatch.GetTimestamp();` |
| 75 | `src/Allegiance.Core/Transport/EgressAccounting.cs:127` | - | diagnostic | `long now = Stopwatch.GetTimestamp();` |
| 76 | `src/Allegiance.Core/Transport/EgressAccounting.cs:137` | - | diagnostic | `return new EgressWindow(DateTimeOffset.UtcNow, seconds, rows.ToArray());` |
| 77 | `src/Allegiance.Core/Transport/ReliableTelemetry.cs:49` | - | diagnostic | `private long _windowStart = System.Diagnostics.Stopwatch.GetTimestamp();` |
| 78 | `src/Allegiance.Core/Transport/ReliableTelemetry.cs:77` | - | diagnostic | `long now = System.Diagnostics.Stopwatch.GetTimestamp();` |
| 79 | `src/Allegiance.Core/Transport/ReliableTelemetry.cs:88` | - | diagnostic | `DateTimeOffset.UtcNow, seconds,` |
| 80 | `src/Allegiance.Core/Transport/SendDiagnostics.cs:44` | - | diagnostic | `_started = _accountedThrough = Stopwatch.GetTimestamp();` |
| 81 | `src/Allegiance.Core/Transport/SendDiagnostics.cs:52` | - | diagnostic | `long now = Stopwatch.GetTimestamp();` |
| 82 | `src/Allegiance.Core/Transport/SendDiagnostics.cs:66` | - | diagnostic | `long now = Stopwatch.GetTimestamp();` |
| 83 | `src/Allegiance.Core/Transport/ServerCounters.cs:47` | - | diagnostic | `private long _windowStart = Stopwatch.GetTimestamp();` |
| 84 | `src/Allegiance.Core/Transport/ServerCounters.cs:109` | - | diagnostic | `long now = Stopwatch.GetTimestamp();` |
| 85 | `src/Allegiance.Core/Transport/StunBinding.cs:23` | - | security | `RandomNumberGenerator.Fill(packet.AsSpan(8, 12));` |
| 86 | `src/Allegiance.Core/Transport/TcpTransport.cs:318` | - | diagnostic | `private long _sendWindowStarted = Stopwatch.GetTimestamp();` |
| 87 | `src/Allegiance.Core/Transport/TcpTransport.cs:870` | - | diagnostic | `long greetDeadline = Environment.TickCount64 + (long)GreetTimeout.TotalMilliseconds;` |
| 88 | `src/Allegiance.Core/Transport/TcpTransport.cs:1328` | - | diagnostic | `long now = Stopwatch.GetTimestamp();` |
| 89 | `src/Allegiance.Core/Transport/TcpTransport.cs:1447` | - | diagnostic | `? Environment.TickCount64 + (long)DataLinkIdleTimeout.TotalMilliseconds : 0;` |
| 90 | `src/Allegiance.Core/Transport/TcpTransport.cs:1543` | - | diagnostic | `: frameTimeoutMs > 0 ? Environment.TickCount64 + frameTimeoutMs : 0;` |
| 91 | `src/Allegiance.Core/Transport/TcpTransport.cs:1620` | - | diagnostic | `if (deadlineMs != 0 && Environment.TickCount64 > deadlineMs)` |
| 92 | `src/Allegiance.Core/Transport/TcpTransport.cs:1649` | - | diagnostic | `long remain = deadlineMs - Environment.TickCount64;` |
| 93 | `src/Allegiance.Core/Transport/TcpTransport.cs:1674` | - | diagnostic | `if (Environment.TickCount64 > deadlineMs)` |
| 94 | `src/Allegiance.Core/Transport/TcpTransport.cs:1923` | - | diagnostic | `_lastWriteProgressUtcTicks = DateTime.UtcNow.Ticks;` |
| 95 | `src/Allegiance.Core/Transport/TcpTransport.cs:1992` | - | diagnostic | `existing.Value = new QueuedFrame(frame, guaranteed, coalesceKey, DateTime.UtcNow.Ticks, length, pooled);` |
| 96 | `src/Allegiance.Core/Transport/TcpTransport.cs:2002` | - | diagnostic | `var node = RentNode(new QueuedFrame(frame, guaranteed, coalesceKey, DateTime.UtcNow.Ticks, length, pooled));` |
| 97 | `src/Allegiance.Core/Transport/TcpTransport.cs:2022` | - | diagnostic | `_parkQueue.AddLast(RentNode(new QueuedFrame(frame, guaranteed, 0, DateTime.UtcNow.Ticks, length, pooled)));` |
| 98 | `src/Allegiance.Core/Transport/TcpTransport.cs:2028` | - | diagnostic | `_orderedQueue.AddLast(RentNode(new QueuedFrame(frame, guaranteed, coalesceKey, DateTime.UtcNow.Ticks, length, pooled)));` |
| 99 | `src/Allegiance.Core/Transport/TcpTransport.cs:2056` | - | diagnostic | `var now = DateTime.UtcNow;` |
| 100 | `src/Allegiance.Core/Transport/TcpTransport.cs:2183` | - | diagnostic | `? Math.Max(0, (DateTime.UtcNow.Ticks - Interlocked.Read(ref _lastWriteProgressUtcTicks)) / TimeSpan.TicksPerMillisecond) : 0)` |
| 101 | `src/Allegiance.Core/Transport/TcpTransport.cs:2484` | - | diagnostic | `Interlocked.Exchange(ref _lastWriteProgressUtcTicks, DateTime.UtcNow.Ticks);` |
| 102 | `src/Allegiance.Core/Transport/TcpTransport.cs:2541` | - | diagnostic | `long now = DateTime.UtcNow.Ticks;` |
| 103 | `src/Allegiance.Core/Transport/UdpTransport.Scheduling.cs:29` | - | diagnostic | `lock (_gate) ServiceClient(Environment.TickCount64);` |
| 104 | `src/Allegiance.Core/Transport/UdpTransport.Scheduling.cs:42` | - | diagnostic | `long now = Environment.TickCount64;` |
| 105 | `src/Allegiance.Core/Transport/UdpTransport.Scheduling.cs:70` | - | diagnostic | `_clientTimer!.Change(NextWait(Environment.TickCount64), Timeout.Infinite);` |
| 106 | `src/Allegiance.Core/Transport/UdpTransport.Scheduling.cs:89` | - | diagnostic | `ServiceClient(Environment.TickCount64);` |
| 107 | `src/Allegiance.Core/Transport/UdpTransport.Scheduling.cs:98` | - | diagnostic | `if (_receiveDelay is not null) _receiveCompletedAt = Stopwatch.GetTimestamp();` |
| 108 | `src/Allegiance.Core/Transport/UdpTransport.Scheduling.cs:127` | - | diagnostic | `if (_receiveCompletedAt != 0) delay.Record(Stopwatch.GetTimestamp() - _receiveCompletedAt);` |
| 109 | `src/Allegiance.Core/Transport/UdpTransport.Traversal.cs:68` | - | diagnostic | `double remaining = (introduction.ExpiresUtc - DateTimeOffset.UtcNow).TotalMilliseconds;` |
| 110 | `src/Allegiance.Core/Transport/UdpTransport.Traversal.cs:75` | - | diagnostic | `long now = Environment.TickCount64;` |
| 111 | `src/Allegiance.Core/Transport/UdpTransport.Traversal.cs:86` | - | diagnostic | `for (int i = 0; i < 25 && Environment.TickCount64 < pending.Expires; i++)` |
| 112 | `src/Allegiance.Core/Transport/UdpTransport.cs:49` | - | security | `private readonly byte[] _secret = RandomNumberGenerator.GetBytes(32);` |
| 113 | `src/Allegiance.Core/Transport/UdpTransport.cs:68` | - | diagnostic | `private long _challengeClock = Environment.TickCount64;` |
| 114 | `src/Allegiance.Core/Transport/UdpTransport.cs:138` | - | security | `RandomNumberGenerator.Fill(_hello.AsSpan(8, 16));` |
| 115 | `src/Allegiance.Core/Transport/UdpTransport.cs:141` | - | diagnostic | `else ServiceClient(Environment.TickCount64);` |
| 116 | `src/Allegiance.Core/Transport/UdpTransport.cs:143` | - | diagnostic | `long until = Environment.TickCount64 + (long)HandshakeTimeout.TotalMilliseconds;` |
| 117 | `src/Allegiance.Core/Transport/UdpTransport.cs:147` | - | diagnostic | `if (Environment.TickCount64 >= until) throw new TimeoutException("UDP address-validation handshake timed out");` |
| 118 | `src/Allegiance.Core/Transport/UdpTransport.cs:205` | - | diagnostic | `ServiceClient(Environment.TickCount64);` |
| 119 | `src/Allegiance.Core/Transport/UdpTransport.cs:245` | - | diagnostic | `long now = Environment.TickCount64;` |
| 120 | `src/Allegiance.Core/Transport/UdpTransport.cs:264` | - | diagnostic | `lock (_gate) wait = NextWait(Environment.TickCount64);` |
| 121 | `src/Allegiance.Core/Transport/UdpTransport.cs:348` | - | diagnostic | `long bucket = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 10;` |
| 122 | `src/Allegiance.Core/Transport/UdpTransport.cs:356` | - | diagnostic | `long current = DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 10;` |
| 123 | `src/Allegiance.Core/Transport/UdpTransport.cs:713` | - | diagnostic | `if (p.PendingAcks.Count != 0) p.AckDue = Environment.TickCount64 + 20;` |
| 124 | `src/Allegiance.Core/Transport/UdpTransport.cs:720` | - | diagnostic | `else p.AckDue = Environment.TickCount64 + 20;` |
| 125 | `src/Allegiance.Core/Transport/UdpTransport.cs:738` | - | diagnostic | `if (_endpoints.TryGetValue(endpoint, out var peer)) peer.LastSend = Environment.TickCount64;` |
| 126 | `src/Allegiance.Core/Transport/UdpTransport.cs:774` | - | diagnostic | `{ lock (_gate) if (_peers.TryGetValue(id, out var p)) { p.Closing = true; p.CloseDeadline = Environment.TickCount64 + 5000; _readyPeers.Add(p); _wake.` |
| 127 | `src/Allegiance.Core/Transport/UdpTransport.cs:795` | - | diagnostic | `_retired[p.Token] = Environment.TickCount64 + 30000;` |
| 128 | `src/Allegiance.Core/Transport/UdpTransport.cs:829` | - | diagnostic | `if (f.Reliable) age = Math.Max(age, Environment.TickCount64 - f.Created);` |
| 129 | `src/Allegiance.Core/Transport/UdpTransport.cs:875` | - | diagnostic | `public long Created = Environment.TickCount64, LastReceive = Environment.TickCount64, LastSend = Environment.TickCount64, LastPace = Environment.TickC` |
| 130 | `src/Allegiance.Core/Transport/UdpTransport.cs:887` | - | diagnostic | `public readonly long Created = Environment.TickCount64;` |
| 131 | `src/Allegiance.Core/Transport/WebSocketTransport.cs:82` | - | diagnostic | `if (_queue.Enqueue(data, key, guaranteed, Environment.TickCount64))` |
| 132 | `src/Allegiance.Core/Transport/WebSocketTransport.cs:100` | - | diagnostic | `if (frame.Guaranteed && Environment.TickCount64 - frame.Since > 60_000) throw new IOException("WebSocket guaranteed queue expired");` |
| 133 | `src/Allegiance.Server/BroadcastSnapshot.cs:136` | - | diagnostic | `long gateStart = Diagnostics is null ? 0 : Stopwatch.GetTimestamp();` |
| 134 | `src/Allegiance.Server/BroadcastSnapshot.cs:184` | - | diagnostic | `diagnostics.SubmitGateTicks += Stopwatch.GetTimestamp() - gateStart;` |
| 135 | `src/Allegiance.Server/BroadcastSnapshot.cs:269` | - | diagnostic | `start = Stopwatch.GetTimestamp();` |
| 136 | `src/Allegiance.Server/BroadcastSnapshot.cs:298` | - | diagnostic | `long gateStart = Diagnostics is null ? 0 : Stopwatch.GetTimestamp();` |
| 137 | `src/Allegiance.Server/BroadcastSnapshot.cs:304` | - | diagnostic | `diagnostics.FreshnessGateTicks += Stopwatch.GetTimestamp() - gateStart;` |
| 138 | `src/Allegiance.Server/BroadcastSnapshot.cs:332` | - | diagnostic | `Interlocked.Add(ref PublishTimestampTicks, Stopwatch.GetTimestamp() - start);` |
| 139 | `src/Allegiance.Server/BroadcastTelemetry.cs:433` | - | diagnostic | `internal Func<double> Clock = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;` |
| 140 | `src/Allegiance.Server/Discovery/DiscoveryResponder.cs:54` | - | diagnostic | `private DateTime _windowStartUtc = DateTime.UtcNow;` |
| 141 | `src/Allegiance.Server/Discovery/DiscoveryResponder.cs:195` | - | diagnostic | `var now = DateTime.UtcNow;` |
| 142 | `src/Allegiance.Server/GoalRotationConfig.cs:53` | - | diagnostic | `Random random = tape is null ? new Random(seed)` |
| 143 | `src/Allegiance.Server/GoalRotationConfig.cs:54` | goals / 27 | taped | `: new Allegiance.Core.Determinism.RecordingRandom(new Random(seed),` |
| 144 | `src/Allegiance.Server/GoalRotationConfig.cs:56` | goals / 27 | taped | `int index = Allegiance.Core.Determinism.Rng.Next(random,` |
| 145 | `src/Allegiance.Server/GoalRotationConfig.cs:57` | - | diagnostic | `Allegiance.Core.Determinism.TapeSites.GoalRotationDraw, Entries.Length - (previousIndex >= 0 ? 1 : 0));` |
| 146 | `src/Allegiance.Server/MapRotationConfig.cs:51` | rotation / 34 | taped | `int index = Rng.Next(stream, TapeSites.RotationSelectDraw, Entries.Length - (previous >= 0 ? 1 : 0));` |
| 147 | `src/Allegiance.Server/MapRotationConfig.cs:109` | - | security | `int seed = rotation.Seed ?? System.Security.Cryptography.RandomNumberGenerator.GetInt32(int.MaxValue);` |
| 148 | `src/Allegiance.Server/MapRotationConfig.cs:113` | rotation / 33 | taped | `? new Allegiance.Core.Determinism.RecordingRandom(new Random(seed),` |
| 149 | `src/Allegiance.Server/MapRotationConfig.cs:115` | rotation / 33 | taped | `: new Random(seed), seed, 0, -1);` |
| 150 | `src/Allegiance.Server/MapRotationConfig.cs:120` | rotation / 33 | taped | `int drawnSeed = Allegiance.Core.Determinism.Rng.Next(state.Stream, Allegiance.Core.Determinism.TapeSites.RotationSeedDraw);` |
| 151 | `src/Allegiance.Server/MatchCivilizations.cs:61` | - | diagnostic | `Random random = tape is null ? new Random(seed)` |
| 152 | `src/Allegiance.Server/MatchCivilizations.cs:62` | civ / 26 | taped | `: new Allegiance.Core.Determinism.RecordingRandom(new Random(seed),` |
| 153 | `src/Allegiance.Server/MatchCivilizations.cs:69` | civ / 26 | taped | `: Allegiance.Core.Determinism.Rng.Next(random, Allegiance.Core.Determinism.TapeSites.CivResolveDraw, count);` |
| 154 | `src/Allegiance.Server/PerPeerRateLimiter.cs:50` | - | diagnostic | `long now = Environment.TickCount64;` |
| 155 | `src/Allegiance.Server/PlayLog.cs:86` | - | diagnostic | `var utcNow = DateTimeOffset.UtcNow;` |
| 156 | `src/Allegiance.Server/PoolSizing.cs:288` | - | diagnostic | `public DateTimeOffset UpdatedUtc { get; init; } = DateTimeOffset.UtcNow;` |
| 157 | `src/Allegiance.Server/PoolSizing.cs:298` | - | diagnostic | `public DateTimeOffset UpdatedUtc { get; init; } = DateTimeOffset.UtcNow;` |
| 158 | `src/Allegiance.Server/PoolSizing.cs:358` | - | diagnostic | `Machine = Environment.MachineName, UpdatedUtc = DateTimeOffset.UtcNow, Entries = entries,` |
| 159 | `src/Allegiance.Server/PoolSizing.cs:483` | - | diagnostic | `&& value.TryGetDateTimeOffset(out var parsed) ? parsed : DateTimeOffset.UtcNow;` |
| 160 | `src/Allegiance.Server/Server.Broadcast.cs:125` | - | diagnostic | `long started = inboundTrace is not null ? Stopwatch.GetTimestamp() : 0;` |
| 161 | `src/Allegiance.Server/Server.Broadcast.cs:144` | timescale / 31 | taped | `double simDt = Allegiance.Core.Determinism.TapeClock.Sample(ClockTape,` |
| 162 | `src/Allegiance.Server/Server.Broadcast.cs:146` | - | diagnostic | `Allegiance.Core.Determinism.TapeSites.SimDt, EffectiveSimPeriod);` |
| 163 | `src/Allegiance.Server/Server.Broadcast.cs:147` | - | diagnostic | `Allegiance.Core.Determinism.TapeClock.Sample(ClockTape,` |
| 164 | `src/Allegiance.Server/Server.Broadcast.cs:149` | - | diagnostic | `Allegiance.Core.Determinism.TapeSites.TimeScaleSample, _timeScale);` |
| 165 | `src/Allegiance.Server/Server.Broadcast.cs:597` | - | diagnostic | `long stamp = System.Diagnostics.Stopwatch.GetTimestamp();` |
| 166 | `src/Allegiance.Server/Server.Broadcast.cs:1409` | - | diagnostic | `var sw = slow ? Stopwatch.StartNew() : null;` |
| 167 | `src/Allegiance.Server/Server.BroadcastSnapshot.cs:167` | - | diagnostic | `_snapshotBuildStart = Stopwatch.GetTimestamp();` |
| 168 | `src/Allegiance.Server/Server.BroadcastSnapshot.cs:190` | - | diagnostic | `SnapshotBuildTimestampTicks += Stopwatch.GetTimestamp() - _snapshotBuildStart;` |
| 169 | `src/Allegiance.Server/Server.BroadcastTelemetry.cs:633` | - | diagnostic | `long unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();` |
| 170 | `src/Allegiance.Server/Server.BroadcastTestSeams.cs:302` | - | diagnostic | `long shipsUpdateStart = TestProjectionTimingCapture is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();` |
| 171 | `src/Allegiance.Server/Server.BroadcastTestSeams.cs:304` | - | diagnostic | `TestProjectionTimingCapture?.Invoke("step:broadcastShipsUpdate", System.Diagnostics.Stopwatch.GetTimestamp() - shipsUpdateStart);` |
| 172 | `src/Allegiance.Server/Server.BroadcastTestSeams.cs:342` | - | diagnostic | `internal void TestSeedSurgeRandom(int seed) => _rand = new Random(seed);` |
| 173 | `src/Allegiance.Server/Server.Combat.cs:2272` | mission / 35 | taped | `if (Rng.Next(_rand, TapeSites.LootPartRoll, 5) == 0)   // randomInt(0,4)==0 — uniform pick in [0,4], p=1/5` |
| 174 | `src/Allegiance.Server/Server.Combat.cs:2295` | mission / 36 | taped | `if (ammoPack is { } ap && Rng.Next(_rand, TapeSites.LootAmmoRoll, 5) == 0)` |
| 175 | `src/Allegiance.Server/Server.Combat.cs:2321` | mission / 37 | taped | `if (fuelPack is { } fp && Rng.Next(_rand, TapeSites.LootFuelRoll, 5) == 0)` |
| 176 | `src/Allegiance.Server/Server.Combat.cs:2430` | mission / 38 | taped | `var (sec, st, stype) = candidates[Rng.Next(_rand, TapeSites.FlagPedestalPick, candidates.Count)];` |
| 177 | `src/Allegiance.Server/Server.Console.cs:29` | - | diagnostic | `_consoleStarted = Stopwatch.GetTimestamp();` |
| 178 | `src/Allegiance.Server/Server.Console.cs:228` | - | diagnostic | `string entry = $"[{(alert && _consoleAlertsEnabled ? "admin-alert" : "admin-chat")}] {DateTimeOffset.UtcNow:O} " +` |
| 179 | `src/Allegiance.Server/Server.Identity.cs:109` | - | security | `var now = DateTimeOffset.UtcNow;` |
| 180 | `src/Allegiance.Server/Server.Lifecycle.cs:78` | mission / 1 | taped | `_rand = SimulationRandom ?? (config.BenchmarkSeed is { } seed ? new Random(seed) : new Random());` |
| 181 | `src/Allegiance.Server/Server.Lifecycle.cs:918` | warp / 18 | taped | `_host.WarpExitRandom = new Random(warpSeed ^ 0x57415250);` |
| 182 | `src/Allegiance.Server/Server.Lifecycle.cs:1204` | map / 19 | taped | `Seed = seedOverride ?? cfg.Seed ?? Allegiance.Core.Determinism.Rng.Next(` |
| 183 | `src/Allegiance.Server/Server.Lifecycle.cs:1205` | map / 19 | taped | `Random.Shared, tape, Allegiance.Core.Determinism.TapeStreams.Map,` |
| 184 | `src/Allegiance.Server/Server.Lifecycle.cs:1206` | - | diagnostic | `Allegiance.Core.Determinism.TapeSites.MapSeedShared, int.MaxValue),` |
| 185 | `src/Allegiance.Server/Server.Lifecycle.cs:1404` | civ / 25 | taped | `return Allegiance.Core.Determinism.Rng.Next(stream, Allegiance.Core.Determinism.TapeSites.CivSeedDraw);` |
| 186 | `src/Allegiance.Server/Server.Lifecycle.cs:1405` | - | security | `int seed = game.CivSeed ?? System.Security.Cryptography.RandomNumberGenerator.GetInt32(int.MaxValue);` |
| 187 | `src/Allegiance.Server/Server.Lifecycle.cs:1407` | civ / 24 | taped | `? new Allegiance.Core.Determinism.RecordingRandom(new Random(seed), Allegiance.Core.Determinism.TapeStreams.Civ, civTape)` |
| 188 | `src/Allegiance.Server/Server.Lifecycle.cs:1408` | civ / 24 | taped | `: new Random(seed));` |
| 189 | `src/Allegiance.Server/Server.Lifecycle.cs:1508` | map / 20 | taped | `? Allegiance.Core.Determinism.Rng.Next(mapSeedStream, Allegiance.Core.Determinism.TapeSites.MapSeedFromMission)` |
| 190 | `src/Allegiance.Server/Server.Lifecycle.cs:1635` | map / 20 | taped | `? Allegiance.Core.Determinism.Rng.Next(fileSeedStream, Allegiance.Core.Determinism.TapeSites.MapSeedFromMission)` |
| 191 | `src/Allegiance.Server/Server.Lifecycle.cs:1689` | mission / 4 | taped | `? DateTimeOffset.UtcNow` |
| 192 | `src/Allegiance.Server/Server.Lifecycle.cs:1691` | mission / 4 | taped | `Allegiance.Core.Determinism.TapeSites.MissionCreatedWallTime), TimeSpan.Zero);` |
| 193 | `src/Allegiance.Server/Server.Lifecycle.cs:1773` | - | diagnostic | `var sw = Stopwatch.StartNew();` |
| 194 | `src/Allegiance.Server/Server.Lifecycle.cs:2239` | - | diagnostic | `long now = Environment.TickCount64;` |
| 195 | `src/Allegiance.Server/Server.Lifecycle.cs:2260` | - | diagnostic | `_preLogonSinceMs[j.Id] = Environment.TickCount64;   // P1023 — start its logon clock` |
| 196 | `src/Allegiance.Server/Server.Lobby.cs:544` | - | diagnostic | `var sw = (ConsoleLog.Verbose \|\| TickProfiler.Instance is not null) ? Stopwatch.StartNew() : null;` |
| 197 | `src/Allegiance.Server/Server.Lobby.cs:746` | - | diagnostic | `var swR = (ConsoleLog.Verbose \|\| TickProfiler.Instance is not null) ? Stopwatch.StartNew() : null;` |
| 198 | `src/Allegiance.Server/Server.Lobby.cs:794` | - | diagnostic | `var swMigrate = swR is not null ? Stopwatch.StartNew() : null;` |
| 199 | `src/Allegiance.Server/Server.Lobby.cs:1007` | - | diagnostic | `var sw = (ConsoleLog.Verbose \|\| TickProfiler.Instance is not null) ? Stopwatch.StartNew() : null;` |
| 200 | `src/Allegiance.Server/Server.Lobby.cs:1150` | - | diagnostic | `long t0 = phaseSw is not null ? Stopwatch.GetTimestamp() : 0;` |
| 201 | `src/Allegiance.Server/Server.Lobby.cs:1159` | - | diagnostic | `t0 = phaseSw is not null ? Stopwatch.GetTimestamp() : 0;` |
| 202 | `src/Allegiance.Server/Server.Lobby.cs:1277` | - | diagnostic | `var stepSw = sw is not null ? Stopwatch.StartNew() : null;` |
| 203 | `src/Allegiance.Server/Server.PlayLog.cs:9` | - | diagnostic | `private readonly string _playRun = Guid.NewGuid().ToString("N");` |
| 204 | `src/Allegiance.Server/Server.PlayLog.cs:16` | - | diagnostic | `internal readonly DateTimeOffset Start = DateTimeOffset.UtcNow;` |
| 205 | `src/Allegiance.Server/Server.PlayLog.cs:24` | - | diagnostic | `internal readonly DateTimeOffset Start = DateTimeOffset.UtcNow;` |
| 206 | `src/Allegiance.Server/Server.PlayLog.cs:80` | - | diagnostic | `var end = DateTimeOffset.UtcNow;` |
| 207 | `src/Allegiance.Server/Server.PlayLog.cs:94` | - | diagnostic | `_playLog.TryWrite(new PlayMatchEntry(match.Id, match.Start, DateTimeOffset.UtcNow, match.Civs,` |
| 208 | `src/Allegiance.Server/Server.TeamCiv.cs:80` | mission / 39 | taped | `civ = legal[Rng.Next(_rand, TapeSites.RandomCivPick, legal.Length)];` |
| 209 | `src/Allegiance.Server/Server.Timescale.cs:263` | timescale / 30 | taped | `long nowMs = Allegiance.Core.Determinism.TapeClock.SampleLong(ClockTape,` |
| 210 | `src/Allegiance.Server/Server.Timescale.cs:265` | - | diagnostic | `Allegiance.Core.Determinism.TapeSites.TimescaleClock, _tidiWall.ElapsedMilliseconds);` |
| 211 | `src/Allegiance.Server/Server.UpdateCadence.cs:28` | cadence / 29 | taped | `?? Allegiance.Core.Determinism.TapeClock.MonotonicSeconds(ClockTape,` |
| 212 | `src/Allegiance.Server/Server.UpdateCadence.cs:29` | - | diagnostic | `Allegiance.Core.Determinism.TapeSites.CadenceClock);` |
| 213 | `src/Allegiance.Server/Server.cs:266` | - | diagnostic | `private long _egressWindowStarted = System.Diagnostics.Stopwatch.GetTimestamp();` |
| 214 | `src/Allegiance.Server/Server.cs:1442` | mission / 40 | taped | `new((float)(Rng.NextDouble(_rand, TapeSites.RelaunchJitter) * 2.0 - 1.0) * amplitude,` |
| 215 | `src/Allegiance.Server/Server.cs:1443` | mission / 40 | taped | `(float)(Rng.NextDouble(_rand, TapeSites.RelaunchJitter) * 2.0 - 1.0) * amplitude,` |
| 216 | `src/Allegiance.Server/Server.cs:1444` | mission / 40 | taped | `(float)(Rng.NextDouble(_rand, TapeSites.RelaunchJitter) * 2.0 - 1.0) * amplitude);` |
| 217 | `src/Allegiance.Server/Server.cs:1593` | mission / 41 | taped | `float sinPitch = (float)(Rng.NextDouble(_rand, TapeSites.EjectDirection) * 2.0 - 1.0);` |
| 218 | `src/Allegiance.Server/Server.cs:1595` | mission / 41 | taped | `float yaw = (float)(Rng.NextDouble(_rand, TapeSites.EjectDirection) * 2.0 * Math.PI);` |
| 219 | `src/Allegiance.Server/ServerHost.cs:254` | - | diagnostic | `long now = DateTime.UtcNow.Ticks;` |
| 220 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:83` | - | diagnostic | `if (address is null \|\| !_physical.TryAttempt(address, Environment.TickCount64)) { connection.Abort(); return; }` |
| 221 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:88` | - | diagnostic | `var admission = new UpgradeAdmission(lease, registration, Environment.TickCount64);` |
| 222 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:127` | - | diagnostic | `if (!_running \|\| address is null \|\| !_sources.TryAttempt(address, Environment.TickCount64))` |
| 223 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:140` | - | diagnostic | `if (upgrade is not null && Environment.TickCount64 - upgrade.Accepted >= _settings.HandshakeTimeoutSeconds * 1000)` |
| 224 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:149` | - | diagnostic | `context.Features.Get<UpgradeAdmission>()?.Accepted ?? Environment.TickCount64);` |
| 225 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:204` | - | diagnostic | `_settings.MessageTimeoutSeconds - (Environment.TickCount64 - start) / 1000d);` |
| 226 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:216` | - | diagnostic | `long now = Environment.TickCount64;` |
| 227 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:283` | - | diagnostic | `long now = Environment.TickCount64;` |
| 228 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:318` | - | diagnostic | `expired = !p.Authenticated && Environment.TickCount64 - p.Accepted >= _settings.AuthenticationTimeoutSeconds * 1000;` |
| 229 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:331` | - | diagnostic | `expired = !p.Authenticated && Environment.TickCount64 - p.Accepted >= _settings.AuthenticationTimeoutSeconds * 1000;` |
| 230 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:360` | - | diagnostic | `reason = p.Queue.Enqueue(data, key, guaranteed, Environment.TickCount64);` |
| 231 | `src/Allegiance.Server/Transport/WebSocketServerTransport.cs:382` | - | diagnostic | `var q = p.Queue.Sample(Environment.TickCount64); peers++;` |
| 232 | `src/Allegiance.Server/TrapHack.cs:86` | - | diagnostic | `_nowMs = nowMs ?? (() => Environment.TickCount64);` |

## Cost and wiring

* **One switch.** The tape rides `ALLEGIANCE_INBOUND_JOURNAL` / `journal.enabled`;
  no second env var and no second file — the time/RNG samples are record kinds
  (`0x0100`/`0x0101`) in the same RS-H02 stream.
* **Recorder off.** A taped draw site costs one type test on the sealed
  `TapedSource` hierarchy (`Rng.*`); a clock site one null test on the per-server
  `ClockTape` field. No allocation, no interface dispatch, no lock, no delegate, and
  the value is exactly master's (`RecordingRandom` delegates to the same
  `System.Random`; `TapeClock` performs the same OS read).
* **AOT.** Hand-written writers only (`BinaryPrimitives`); no reflection and no
  serializers, so no IL2026/IL3050.
* `NextBytes` has no taped producer (only security byte draws use it) and a playback
  provider refuses it; a GUID is recorded as its two 64-bit halves.
