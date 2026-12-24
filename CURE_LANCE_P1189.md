# P1189: the Cure Lance brings converted pilots home

2026-12-23. Works in zombie games only, and those are off by default. Nothing is committed.

## What a player gets

**In a normal game: nothing changes.** The server sends the same packets as before.

**In a zombie game with the crystal core**, the human side can buy a new gun, the **Cure Lance**. It costs nothing and needs no research yet.

- Hit a converted teammate with it and their ship fills with cure, by the same rule as infection: half of the full hull, taken by this gun, fills it.
- When it is full, their ship explodes, they eject, and they are back on your side, docked in a pod. Everybody reads "ROOKIE was cured and is back home with Humans."
- The pilot being cured sees a gauge, **BEING CURED 58%**, and is warned twice. Below half it fades. Above half it stays until they dock at a hive station, which stops it.
- A cured pilot can be infected again, and cured again. One ship never carries both.
- On the hive's computer pilots, and on hive players who were never human, it is an ordinary gun. On your own uninfected teammates it does nothing special.
- No other gun cures. The Cure Lance never infects.

If the human side has no base left, or is full, the pilot loses the ship but stays with the hive. If a pilot is killed in the same tick as the cure
fills, it is an ordinary kill and they stay with the hive.

| The two Lances side by side, Classic, 1920x1080 | Modern, 800x480 |
|---|---|
| ![](docs/reports/P1189_assets/beams-classic-1920x1080.png) | ![](docs/reports/P1189_assets/beams-modern-800x480.png) |

| Past half, Modern, 1920x1080 | Almost done, Modern, 800x480 | Almost done, Classic, 800x480 |
|---|---|---|
| ![](docs/reports/P1189_assets/cure-holding-modern-1920x1080.png) | ![](docs/reports/P1189_assets/cure-critical-modern-800x480.png) | ![](docs/reports/P1189_assets/cure-critical-classic-800x480.png) |

| Just started, Classic, 800x480 | Back home |
|---|---|
| ![](docs/reports/P1189_assets/cure-rising-classic-800x480.png) | ![](docs/reports/P1189_assets/home-banner-800x480.png) |

The pictures are from the real client in a real window with software GL. The beams are real shots from two other clients' ships, which the server held in
place. The hits on the pilot were put in by hand; the conversion, the cure and the way home are the server's own. The red screen is the usual damage flash.

## What a server owner gets

- One new setting, `games[].zombieMode.curingPartIds`, by default `[1011]`. An empty list turns the cure off. A gun cannot be in both lists.
- **Rebuild the crystal core** with `tools/build-crystal-core.sh`, and give players the new file. An old core still works, without the cure.
- **Players need the new client.** Zombie servers now ask for `zombie-2`; older clients are told to update. New clients can still join older servers.
- **Recordings of zombie games made before this change no longer play.** The infection message now has one more flag, and the recording rule (MA039b) is that a
  changed message gets a new number, so that no game reads it wrongly. Recordings of ordinary games are not affected.

## Needs a person

1. **Fly it.** No two people have played this against each other yet.
2. **Is it strong enough?** It has the hive Lance's numbers, as asked. Against light hulls that is 51 damage a second, less than Gat Gun 1 with 64
   (`CRYSTAL_CORE_P1157.md`). It is strong against shields and big ships.
3. **Curing the last hive player ends the match**, and the humans win, unless a connected bot is still on the hive. It is the same rule that ends solo play at
   conversion (point 1 in `CONVERSION_P1168.md`), so decide both together.
4. **Bots may buy it.** Bots choose among the guns their side may buy, so one on the human side can end up with a Cure Lance and cure without meaning to.
   I read this in their code and did not test it.
5. **A hive player who was never human** can still be converted by a human with a captured hive Lance. That was open in P1168, and I left it.
6. **Two warnings at once overlap in Modern.** I saw it when "You were forced to eject" and a cure warning came within seconds. The line spacing is not
   from this task, so I left it.
7. **Approve the pictures** before a push.

## What P1190 must replace

- **How the gun is offered now:** part 1011 needs tech bit 398, which no stock record uses. In zombie games the server gives that bit to the human side for free
  (`OfferCure` in `src/Allegiance.Server/Server.Cure.cs`). The human side is `humanSide` in a Humans vs AI game; otherwise it is every side whose race does not start with
  an infecting gun.
- **To replace it:** add a development whose effect is bit 398, delete `OfferCure` and `MayCure`, and empty `techBitsGrantedByServer` in
  `expansions/crystal/expansion.json`. The core builder refuses a core where both the server and a record give the bit.
- Outside zombie games nobody gets the bit, so nobody can buy the gun.

## Choices I made

- **One meter per ship, marked infection or cure.** So both can never be pending.
- **"Converted" is P1168B's memory of the pilot**, so reconnecting works. A pilot cured while disconnected comes back human. Quitting does not get rid of a
  cure: it is still there when they return, and then docking does not stop it, as with infection.
- **Cured pilots go back to the side they came from**, not to the side of whoever shot them.
- **The same rules as conversion:** score kept, money stays with the side they leave, a commander hands over and does not lead at home.
- **The gauge uses the infection message** with one more flag bit, so it is no longer. Only the pilot being cured gets it.
- **The hull is not tinted blue.** I found no place to tint a single ship, and other players' clients are not told who is being cured. It would need a new message.

## A bug I fixed on the way

After a conversion, the pilot's next ship switched on its autopilot and flew back to base. The client kept its "just ejected" mark until that launch. It came with
P1168, and the cure would have done the same. Docking now clears the mark (`src/Allegiance.ClientCore/State/ClientWorld.cs`). Native switches the autopilot
on as soon as the eject message arrives (`Allegiance/src/clintlib/appmsg.cpp:230-238`). There is a test, and the window proof checks both launches.

## Plan against code

- `docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no entry for P1189; I followed the brief.
- P1168 and P1168B were both in the base.
- `check.py --write` cannot take in a new setting on its own: it first compares the ledger with the old schema and stops. I wrote `schema.v1.json` from
  `config-dump --schema` first.

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 256 built, before the recording number was raised |
| New P1189 tests with the mode-off packet pins, 3 times alone | 31 of 31 each time |
| P1166, P1168, P1168B, P1170 and the core, builder and join tests around them, 3 times | 238 of 238 each time |
| Gauge, warning and beam tests in the client, 3 times | 20 of 20 and 40 of 40 each time |
| P928 with its Live goldens, 3 times | 10 of 10 each time |
| `check.py --write`, then without | clean, 109 fixtures |
| Real window, `--cure` | all checks pass |
| One fast suite | **FAIL**: 19,875 tests, 6 failed |

- **One failure was mine, and is fixed:** the recording guard `MA039BRecordedLayoutTests` noticed the new flag. I raised the message's number and added a cure sample.
  I did not run the whole suite again; the recording tests ran 3 times after the fix.
- **Two are the known `P1091HudOverlapTests` pictures**, with the recorded hashes.
- **Three are in the ledger already** and passed 3 of 3 alone: `P974ClientConnectTests.Shutdown_during_connect…`, `MissileBroadcastTests.Directly_fired_missile…`,
  `MinerDecisionCycleLiveTests.Accepted_return_to_base…`.
- **A Live test outside the fast suite is unsteady, also without this change:** `MA039LiveMatchRecordingTests.A_whole_match_against_bots…` failed 3 of 6 runs
  here and 1 of 5 on the old commit. The two messages I kept say the same: the first match was 29.7 s and 27.8 s long, and the test wants 30.
- 27 tests passed but went over the suite's 10 second limit, on a machine shared with other work. All passed 3 of 3 alone.
- The failures are in `docs/TEST_FLAKES.md`.
- **The packet pins** were taken on a copy of the old commit, with a stock game and with the crystal core, zombie mode off. The new code gives the same bytes.

To take the pictures again: `tools/build-crystal-core.sh --overlay`, then `tools/p1170-infection-proof` with `--cure` and `ALLEGIANCE_ARTWORK_PATH` set to
the overlay. It takes under a minute.
