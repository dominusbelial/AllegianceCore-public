# MA045A: engine and weapon damage by where the shot lands

2026-12-24. A prototype behind the ruleset `modern-1`: skirmish only, off by default. Rules and server are done; the display and
the bots' behaviour are MA045B. The rules on one page: [docs/PART_DAMAGE_RULES.md](docs/PART_DAMAGE_RULES.md).

## What a player will feel

**Without `modern-1`: nothing.** The game plays and sends exactly what it did before.

**With `modern-1`:**

- **Shots into your tail make you slower**, in four steps, down to half speed. You still turn as well as before, and the
  afterburner still pushes fully, so you can break away while the fuel lasts.
- **Shots near a gun can silence it.** One gun at most, and never your last one. A scout with one gun keeps it.
- **A nanite, a launch from a base that repairs, a hull powerup or a new ship fixes it.** Waiting does not.
- **Your shield protects the parts.** Until it is down, no part is hurt.
- **Blasts, mines and collisions hurt no part.** Only aimed guns and missiles do.
- **The enemy is told nothing.** They can only notice that you are slow.

**There is no display yet.** A pilot feels slow, or misses a gun, and nothing on the screen says why. Judge the feel only after
MA045B, or with this in mind.

To try it: start the client with `ALLEGIANCE_SKIRMISH_RULESET=modern-1` and play a local skirmish.

## Three choices for the owner

| Choice | My pick | Why | If it feels wrong |
| --- | --- | --- | --- |
| 1. How slow without engines? | Half speed | A bomber still gets home; the hit still matters | 60 to 70 % if a hurt ship feels dead |
| 2. How much does a part take? | Engines 9 % of the hull per step, a gun 12 % | Engines and guns fail sometimes, not always | **Look at the light interceptor first** (below): it loses its engines most easily |
| 3. Do parts heal with time? | No | Otherwise hiding beats a medic | A slow repair, if pilots feel stuck far from home |

## The numbers

### Shooting range

300 fights per row, Fighter/Bombers shooting until the ship dies. I adjusted the amounts once: **an engine step from 7 % to 9 %**,
because a bomber shot from behind nearly always ended at the floor. The gun amount stayed at 12 %.

| Ship | Shot from | Dies after | Engines hurt first: 7 % → 9 % | At the floor: 7 % → 9 % | A gun offline |
| --- | --- | ---: | ---: | ---: | ---: |
| Scout | all sides | 3.9 s | 5 → 1 % | 0 → 0 % | 0 % (one gun) |
| Scout | behind | 3.9 s | 28 → 3 % | 0 → 0 % | 0 % |
| Light interceptor | all sides | 6.9 s | 78 % | 39 % | 11 % |
| Light interceptor | behind | 6.9 s | 97 % | 85 % | 0 % |
| Fighter/Bomber | all sides | 7.0 s | 47 → 47 % | 16 → 12 % | 17 % |
| Fighter/Bomber | behind | 7.1 s | 85 → 85 % | 55 → 42 % | 6 % |
| Bomber | all sides | 7.7 s | 64 → 64 % | 25 → 4 % | 60 % |
| Bomber | behind | 8.2 s | 98 → 98 % | 84 → 62 % | 39 % |
| Devastator | all sides | 17.1 s | 70 → 57 % | 0 → 0 % | 0 % (one mount has a point) |
| Devastator | behind | 20.1 s | 100 → 98 % | 17 → 4 % | 0 % |

- **When:** on a fighter or bomber the first step comes after 4 to 5 s of a 7 to 8 s fight, on a Devastator after about 15 s.
- **The adjustment cost the scout:** its engines now almost never fail before it dies.
- **The light interceptor was measured only afterwards**, because the bot match pointed at it. It has no 7 % value.
- Full tables, also from the front, with times: [before](docs/reports/MA045_assets/range-before.md),
  [after](docs/reports/MA045_assets/range-after.md).

### Bot matches

16 against 16 bots, 15 minutes each, two at a time, with the final amounts.

| | 60 kills to win, off | 60 kills, `modern-1` | 10 kills to win, off | 10 kills, `modern-1` |
| --- | ---: | ---: | ---: | ---: |
| Matches ended in 15 minutes | 0 | 0 | 1 | 2 |
| Ships lost | 30 | 41 | 29 | 32 |
| Ships whose engines were hurt | 0 | 28 | 0 | 16 |
| … down to the floor | 0 | 18 | 0 | 7 |
| Ships with a gun offline | 0 | 7 | 0 | 8 |
| Lost ships that were still slow | 0 | 25 | 0 | 13 |

**Matches still end**, and the next one starts. The first pair could not show it, because 60 kills are out of reach in 15 minutes, so
I ran a second pair to 10 kills. Light interceptors suffer most: 12 of the 13 lost in the first `modern-1` match had hurt engines.
[Raw results](docs/reports/MA045_assets/bot-matches.txt).

**The bots do not know the rule.** A bot with half its engines goes on fighting instead of flying home, and most hurt ships
were still slow when they died. So these matches say how often parts fail, not whether the rule is good.
**One match per setting proves nothing about balance:** more ships were lost with the ruleset on, but the two matches also took
different courses.

### Which ships have parts

223 of the 447 hull types ([list](docs/reports/MA045_assets/hulls.txt)). The others have no gun mount (148), have engines and guns
too close together (42) or a model that names no engine (34). Common ships are among them: four of the
Bombers, three Devastators, one Fighter/Bomber, the Interceptor and one light interceptor, depending on the race's model. So **two
ships of the same class can follow different rules**.

## How it works

- **Where:** the contact point of MA043's hit log is used again; there is no second collision test. Engines come from the
  "thrust" frames of the ship model (native draws the glow there, `Allegiance/src/effect/thinggeo.cpp:1426-1443`), guns from the
  collision file (`hullTypeIGC.cpp:89-136`). A hit counts within 30 % of the ship's radius.
- **Speed:** native derives drag from thrust (`shipIGC.cpp:2930-2934`), so less thrust alone would leave the top speed as it is.
  The rule limits only what the engine pushes, and top speed falls with it.
- **Server and client:** the server decides. It tells the pilot and gunners with a new message, `PART_DAMAGE_UPDATE` (225, 8
  bytes), only on a change. The client flies the same step with the same number. The server's speed check follows, after 1.5 s
  for poses already on their way.
- **Guns:** the server does not fire an offline mount, and the client draws no shots from it.
- **State hash and recordings** contain the parts only with the ruleset on.
- **Without ship models** the server starts and logs that part damage is off for those hulls.
- **Refused:** a server with a `lobby`, and a game hosted for others from the menu.
- **Pods, miners, constructors and other drones** have no part damage.

## Where the plan or the brief did not match the code

- **`HULL_PARTS_MA044B.md` and its tools are not in this tree** or on any branch here. I worked the points out again. My count is 265
  hulls with both points and 223 usable, not 252 of 295.
- **P6 cited the sector edge as ramming** (`shipIGC.cpp:393-405`). Ramming is at `:807`, `:977`, `:1172` and `:1181`; the plan is corrected.
- **Ramming does have a contact point in the port.** It still does not count: nobody aims a collision.
- **Not every station repairs.** Refineries, teleporters and platforms do not repair a hull, so they do not repair parts.

## Gate results

| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 270 tools, 0 warnings |
| New tests, 3 times alone | 40 of 40 each time (36 server and rules, 4 client) |
| Fast suite, once | 20,602 cases, **4 failed**, 9 not executed; all four are in the flake ledger (below) |
| P928 goldens, 3 times | 10 of 10 each time |
| Damage, shield, nanite and hit log tests | 280 of 281; the one failure is an old race (below) |
| Handshake, state hash, replay and flight goldens | 158 of 158 |
| **Same bytes as before, ruleset off** | the state-hash scenario ran 40 times on the base commit and 40 times on this tree: same packets, same world, same 6,944 tick hashes |
| Config check, glossary links, port additions, parity | clean |

**Fast suite failures:** `P1091HudOverlapTests` at 1920 in both styles (known picture mismatch, same hashes, also fails alone),
`P975…MalformedLogonAck…` and `NpcPilotTypeGateLiveTests.Non_miner_idle_npc…` (both pass 3 of 3 alone). 17 tests were over the time limit,
none of them new.

**The old race:** `MA043HitLocationTests.Tick_hashes_and_published_packets…` sometimes sees different packets when it runs beside
other tests. I repeated the same group of tests 12 times on the base commit and 12 times here: it failed twice on each. Alone it
passes. I did not look for the cause.

**Changed on purpose:** one MA042 test used `modern-1` as an example of an unknown name; it now uses `modern-2`. The recording
layout list has a new line for message 225.

**Not run:** the training gate (`tools/run-training-tests.sh`), because no lesson changed. Nothing was checked by eye in the game: there is
nothing new to see yet, and no person has flown it.

## What MA045B needs

1. **The display, in Classic and Modern.** `ClientWorld.PartDamage` holds `EngineStep` (0 to 4) and `OfflineMount` (-1 = none) for your
   own ship. Put the reading into the shared HUD model. The weapon list should mark the offline gun; a sound or a line when a part
   fails and when it is repaired.
2. **The gauge for top speed** should show the lowered maximum: `PartDamage.EngineShare(ship)`.
3. **Bots:** fly home or call a nanite at step 2 or worse, and choose another target or retreat with a gun offline. Medics should also heal a
   ship whose hull is full but whose parts are not; the server already repairs it.
4. **Teammates cannot see each other's part damage**, so a human medic does not know whom to heal. Telling the team needs a wider message.
5. **Autopilot and "time to arrive"** still reckon with the full speed, except the docking approach, which already brakes with the weak engines.
6. **Before the owner judges it:** look at the light interceptor, then at the 42 hulls that are left out because their parts are too close.
