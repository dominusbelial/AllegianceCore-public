# Other ships are drawn where they really are (SC1)

## What a player sees

**On an internet connection, other ships are now drawn much closer to where the server has them.** Before, each of them was
drawn late by the time its data took to arrive.

| Delay one way (ping is about twice that) | Middle error before | now | Shots that hit before | now |
|---|---:|---:|---:|---:|
| 0 ms | 0.6 m | 0.3 m | 18 % | 27 % |
| 60 ms | 4.1 m | 0.4 m | 11 % | 21 % |
| 120 ms | 7.6 m | 0.5 m | 8 % | 17 % |
| 200 ms | 12.2 m | 0.7 m | 5 % | 12 % |

Six ships, TCP without loss, middle of 6 flights of 30 s, up to 20 ms of jitter. The hits are simulated: a player who
stands still and shoots exactly where the lead indicator points.

![Error by delay](docs/reports/SC1_assets/error-by-delay.svg)

- **Aiming.** Lead indicator, closing speed, target pick, missile camera and the autopilot's collision avoidance now use the
  ship you see. They used the last data received. With delay, 24 to 37 % of the gain in hits comes
  from that alone; at 0 ms nearly all of it.
- **Loss.** On TCP with loss, the largest hop of a ship at 60 ms and 5 % goes from 18 m to 4 m.

The same moment in the real game client, target at 206 m, 200 ms delay:

![Target at 200 ms](docs/reports/SC1_assets/target-at-200ms.png)

### What gets worse

1. **Lines that are much slower towards the server than back.** The original assumes both ways take equally long, and so does
   this. At 40 ms down and 160 ms up the middle error goes from 3.0 m to 3.1 m on TCP and to 3.5 m on UDP. In every other
   uneven case tried, the new way is better. **This is the "worse in a real case" the brief asked to be told about.** I
   added no switch.
2. **Turns snap harder on slow lines.** You learn of a turn exactly as late as before. When you do, the ship jumps to where it
   should be by now. In the turn I looked at (200 ms), the nose jumped by 30 degrees where it used to jump by 17 and then lag
   behind. Without loss at 200 ms the largest hop in one frame grows from 3.3 to 3.8 m with 6 ships, and from 4.0 to 5.7 m with 16.
   The original does the same.

![Uneven lines](docs/reports/SC1_assets/uneven-lines.svg)

## All settings

Middle error in metres, before → now. Full tables: run the tool (below).

| Line | 2 ships | 6 ships | 16 ships |
|---|---|---|---|
| TCP 0 ms, 0 % | 0.5 → 0.2 | 0.6 → 0.3 | 0.7 → 0.3 |
| TCP 0 ms, 1 % | 0.5 → 0.5 | 0.6 → 0.5 | 0.7 → 0.6 |
| TCP 0 ms, 5 % | 0.6 → 0.4 | 0.7 → 0.5 | 0.8 → 0.5 |
| TCP 60 ms, 0 % | 4.1 → 0.3 | 4.1 → 0.4 | 4.0 → 0.4 |
| TCP 60 ms, 1 % | 4.1 → 0.9 | 4.1 → 0.4 | 4.0 → 1.1 |
| TCP 60 ms, 5 % | 4.1 → 0.5 | 4.2 → 0.7 | 4.2 → 0.6 |
| TCP 120 ms, 0 % | 7.6 → 0.4 | 7.6 → 0.5 | 7.4 → 0.6 |
| TCP 120 ms, 1 % | 7.5 → 0.4 | 7.6 → 0.5 | 7.4 → 0.7 |
| TCP 120 ms, 5 % | 7.8 → 1.0 | 7.9 → 1.2 | 7.9 → 1.4 |
| TCP 200 ms, 0 % | 12.2 → 0.7 | 12.2 → 0.7 | 11.8 → 0.8 |
| TCP 200 ms, 1 % | 12.2 → 1.2 | 12.3 → 1.2 | 11.9 → 1.7 |
| TCP 200 ms, 5 % | 13.8 → 1.6 | 13.3 → 1.9 | 13.8 → 2.3 |
| UDP 0 ms, 0 % | 0.5 → 0.4 | 0.6 → 0.4 | 0.7 → 0.5 |
| UDP 0 ms, 1 % | 0.6 → 0.2 | 0.6 → 0.4 | 0.7 → 0.4 |
| UDP 0 ms, 5 % | 0.5 → 0.6 | 0.6 → 0.6 | 0.7 → 0.8 |
| UDP 60 ms, 0 % | 4.1 → 0.4 | 4.1 → 0.4 | 4.0 → 0.5 |
| UDP 60 ms, 1 % | 4.1 → 0.3 | 4.1 → 0.5 | 4.0 → 0.5 |
| UDP 60 ms, 5 % | 4.1 → 0.2 | 4.1 → 0.5 | 4.0 → 0.5 |
| UDP 120 ms, 0 % | 7.6 → 0.3 | 7.5 → 0.5 | 7.4 → 0.5 |
| UDP 120 ms, 1 % | 7.6 → 0.7 | 7.6 → 0.6 | 7.4 → 0.8 |
| UDP 120 ms, 5 % | 7.7 → 0.4 | 7.5 → 0.7 | 7.3 → 0.6 |
| UDP 200 ms, 0 % | 12.3 → 0.6 | 12.2 → 0.7 | 11.8 → 0.7 |
| UDP 200 ms, 1 % | 12.3 → 0.7 | 12.2 → 0.8 | 11.8 → 1.0 |
| UDP 200 ms, 5 % | 12.2 → 1.0 | 12.2 → 1.9 | 11.8 → 1.3 |

- At 0 ms the picture is closer to the server without loss. With 5 % loss on UDP it is about equal (at most 0.1 m worse).
- The remaining error with loss comes from the clock: a ping that has to be sent again looks like a long way.
- "Before" was measured with the old program and again as a method of the new one. They agree exactly for 2 ships and within
  0.04 m on average for 6 and 16.
- The real client draws the ships where the lab says: 11,520 positions at 1920x1080, none more than 5 cm apart. In the small
  window 33 of 5,760 were, by 0.7 m at most.

To repeat: `ma038-delay-comparison compare --ships 6 --flights 6 --seconds 30`, and `--uneven`.

## How it works now

Paths of the original are below `Allegiance/src/`.

**One clock** (`ClientWorld.ServerClock`, class `OwnShipServerClock`). It follows the original's formula: server stamp plus half
the round trip, one eighth for a slower answer than usual, one half for a better one (`clintlib/appmsg.cpp:393-441`,
`clintlib/clintlib.h:860-869`). The client used to send no time with its ping, so it never knew the round trip. It fills in that
field now, as the original does (`clintlib/clintlib.cpp:2047-2085`). The server returned the field all along, so server and wire
format are unchanged. The clock is cleared for a new connection (`clintlib/clintlib.cpp:1443`), not for a new match.

Four things differ from the original, because this port's server differs:

| What | Why |
|---|---|
| `ServerTickClock` turns a tick number into a time | The original puts the time on a pose; this server puts its tick number |
| Half a tick is taken off the round trip | This server answers pings once a tick (20 a second). Without this, 0 ms was slightly worse than before |
| The clock may not leave the range the last answer proves possible | This server's clock can fall behind or pause. The original's is the wall clock |
| Until the first answer, ships are drawn from arrival as before | The original has no clock at all then |

**Other ships** fly forward from the time the server took the pose (`Igc/shipIGC.cpp:3104-3137, 3214-3237, 3244-3297`). More than
1.5 s off, a batch pose is ignored and a single one is taken as it is, both as in the original. An older pose that arrives late
no longer pulls a ship back.

**No common jump.** A clock correction moves no ship until that ship's next update, as in the original.

| Message | Counts from |
|---|---|
| Batch, single update, arrival, sector change, reset, station ripcord | the server's time |
| Pod after an ejection | arrival: the message has no time (`clintlib/appmsg.cpp:170-242`) |

**When it came or when it was true.** `LatestArrivalTime` still means "when it came". Staleness, placing a ship, the stall
watchdog and the age checks of the bots want exactly that, and are unchanged. Only the drawn ship moved to "when it was true".

### Who else uses the clock

| Who | What changes |
|---|---|
| Our own ship and turret | Their reports carry the right time. They were stamped too early by the way down, so the server saw them as older than they were |
| Shots (tracers) | Start at the server's time of the shot, beside the ship that fired |
| Rocks, treasures, chaff | Spin and drift are no longer late by the delay |
| Match countdown | Same clock once measured |
| Miners, drones, constructors | Are ships, so the same as other ships |
| Buoys | Do not move |

### Not changed, different from the original

- **Missiles** are drawn from the server's position stream, which has no time in it. They stay late by the delay. The original
  flies them itself (`clintlib/appmsg.cpp:1584`). A fix needs the wire format, which was out of scope.
- **Turrets of other ships** keep the last direction received. The original turns them on (`Igc/shipIGC.cpp:3299-3345`).
- **Mines and probes: a server fault found on the way.** The server sends a tick number where the client expects milliseconds
  (`Server.Combat.cs:715`, `Server.FireAudience.cs:294`, `Server.Lobby.cs:6082`). Their age is wrong on the client. It was so
  before; the server was out of scope.

## Bots

**Nothing changes for bots.** The brief expected better positions for them. The code says otherwise: bots do not draw ships and
decide from the last data received (`ReckonRemotes` is off). Only the clock of a bot in a turret changed. Four matches of 15
minutes (three 5v5, one 15v15) with each build:

| | Shots | Hits | Hit rate | Ships shot down |
|---|---:|---:|---:|---:|
| Before | 97,027 | 53,301 | 54.9 % | 323 |
| Now | 94,993 | 51,157 | 53.9 % | 311 |

Single matches went both ways (one 5v5 from 48 % to 55 %, the 15v15 from 56 % to 51 %). Bot matches never repeat exactly, so
this shows no large change, not that there is none. Shots were counted by a temporary change that is not in the tree.

## Options and recordings

- `visuals.remoteTimeline` (still off) now survives a new session, a cancelled quick play and a recording. The Hermite drawing
  option had the same fault and got the same fix. No other option of this kind was found.
- **Old recordings** look exactly as they did: they contain no round trip, so ships are drawn from arrival. Game state is the same.
- **New recordings** keep the round trip and play as the match was seen. The computer's own clock is not written to the file.

## Cost

Drawing 60 ships takes about 8 microseconds more per frame, because each is flown a little further. Memory use is the same. The
brief names "P1001's budget tests" for this; P1001 is the bots' civilization commander and has no such test, so I measured it
directly and added a test that drawing allocates nothing.

## Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 265 built |
| New tests, 3 times alone | 32 of 32 each time (23 clock and ships, 5 game client, 4 lab) |
| One fast suite | 20,314 passed, **8 failed** |
| Live tests of the areas touched | ten-minute human flight, turrets, recordings, own ship, quick play: all pass |
| Parity files, glossary links | valid |

Of the 8 failures, **2 were mine** (`P974ConnectingUiTests`: the test builds a bare game without visual options). I fixed the test
setup; it passes 3 of 3. `P1093SkirmishStopTests` (Live) had the same gap and passes too. I did not run the whole suite again after
that. The other 6 are in `docs/TEST_FLAKES.md` already: 4 pass 3 of 3 alone, 2 are the known picture difference of this machine.

Two Live groups fail without my doing: `P922TargetMaterialTests` fails the same way on the unchanged base, and four
`P900FleetRecoveryLiveTests` have the known missing-assembly fault. I did not run the complete Live tier or the training gate;
no training code changed.

Pictures were looked at in the real client with software rendering: 1920x1080 with the Modern HUD (before and now) and 1024x600
with the Classic HUD, at 0, 60 and 200 ms with two and six ships.

## What still needs a person

1. **Fly it at 60 to 200 ms** and say how it feels, above all when others turn hard. I measured and looked at pictures only.
2. **Decide about lines with a slow upload** (point 1 under "What gets worse"). My advice is to keep it: it is the original's
   behaviour, the loss is small, and every other line gains.
3. **The mine and probe fault on the server** needs its own task.
4. The blind clips of MA038 show the old default. They need to be made again before pilots judge the timeline option.

Smaller notes: the plan's P9 section does not mention that ships were drawn from arrival. `docs/reports/SC1_assets/` already held
files of an older task with the same name; they are untouched.
