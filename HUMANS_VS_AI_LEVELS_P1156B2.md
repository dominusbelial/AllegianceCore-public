# P1156B2: Humans vs AI, levels and a bot commander that steps aside

2026-12-24. The mode stays off by default. Nothing is committed or deployed.

**Everything asked for is built, but the matches do not show how hard the levels are.** My scripted human stopped fighting after its first loss in
every match, and the 45 minutes are used up. So "normal is winnable" and "hard wins" are open.

## What a player gets

- **Three levels: easy, normal and hard,** the same as in the offline skirmish. Harder bots aim better and press harder, and there are more of them.
  They get no extra money, damage or knowledge.
- **The level is in the game list:** "Humans vs AI (hard): Public Battle".
- **The AI now destroys bases, even with a small team.** It sends the two or three bombers it has, may go just after one of its own kills, and comes back.
- **You can command.** Type `#mutiny` in the chat. If you are the only human, the bots vote yes. The bot commander then stops building and buying.
- **Dropping out does not cost you command.** When you return, the bot gives it back. If you stay away for 30 seconds, it runs the economy meanwhile.

| 1920x1080 | 1024x768 |
| --- | --- |
| ![](docs/reports/P1156B2_assets/game-list-1920x1080.png) | ![](docs/reports/P1156B2_assets/game-list-1024x768.png) |

Real server, lobby and client window, software GL. Classic and Modern give identical files here.

## What a server owner gets

```sh
ALLEGIANCE_BOT_SECRET=... tools/allegiance-mcp/scripts/bots-spawn-perpetual.sh SERVER PORT CLIENT_VERSION --humans-vs-ai 0:1 --difficulty hard
```

| `--difficulty` | Aim | Extra reaction | Aggression | Smallest AI side | AI seats per human |
| --- | --- | --- | --- | --- | --- |
| `easy` | 0.55 | 0.4 s | 0.75 | 4 | 1 |
| `normal` (default) | 1 | none | 1 | 5 | 1.5 |
| `hard` | 1.5 | none | 1.25 | 8 | 2 |

- `--min-ai` and `--ai-ratio` win over the level.
- The bots beside the humans always fly as on normal.
- **For the game list, also set `"difficulty": "hard"`** in the server's `humansVsAi`. It is only a label.

| `--ai-commander` | What it does |
| --- | --- |
| `auto` (default) | Runs the economy until a human commands, helps a lone human take command, and gives it back to a commander who returns |
| `on` | Also stops for a human commander, but does not help and starts again at once |
| `off` | No bot commander; the first human commands |

In all three, no bot spends money while a human commands, unless that human donates to it automatically.

## Needs a person

1. **Play one match on normal and one on hard.** This is the open question. If hard is too weak, raise `--min-ai` first; if normal is too strong, lower it.
2. **Or allow about 30 more minutes of unattended matches.** The scripted human now buys an armed fighter each time. I checked that against a server without
   bots, not in a match.
3. **Decide what happens when a human is on the side before the bots.** The first pilot on a side is its commander, as in the original game. The bot then
   buys nothing until that human donates to it. This also happens when the driver restarts during a match. I followed the rule "never against a human commander".
4. **Set the server's label and the driver's level alike.** Neither can see the other's value, and nothing warns about a difference.
5. **Watch the first strike on hard.** In its match two bombers left when five were wanted, because the side had just made a kill. The clock ended the
   match before they fired. If such strikes fail, the rule is `opening` in `tools/allegiance-mcp/BotManager.EarlyStrike.cs`.

## The matches

Real server and driver on loopback, Iron Coalition on both sides, faster research, and a time limit instead of the 30-minute final phase. One match each:
**trends at best.** Other work loaded the machine heavily (load 20 to 90 on 16 cores).

| | Easy | Normal | Normal | Hard |
| --- | --- | --- | --- | --- |
| Map, research speed | ring, x16 | ring, x16 | one sector, x48 | one sector, x48 |
| Length | 13:00 | 13:00 | 6:45 | 6:45 |
| Winner | AI | AI | AI | AI |
| Decided by | bases destroyed, 1 : 0 | bases destroyed, 1 : 0 | kills, 7 : 6 | kills, 9 : 7 |
| AI seats | 4 | 5 | 5 | 8 |
| First strike left at | 7:39, 3 bombers | 8:31, 3 bombers | 6:06, 2 bombers | 5:51, 2 bombers |
| Human main base | **destroyed** at 11:04 | **destroyed** at 12:04 | undamaged | undamaged |
| Losses of the scripted human | 1 | 1 | 1 | 1 |

- **Small sides can now destroy a base.** Three bombers did it twice, against a base that the scripted human did not defend. In P1156B1 four bombers got
  the hull to 49%.
- **The last two matches were too short** to see a strike land.
- **Why the scripted human stopped:** after its first loss it asked for its starting ship, which its base does not sell. The server refused every time, and
  it stayed in the hangar. In the first two matches it also took new bases, which start without a shield, for bases under attack. Both are fixed.
- **Match time:** 45 minutes, counted match by match, including two short trials. By the clock it was about 24, because matches ran in pairs.

## Choices

- **One table for both modes:** `tools/allegiance-mcp/BotDifficulty.cs`. The skirmish reads it, and a test pins its old values.
- **No second strike planner.** This builds on MA-034's early strikes and is active only in this mode. A side may choose a base that needs two runs.
- **The server decides who leads.** The bot only reads that, so there is no new message. Rules: `Allegiance/src/FedSrv/fsmission.cpp:895-986,1510-1553,6098-6143`.
  Automatic donation: `Allegiance/src/FedSrv/fsship.cpp:1310-1326`.
- **With two or more humans the bots do not vote** on a mutiny. That is for the humans.

## Gate

| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 265 projects build |
| New and changed tests, 3 times alone | 40 of 40 each time (24 core, 16 client) |
| Older tests of this mode, early strikes and zombie sides | passed, one run |
| Fast suite, once | 4 of 20,317 failed, all four in `docs/TEST_FLAKES.md` |
| Config ledger, `check.py` | clean without `--write` |
| Glossary, port additions, start-script tests | clean |

- **The four failures:** two picture tests with their known hashes, one upload timeout (passes 3 of 3 alone), and
  `LiveRelaunchTests.Depleted_lander…`, an old race. It failed 2 of 20 alone, the rate recorded before this work.
- **Commander tests** run against a real server: a human takes command, leaves, returns to it, and leaves for good, and no bot spends in between.
- **Not run:** `docker compose config` (Docker is not installed here) and `scripts/publish-guard.sh`, which checks commits. I searched the changes for home
  paths, private addresses and emails and found none.
- **`check.py --write` cannot add a new setting by itself.** I regenerated `schema.v1.json` with `tools/rs-oracle/config-dump` first, as in P1156. That also
  corrected three old line references in the ledger.
