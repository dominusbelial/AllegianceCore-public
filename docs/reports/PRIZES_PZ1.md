# PZ1: bots pick up prizes, ammunition and fuel

2026-12-26. On in every skirmish, in Humans vs AI and for your AI pilot. Off in the 200 vs 200 recording scenario and in the daily challenge.

**Result.** In a 60 vs 60 match of ten minutes bots took 46 prizes; before, they took none. Every part they accepted was one the server
allows. Ships without ammunition now leave the fight for a refill or for home. **Kills did not clearly change**, see "Proof".

## Why they took nothing

Three separate reasons:

1. No bot ever flew to a prize.
2. A bot that touched a part by chance always declined it: its connection had nothing to look parts up with, and then the answer is "no"
   (`ConnectionSession.PartOfferMount`).
3. **With empty guns a bot kept flying at the enemy and held the trigger.** The attack code never looks at ammunition; only the
   deathmatch routine went home to rearm. In the matches before the change, 21 to 47 ships had empty guns, one of them for 340 seconds.

## What they do now

| Situation | The pilot |
|---|---|
| A prize lies on its way | takes it in one approach, as with lifepods; who misses flies on |
| Low on ammunition (20 % or less) or booster fuel (under 10 %), no pack aboard | leaves its way for a refill within 2000 m, if no enemy is within 1500 m of the pilot or the refill |
| Guns empty and no missiles left | flies to a safe refill (up to 5000 m) or home, whichever is nearer; at home it buys and launches again |
| Has a pack in the hold and empty guns | opens the pack |
| Has a clearly better part in the hold (20 % or more), no enemy near | mounts it |

- **Bombers on a run (2026-12-31, asked for by the owner)** take what lies within 250 m of their line and never turn off for more: refills,
  packs, and of missiles only more of the kind they have mounted. Not with an enemy near and not in a sector with an enemy base. They
  never exchange the load they were bought with.
- **What comes first:** a fight, a bomb run and its team, escort duty, a flag, a pod, an order. Empty guns go before the bot commander's orders
  and a fight, but not before a player's order or the other duties.
- **Ammunition is only for guns that fire rounds**, fuel only for ships with a booster.
- **Parts:** an empty mount first, then the hold. Declined: repair guns for fighters, bombs, anything without use for that ship. The last
  place in the hold is kept for a pack. With a full hold even a better part is declined; the answer to an offer cannot replace a part.
- **Two pilots of a side do not go for the same prize.** Each program works it out from the ships everybody sees: who flies towards it, then
  who is nearer. A nearer mate takes over, the one with the higher number only when it is nearer by 30 m. So from one picture exactly one goes.
- **Money** goes to the pilot, as for a player. **Flags** stay a duty of their own.

**Your AI pilot** takes prizes on the way, fetches packs and opens them. It does not fly your ship home when the guns are empty and does not
exchange your parts.

**Switch:** `ALLEGIANCE_BOT_PRIZES=off` (or `on`) before the start, for every bot program. A scenario asks with `bot_prizes`.

## Proof

60 vs 60, ten minutes, `m2xspiderw`, the real skirmish with its two worker programs. The matches with and without ran side by side, so both had the
same load. The same build with the switch off is "before".

| | before | after |
|---|---|---|
| Prizes that appeared: money / refills | 24 / 53 | 30 / 41 |
| guns / launchers / other parts | 59 / 49 / 36 | 68 / 58 / 64 |
| ammunition / fuel packs | 27 / 15 | 38 / 22 |
| **Taken** | **0** | **46** |
| money / refills | 0 / 0 | 16 / 3 |
| guns / launchers / other parts | 0 / 0 / 0 | 4 / 13 / 7 |
| ammunition / fuel packs | 0 / 0 | 2 / 1 |
| Declined | 10 (6 guns, 1 launcher, 3 other parts) | 0 |
| Answers the server refused | 0 | 0 |
| Ships that had empty guns | 25 | 23 |
| Time with empty guns, all ships | 1808 s | 2215 s |
| of it with an enemy within 2500 m | 1655 s (92 %) | 1007 s (45 %) |
| Middle / longest | 34 s / 340 s | 105 s / 348 s |
| Kills, side 1 / side 2 | 70 / 89 | 90 / 108 |
| Decision pass, mean / 95 % | 2.13 / 9.6 ms | 2.19 / 10.1 ms |
| Two pilots on one prize at once | - | 3 times, each under 0.01 s |

**How to read it**

- Empty time did not fall, it changed: before, such ships stayed in the fight; now most of it is the flight home, about two minutes. It was
  begun 21 times: 5 times the ship got home, 4 times it turned to a refill, 12 times it was still flying at the end. None was shot down.
- Kills vary too much from match to match. I ran three pairs, because the first two showed faults that I repaired. Kills of both sides together:
  before 217, 179, 159; after 182, 193, 198 (the first two "after" with the faults). This shows neither better nor worse.
- 46 of 321 is a small share. Most prizes fall in fights, and a fight comes first; many pilots were under an order of the bot commander.

**Faults the matches found**, all repaired and tested: approaches of 1500 m were given up after 8 seconds; a mate who was only near
blocked a prize; from the middle of a match on, object numbers are negative and pilots did not fly to those prizes; an interrupted approach was not ended.

**Cost** of one look, measured in a debug build with 400 ships in the sector: 10 µs when nothing lies on the way, about 70 µs in the
worst case. A bot looks four times a second. A 200 vs 200 match was not run.

**Checks**

- `dotnet build AllegianceCore.slnx`: 0 warnings, 0 errors. `tools/build-tools.sh`: all 302 tool projects built.
- The new tests and their neighbours (85) three times alone: all passed each time.
- `tools/run-tests.sh --tier fast`, once: **the run ends with FAIL.** Of 22,694 cases 6 failed, and 43 went over the time limit
  (none of them mine; the machine was loaded). All six were known before this task, in `docs/TEST_FLAKES.md`:
  - Five picture tests (`P1098SkyTests` 3, `P1091HudOverlapTests` 2) also fail alone, 3 of 3. They give exactly the picture hashes
    the list already names for this kind of machine. I did not run them on the untouched base.
  - `LiveShieldRegenBroadcastTests.Stationary_ship…` passes alone, 3 of 3.
- `tools/check-glossary-links.py` and `tools/check-port-additions.py`: passed.
- Not run: the Live and Perf tiers, and `scripts/publish-guard.sh`, which checks commits; there are none.

## Native

- **Drones pick nothing up.** Only a ship whose pilot is a player or more, with a hull that can rescue, touches a treasure
  (`Igc/treasureIGC.h:86-87`). The server has a question about it in a comment: "shouldn't drones pick up treasure if they can?"
  (`FedSrv/FedSrv.CPP:13587`).
- **Pig bots** are players to the server, so they may pick up and they answer an offer like any client (`clintlib/appmsg.cpp:262-308`). Nothing
  makes them look for prizes: their hook only calls the default (`Pigs/PigSrv/Pig.cpp:2007-2011`). So all of this is a port addition.
- The answer to an offer follows native's search (`Igc/shipIGC.h:1239-1305`). A mount the hull does not have, or one with another part in it, counts as a
  hack (`FedSrv/FedSrv.CPP:6115`, `:6120`).

The server's rules, what is dropped and how long it lies there are unchanged.

## Also changed

- **The game client too:** a gun or shield from a wreck comes with amount 0, and our client ignored such a part, so it did not know about it
  and could next name the same mount again. Native adds it whatever the amount (`clintlib/appmsg.cpp:1384-1409`). Now ours does
  (`ClientWorld.FlightInterface.cs`).

## Not as the brief says

- **Development prizes:** nothing to take. Our server does not hand them out (native does, `Igc/shipIGC.h:1317-1324`), and the
  standard core has none in its treasure set. The server was not to be changed.
- **More than one match each:** three pairs instead of one, for the reason above.
- **Daily challenge:** off there, so that scores stay comparable. The brief did not mention it.

## Open

- Should the bot commander's ordinary attack orders also come before a prize on the way? They do now, as the brief says, and that costs many prizes.

Files: `tools/allegiance-mcp/PrizePolicy.cs` (what a prize is worth, who takes it), `tools/allegiance-mcp/BotManager.Prizes.cs` (the pilot), one line
in `DriveCombat`. `KeyMoments.cs` and the defence code are untouched. Tests: `tests/Allegiance.ClientCore.Tests/PZ1PrizeTests.cs`. To repeat the
match: `tools/pz1-prizes-proof`, the first lines of `Program.cs` say how.
