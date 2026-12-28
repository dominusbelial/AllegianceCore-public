# MA041 — unusual movement report

## What a player gets

Nothing to see and nothing to feel. No message, no kick, no change in flight. The person who runs a server can
now switch on a report. At the end of each match it names the players whose position the server had to correct in an
unusual way, with the numbers behind it. **"Unusual" is not an accusation:** a bad connection can look unusual too, so
the line says what the connection was like.

## How to use it

In `server.json`:

```json
"movementReport": true
```

It is off by default. At the end of a match the server console shows (real output, wrapped here):

```
[movement] match 1 player 'Brief cheat': unusual movement, mostly with no known cause.
  corrections=62 of 1132 updates (5.5%), ignored=0; size mean=6m max=7m;
  over speed=62 (up to 1.5x the limit) distance=0 travel=0; bursts=1 largest=62 in 9.2s;
  after launch=0 warp=0 collision=0 bad connection=0 no known cause=62;
  delay mean=80ms at corrections=80ms max=80ms; answer to reset mean=150ms max=150ms;
  loss not measured; silences=0 longest=0.0s
[movement] match 1: 10 players watched, 4 unusual
```

| Part | Meaning |
| --- | --- |
| corrections | How often the server refused a position and sent the ship back, out of the updates it judged |
| ignored | Updates too old, too new or outside the map. The server skips them without a correction |
| size | Distance between the server's position and the reported one |
| speed, distance, travel | Which rule was broken. One correction can break several |
| bursts | Corrections less than 2 s apart form one burst. Launch, warp and collision are left out |
| after launch, warp, collision, bad connection, no known cause | What was going on. The first that fits counts |
| delay | Round trip as the client's own clock shows it. A dishonest client can fake it |
| answer to reset | Round trip measured by the server: from a correction to the first update that knows about it. Includes up to 0.15 s of waiting for the next update |
| loss | Measured on UDP only |
| silences | Gaps of half a second or more while flying |

The line starts with "mostly with no known cause", "mostly while the connection was bad" or "partly while the
connection was bad". Read the first kind first.

**When is it unusual?** Corrections after a launch, warp or collision never count. Of the rest, one of these is enough:

- at least 10, and at least 2% of the judged updates;
- 10 in one burst;
- three jumps of 500 m or more with no known cause.

## Native and port

| | Native | Port |
| --- | --- | --- |
| Update with an old cookie | dropped (`Allegiance/src/FedSrv/FedSrv.CPP:4851-4864`) | same |
| Older than the last one | dropped (`Allegiance/src/FedSrv/fsship.cpp:1175`) | same, and one position per server tick |
| More than 1.5 s off, or outside the map | ignored (`Allegiance/src/Igc/shipIGC.cpp:3146`, `:3090-3095`) | same, but the controls still apply |
| Too far from the server's position | 20 m, fixed (`Allegiance/src/Igc/shipIGC.cpp:3180-3192`) | 20 m plus what the hull can fly in the delay, at most 1.5 s |
| Too fast | **no check** | hull limit (`src/Allegiance.Server/Server.Dispatch.cs:2665`) |
| Too much distance over time | **no check** | travel budget (`src/Allegiance.Server/Server.Dispatch.cs:2687`) |
| Correction | `SHIP_RESET` and a new cookie (`Allegiance/src/FedSrv/fsship.cpp:1193-1202`) | same |
| Record of it | a debug line per refusal (`Allegiance/src/Igc/shipIGC.cpp:3190`) | counters per connection every 10 s, never per match or name |

None of these rules changed. **The plan was incomplete here:** it described only the 20 m tolerance and the delay
allowance. I added the speed and travel checks to pillar P9.

## Are they told apart?

Simulated pilots fly the client's real own-ship code against the real server, three simulated minutes each
(`docs/reports/MA041_assets/scenarios.txt`):

| Pilot | Updates | Corrections | Unusual |
| --- | ---: | ---: | --- |
| Good line | 1200 | 0 | no |
| 600 ms round trip | 1196 | 0 | no |
| 5% loss | 1141 | 0 | no |
| 30% loss | 415 | 1 (bad connection) | no |
| Line goes quiet 2 s out of every 8 | 889 | 0 | no |
| Flies 1.5 times too fast | 1200 | 1062 | **yes** |
| Same, for 10 seconds only | 1132 | 62 | **yes** |
| Reports a legal speed but moves 1.5 times as far | 1035 | 121 | **yes** |
| Jumps 1500 m every 8 seconds | 1200 | 22 | **yes** |
| 1.5 times too fast, but turning and braking all the time | 1199 | 0 | **no** |

Tests also cover a real warp through an aleph, three rounds of docking and launching, and a pilot who keeps pushing
against a rock. That last pilot is corrected, every time with "collision" as the cause, and is not named.

**The last row is the limit of this report.** It only sees what the existing rules refuse. That pilot never went faster
than the hull allows at full speed, so nothing was refused.

**No simulated bad line was bad enough to be named.** The server's allowance absorbs them. The wording for a bad
connection is therefore proven only by a test that feeds the recorder directly.

## Cost

200 simulated players spread over the sectors, 10 of them cheating, in 50 seconds of measuring. Two servers fly the
same match in turns, one with the report and one without (`docs/reports/MA041_assets/cost.txt`):

| | Off | On |
| --- | ---: | ---: |
| Server tick, median | 3.787 ms | 3.779 ms |
| Server tick, 95th percentile | 6.573 ms | 6.679 ms |

The difference per tick has a median of 0.5 µs, which is lost in the noise. The recorder alone takes about 9 ns per
update, or 0.6 µs per tick for 200 players, and allocates nothing. **The 200v200 run is not done**; the brief keeps it
for Claude.

## Choices

- **One option, on or off.** The limits are constants in `src/Allegiance.Server/MovementReport.cs`.
- **Console, not a file.** It is one line per unusual player, next to the other end-of-match lines.
- **One extra line per match** says how many players were watched. Without it, silence could mean "nobody" or "not
  working". The brief did not ask for it.
- **A match that is cut off by a server stop** is reported too.
- **A player who reconnects under the same name** continues the same record. The time away is not a silence.
- **Pilots flown by the server** (scripted bots) have no record. Bots that fly like a client do.
- **Loss needs UDP.** Position updates are sent reliably on every transport, so a lost packet arrives late instead of
  never. TCP and WebSocket hide loss completely; there the line says "loss not measured" and the silences tell the story.
  UDP now keeps a running share of late packets per player. It changes no packet.
- **Privacy:** the line holds the player name the server already logs, cleaned the same way, and no address.
- **The Rust server refuses the option.** I added the ledger row and regenerated its config fixtures with the repo's tool.
- **Classic and Modern:** nothing on the HUD, so there are no window captures.

## Gate

SDK 10.0.405, shared machine under load from other tasks.

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 248 projects built |
| New tests (`MA041MovementReportTests`, 21 cases), alone | 21 of 21, three times |
| Live goldens (`P928AllocationTests`, `RSH04`, `RSH05`), with `P507` and `P895Udp` | 49 of 49, three times |
| Config check (`tools/rs-oracle/config/check.py`) | 109 fixtures match |
| Glossary and port-additions checks | pass |
| One Fast suite | **FAIL**: 19,400 cases, 4 failed, 9 not run; 25 slow-test warnings, none in the new tests |

**The report on and off give the same game.** Two of the new cases prove it:

- 12 pilots, most of them cheating, fly 400 ticks. The state after every tick and every packet, in the order sent, are equal.
- The 32-tick server run gives the same tick hashes and the same packets.

**The four Fast failures are all in the ledger already.** `P1091HudOverlapTests` (1920, Classic and Modern) is the known
image mismatch with the same hashes; I did not rerun it. `P994GunfireBatchTests` and `P974SessionOwnershipTests` passed
three of three alone. Recorded in `docs/TEST_FLAKES.md`.

**A mistake of mine on the way:** in an earlier version one new test failed in two of three runs. The simulated pilots
did not wait for the server's packet thread, so results varied. The lab now waits, and a test checks that the same
flight gives the same line.

**Not run:** the Rust tests, and `docker compose config`, because Docker is not installed here. The change adds no
service, port or environment variable.

## What still needs a person

1. **The 200v200 run** with the report on and off.
2. **Watch a few real matches before trusting the limits.** 10 corrections, 2% and 500 m come from simulated pilots.
   Real bad connections may be worse than mine.
3. **Decide whether the operator should also hear about ignored updates.** They are shown in the line, but never make a
   player unusual, because the server does not use those positions.
