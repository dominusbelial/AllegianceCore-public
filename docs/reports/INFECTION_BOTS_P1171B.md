# P1171b: bots that understand infection

2026-12-24. Bot driver only (`tools/allegiance-mcp`), only in zombie games. No server rule, no new message, no HUD change. Nothing is committed.

## What a player meets in the game

- **Your AI wingmen look after themselves.** One that is half infected or more, and no longer under heavy fire, leaves the fight, docks, is
  cured and comes back. It waits in the dock while an enemy is close outside, for 20 seconds at most.
- **Under fire they usually fight on.** About four Lance hits fill half a meter and about two seconds fill all of it, so a wingman who is
  still being shot at would not get away. This is the most common outcome by far (14 of 16 decisions).
- **The hive finishes what it began.** Hit you once with a Lance and hive bots nearby may come after you. They then use only their Lances and
  keep other guns and missiles back, because a dead pilot does not join the hive.
- **The hive spreads out.** When you are nearly full, two hive bots stay on you and the others look for somebody else.
- **You can shake them off.** A hive bot gives up when it has not seen you for 5 seconds, when no hit landed for 20, or after 12 seconds near your
  base. For the next 30 seconds you are an ordinary enemy to it: it may still fight you, but it does not hunt you. It does not follow you into another sector to finish an infection.
- **Hive bots do not chase AI wingmen for infection.** Those never convert, so the hive simply shoots them down.
- **Easy hive bots miss with Lances too.** Their aim wanders around you. Difficulty does not change the infection rule.

## The matches

Four zombie matches of 10 minutes on the prototype crystal core (placeholder art), two at a time. The scripted humans are bot
pilots that log in without the bot secret, so the server and the hive treat them as people. They play the same way in all four.

| | 1 human, on | 1 human, off | 3 humans, on | 3 humans, off |
| --- | --- | --- | --- | --- |
| Infections begun | 10 | 11 | 12 | 15 |
| Filled | 5 | 6 | 10 | 11 |
| of these, people converted | 1 | 1 | 5 | 5 |
| Cured by docking | 1 | 0 | 1 | 1 |
| Destroyed before full | 3 | 4 | 0 | 2 |
| First hit to full, median | 1.7 s | 2.3 s | 2.3 s | 1.9 s |
| First hit to full, range | 1.3 to 2.3 s | 1.5 to 6.2 s | 0.9 to 8.2 s | 1.2 to 2.4 s |
| Kills, humans : hive | 8 : 8 | 6 : 10 | 4 : 10 | 6 : 13 |
| Won | nobody, time ran out | nobody, time ran out | nobody, time ran out | nobody, time ran out |
| Bots that broke off / were cured | 1 / 1 | | 1 / 1 | |
| Chases begun / filled / given up | 1 / 1 / 0 | | 4 / 4 / 0 | |

The rest of the infections faded, or ended when the pilot left the ship.

**These are trends at most.** One match per column is far too few to say that the change makes either side stronger, and the table does not show that it
does. What it does show:

- The behaviour works in real matches: both bots that broke off were cured, and all five chases ended with a converted pilot.
- **Docking rarely gets a chance**, because a meter fills in about two seconds. That is a matter of the Lance and the meter, so of P1186.
- With one human the hive has nobody left to chase after the first conversion.

**One normal match before and after** (stock core, five a side, same seed, 6 minutes): the same first 12 finished research steps, 15 finished in both, the same scouting
pattern, kills 7 : 8 before and 8 : 9 after. No ship in space stood still for longer than 2.1 seconds in either match. No infection lines.

## How good the hive's estimate is

The server tells only the infected pilot the level. A hive bot works it out from what its own client is shown: hull hits by itself and its
teammates, the visible hull, and the time since the last hit, with the server's own rule and default numbers.

| Measured on | Error |
| --- | --- |
| The victims filled in the matches, at last sight (4 pilots) | none: 97, 96, 92 and 84 %, the same as the server's last reading |
| 1,000 made-up fights of 1 to 10 seconds, all guns are Lances | 0.3 points on average, 0.9 at worst |
| The same, half the shots from another gun | 8 points on average, 9 in 10 within 18, 45 at worst |

- **Mixed guns make it worse**, because a hit does not say which gun it came from. The hive bots in these matches carried Lances only.
- It is too low for ships that were infected out of its sight, and for a host who changed the meter's numbers.
- A missile that lands together with a Lance hit counted as infection at first. The estimate is now limited to what one Lance shot can take off that hull.

**No secret knowledge.** Each bot's zombie state is filled from its own connection. One test gives the same process a victim that knows it is at 95 % and
checks that the hive bot decides exactly as if it did not. Another checks that no code outside the bot's own infection reads a meter.

## Who is a bot

The server already sends its logged-in bots the list of bot ships in a Humans vs AI game (`BOT_LOGINS`, 224). Without that list a hive bot goes by the
callsign (`mcp-…`), which every player can read too. An AI pilot under a human-looking name is then taken for a person.

## Choices

- **Break off:** at 50 % or more, unless docking does not cure (an infection brought back after quitting, P1168b), no friendly station can be reached, or the last
  two seconds of fire, continued for four more, would destroy the ship or fill the meter. Once on the way, the bot keeps going.
- **Strikes:** a bot on a strike that has left, or sent to a place, also needs to have been infected for three seconds. An order to attack a ship is an ordinary fight.
- **Orders and chases:** a hive bot ordered after one ship chases only that ship. Strikes and base defence come before a chase.
- **Missiles** stay on the rail against a person who can still be filled, also while their shield is up. In a trial they landed just after the first Lance hit and
  took the hull the meter needed. The other guns do help against a shield.
- **Lances alone:** mixed loadouts use the single-weapon trigger, as native does (`Allegiance/src/Igc/weaponIGC.h:236-254`). Everything else here is port-only and has no native rule.
- **Switch:** `ALLEGIANCE_BOT_INFECTION=0` turns all of it off. `ALLEGIANCE_BOT_INFECTING_PARTS` names the infecting guns (default `1010`),
  because the server does not send them.
- **Outside zombie games** the new state does not exist. A test compares 40 decisions of the same fight, controls included, with and without the feature.
- **The plan** has no entry for this task in `docs/plans/MODERN_ALLEGIANCE_PLAN.md`; P1171 there is the collision mirroring. I followed the brief.

The rules are in `tools/allegiance-mcp/InfectionPolicy.cs`, the bot's side in `tools/allegiance-mcp/BotManager.Infection.cs`, and the match runner in
`tools/p1171b-infection-match/`.

## Gate

| Step | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 265 projects, 0 warnings, 0 errors |
| New tests, 3 times alone | 40 of 40 each time |
| Fast suite, once | 20,273 tests, 1,204 s: 6 failed, 9 not executed, 29 passed but over the 10 s limit |
| Port additions and glossary checkers | OK |

- **None of the 6 failures is in the test project that covers the bot driver** (2,945 passed, among them the recorded bot decisions). All 6 are in
  `docs/TEST_FLAKES.md` already.
- Two are the known P1091 HUD pictures at 1920, with the recorded hashes. I did not rerun those.
- The other four pass 3 of 3 when run singly. **Three of them run together were not stable:** in 9 runs, `Rejoined_player_accumulates_time_across_stints_in_roster`
  failed twice, and one run was aborted. I did not keep that run's output, so its cause is unknown. This change touches nothing under `src/`.
- After the suite I changed only one new test (the made-up fights first ran until the meter was full, which flattered the estimate) and how the match
  runner counts. The new tests then passed 3 times again. The table above is counted from the original match logs with the corrected count.

## What needs a person

1. **Play it.** Is a hive that stops shooting its other guns at you frightening, or too easy to escape? No person has flown against it yet.
2. **Decide the time to full (P1186).** At about two seconds, neither bots nor people have time to break off. If docking is meant to be a real choice, the Lance or the meter has to be slower.
3. **Hosts who change `zombieMode.infectingPartIds`** must set `ALLEGIANCE_BOT_INFECTING_PARTS` to the same ids. Otherwise the hive bots do not hunt.
