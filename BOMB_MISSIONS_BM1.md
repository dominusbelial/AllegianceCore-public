# BM1: bomb missions, ordered by the commander

2026-12-26. The commander of a side, AI or person, sends one pilot with a team against one enemy base.

**Please try one whole run first.** The one real match allowed after the change found two faults (a miner was suggested as leader; the bots
missed that a leader had been shot down). Both are repaired and tested, but no full match has run since. See "Proof".

## What the player sees and does

**The AI commands your side.** You read one chat line, "Bomb run on Garrison: Mad Wolf_bot leads.", and hear the leader answer. The leader
takes a bomber, waits for gunners and wing, and flies.

**You command** (menu "Commander: You", or after Alt+E). A small popup opens at the left edge:

    BOMB RUN on Garrison - 7 s
      me - flying
      Lone Nomad - docked
    > Mad Wolf_bot - docked in a bomber
      Silver Rider_bot - docked, you pay $450
    Alt + R: Mad Wolf_bot leads
    Alt + N: next pilot   Alt + X: not now

| You do | What happens |
|---|---|
| nothing | after 10 seconds the marked pilot is assigned |
| Alt+N, or a click on a pilot | that pilot is marked, and the 10 seconds begin again |
| Alt+R | assigned at once |
| Alt+X | no question for two minutes |
| Alt+R while no popup is open | the same popup without a countdown; if there can be no run, a line says why |

- Flying goes on. The popup takes only these three key combinations; Alt+N and Alt+X only while it is open. All three can be changed in the key map.
- It works in flight, in the hangar, on the map and while you type. Clicks count only where the pointer is free anyway.
- With the HUD hidden (Ctrl+F1) it is not drawn, but the time still runs and the pilot is assigned.
- "You pay $450": the pilot lacks that much for a bomber. It goes from your purse to theirs with the order.
- If the pilot refuses, is shot down before launching or gets no bomber, the next one is suggested with a new countdown.

**You are chosen.** The order appears as every order does, with the line "You are asked to lead the bomb run on Garrison. Accept: Home, refuse:
End." (it names your own keys). After accepting: "You lead the bomb run on Garrison. Your team gathers outside."

**Switch it off:** Options, Game, "Bomb run proposals". It is on by default and does nothing unless you command. Alt+R still works.

## The rules

**When**

| | Value | Why |
|---|---|---|
| Needed | a known enemy base the side can reach, a pilot who can lead, no open mission, the bots' truce on bases over (8 minutes) | from the brief |
| Which base | the nearest by sectors | shortest way for a slow bomber |
| Time to accept | 18 s | the server takes an order back after 15 s (`WinTrek/WinTrek.cpp:10583`), plus the way |
| Time until launch | 180 s | buying, up to 60 s for the team, and a way home |
| Time in flight | 480 s | in the match before, bombers were often out for 100 to 300 s, some longer |
| Pause after a run | 60 s | a new team can be at home again; no run follows directly on another |
| After "not now" | 120 s | twice the pause |

A run ends when the bomber is lost, the base falls, the leader refuses, gives up, leaves or gets no bomber, or the time is up.
If all pilots have failed once, they are asked again after a minute.

**Who leads when nobody chooses** (within a row, the lower ship number)

| Order | Pilot |
|---|---|
| 1 | docked bot that sits in a bomber |
| 2 | other docked bot that can buy one |
| 3 | bot flying a bomber that is not damaged below 60 % |
| 4 | person in a bomber |
| 5 | person docked |
| 6 | person flying another ship |
| never | anyone within 2,500 m of a visible enemy, in a pod or in a turret; the commander's seat; miners and builders |

The AI asks a person only when no bot could lead for 60 seconds. The popup suggests a person only when no bot can lead.

**The leader's team**

| | 200 a side | 60 a side | 5 a side |
|---|---|---|---|
| Escorts | 10 | 3 | 1 |
| Nanite pilots | 4 | 2 | 1 |
| Bombers together | 8 | 3 | 2 |

Gunners come as called today. Order: the mission's leader, then other persons, then bots. Without an open mission everything is as before.

## Design

1. **No new message.** The order is native's attack order to one ship. Once accepted, the server tells the whole side
   (`FedSrv/FedSrv.CPP:13695-13732`).
2. **That alone was not enough:** bots accept attack orders all the time, and nobody could tell a mission from them. So the chat line, which the
   brief wants anyway, carries the leader in the target field every chat already has. Line plus accepted order make the mission.
3. **One reader for all.** `BombMissions.cs` reads the mission from what every client of the side receives. Both bot programs and the
   player's game use it, and also share the table of leaders and the choice of the base.
4. **The bots' part** is in `BotManager.BombMissions.cs`. The leader waits in the same `WaitForTeamMates` as the AI pilot, and attacks with the
   AI pilot's code.
5. **The player's part:** `Game1.BombRun.cs` (keys, clock, order, drawing) and `BombRunPopup.cs` (the list, without any game). The bots'
   commander stays parked, as in AC1.
6. **Left out:** the daily challenge and starts with a fixed seed, so that scores stay comparable; the browser; dedicated servers, because their bot
   programs must be started with `bomb_missions` and the game cannot know their truce. In a LAN skirmish you host, a friend can lead.
   That case is not tested with two real players.

## Proof

**Tests: 59 new, passed three times alone.** They cover the rules above, the countdown in every case the brief names, programs that agree on
leader and order of teams, and keys and mouse. One runs a small real battle: the AI orders, the leader answers and flies a bomber, is shot down, and
bots and person both see the end. The places and sizes in both styles are checked by pictures, not by a test.

**The matches:** 60 a side, 14 minutes, same map, everything unlocked, player commands side 0 from the hangar, AI commands side 1.

| Time after the change | |
|---|---|
| 480 s | truce over. Side 1: the AI orders a docked bomber; it says yes and waits |
| 480 s | side 0: the popup opens |
| 487 s | side 1's leader launches with 2 of 2 gunners; 30 s later 19 others and 3 bombers are near |
| 490 s | nothing pressed: assigned. **Fault: ship 8096 is a miner**; it never answers |
| 508 s | counted as refused; the next popup opens |
| 512 s | "next pilot" and "assign" (by the test program): Black_Ghost_bot, already flying a bomber, leads |
| 596 s | that leader is shot down without having reached a base; the player's game ends the run. **Fault: the bots do not notice** |
| 656 s | after the pause the next popup opens |
| 666 s | nothing pressed: Star_Python_bot leads, also already in flight. By the end (840 s) it had not reached the enemy's sector |
| end | side 1's leader is still out: came within 755 m of the base and did 2,500 damage |

| | Before | After |
|---|---|---|
| Kills, side 0 / side 1 | 182 / 173 | 171 / 159 |
| Damage to bases, side 0 / side 1 | 3,960 / 569 | 4,125 / 3,389 |
| Bombers launched, side 0 / side 1 | 16 / 43 | 19 / 37 |
| Bombers within 6,000 m of a base | 6 / 37 | 4 / 34 |

**Two matches prove little.** Kills are 7 % lower, base damage is higher; both can be chance. The "after" match also still had the two faults.

**Not seen:**
- a full match with the repaired code
- a base destroyed by a mission
- a person leading a run
- more than one run by the AI: its first lasted to the end
- a match of 200 against 200
- a steady sequence of runs: the truce leaves only six minutes of a 14-minute match

**Repaired after the match**
- Miners and builders are no pilots.
- A loss is read from the leader's count of deaths. A leader has a new bomber within a second, and the bots look only once a second.
- The AI's line used the bot's login name (`mcp-w2-...`); it now uses the name shown in the game.
- If every pilot had failed once, nobody was asked again.

**Pictures,** all twenty looked at, in `.scratch/hud/` (not in git): `popup_`, `with_pilot_`, `by_hand_` and `hud_hidden_`, each as
`classic` and `modern`, `1280x720` and `3840x2160`; `hangar_` and `hangar_map_` in both styles at 1280x720. They lie over a recorded battle,
the hangar over a small real one. The popup is clear of the lines above it, the chat, the gauges, the weapon line and the sector map.
**In the hangar it covers the small screen at the top left while it is open.** No picture shows a target panel or the large map (`hangar_map_` came out like the hangar:
the game does not draw the large map there).

**Gate.** Solution, browser and touched tools: 0 warnings, 0 errors. One fast suite: 54 cases failed.

| Cases | What | Now |
|---|---|---|
| 44 | mine: the mouse filter crashed in tests that have no window | repaired |
| 1 | mine: the new keys overfilled the second help page; they now stand under TARGETING / AUTOPILOT | repaired, limits unchanged |
| 1 | mine: a new test was not marked as skippable without artwork | repaired |
| 1 | `MA034EarlyStrikeTests` pins the bots' start call word for word. It now contains the bomb missions, so **I changed that expected text** | passes |
| 5 | `P1091` (2) and `P1098` (3): known picture mismatches in `docs/TEST_FLAKES.md`, same checksums | unchanged |
| 1 | `P1100` classic: known in `docs/TEST_FLAKES.md`, same place in the text | passed alone |
| 1 | `AsteroidExportTests`: a rock's turn out of range; not in the list with this message | passed alone 3 of 3 |

The tests of all touched parts ran again afterwards and passed. The whole suite was not run a second time, because the brief allows one.
An earlier "before" match was stopped after about four minutes, because I had started it with settings players do not have.

To repeat: `tools/bm1-bomb-missions-proof` (the first lines of `Program.cs` say how; `--hud` and `--hangar` make the pictures).

## What a person has to try

1. Command a skirmish past minute 8 and leave the popup alone. Does the chosen bot buy, wait and fly with its team?
2. Choose "me". Is the team there when you come out, and does it stay with you?
3. Let a friend join your LAN skirmish and choose them. Do they understand the order?
4. Let the popup come up in a dogfight. Is it readable, and are Alt+R, Alt+N and Alt+X comfortable?
5. Play 30 minutes under the AI. Do the runs come too often or too seldom? The numbers are at the top of `BombMissions.cs`.
6. Listen to the leader's answer; this machine has no sound.

## Where the brief is wrong or not exact

- **"What a person's bomber gets today: escorts, nanite pilots, wing."** By default a person's bomber gets only gunners; the rest needs
  `ALLEGIANCE_BOMBER_TEAMS` and `ALLEGIANCE_BOMBER_WING`. The mission's leader now has a team without them.
- **"Every bot program sees the accepted command, so all can agree."** They see it, but not that it is a mission (Design, 2).
- **"Says Affirmative as bots do."** Bots pick one of five answers ("Affirmative!", "Roger."...); so does the leader.
- **"Keys only active while the popup is open"** and "a key opens it" cannot both hold for one key. Alt+R does both jobs, the others only the first.

## Noticed, not changed

- If the AI pilot flies your ship and you are chosen while in another ship, it follows the order in that ship. The run ends after three minutes as "no bomber".
- The popup counts the truce from when your game saw the match start, so it can be a few seconds off the bots' own clock.
- When a leader is lost within a second of launching, the bots may call it "no bomber" and the player's game "bomber lost". Both end the run.
