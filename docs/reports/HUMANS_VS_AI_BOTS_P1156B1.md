# P1156B1: Humans vs AI, the bot side

2026-12-23. Off by default. Nothing is committed or deployed.

## What a player gets

- **The AI side is a full team that grows with you:** 5 seats at first, then 1.5 per human, rounded up. 8 humans meet 12.
- **You are never alone.** Up to three humans, bots fill your side to three seats. They fly as fighters, and one runs research, building and miners.
  Pilot bots leave as people arrive; the commander stays.
- **Dropping out and coming back changes nothing.** The AI side shrinks only 30 seconds after somebody has really gone.
- **The AI side attacks your base late in the match,** from 30 minutes on. With only four pilots it is too weak to destroy it (see below).

## What a server owner gets

One driver option instead of `--backfill-seats`:

```sh
ALLEGIANCE_BOT_SECRET=... tools/allegiance-mcp/scripts/bots-spawn-perpetual.sh SERVER PORT CLIENT_VERSION --humans-vs-ai 0:1
```

| Option | Default | Meaning |
| --- | --- | --- |
| `--min-ai` | 5 | the AI side never has fewer seats |
| `--ai-ratio` | 1.5 | AI seats per human, rounded up |
| `--min-human-side` | 3 | bots fill the human side up to this many seats |

- Seats include the commander, so 5 seats are a commander and four pilots.
- The AI side never exceeds the server's `maxPlayersPerTeam`.
- A line like `[humans-vs-ai] humans 8 ai target 12 ai now 5 filler 1` appears whenever a number changes.
- A wrong or missing secret stops the driver, with a message that says what to check.
- Without the option, the driver fills both sides as before.

## Needs a person

1. **Decide whether 5 AI seats are enough.** The AI side lost both matches. In the full one its four bombers took the base's shield to zero and the hull
   to 49%, but the strike planner wanted ten. To let it threaten a base against one or two humans, raise `--min-ai`; I'd try 10 to 12. I did not test that.
   Real difficulty levels are P1156B2.
2. **Expect a slow AI side when it draws a slow faction.** Factions are random in the example config. In one match the AI drew Bios (half price, but 3.3
   times as long per item) and finished no new station in 20 minutes. With Iron Coalition it built six in a full match.
3. **Play it with several people.** My matches had one scripted human who flies but does not fight. Eight humans were tested only as connections.
4. **Deploy it:** first the server, then the driver, both with the same secret. I deployed nothing.
5. **Check the sides match.** The driver does not notice if its `H:A` is the reverse of the server's `humansVsAi`.

Limits to know: a player marked AFK does not count as a human, as in the ordinary backfill. The play log still recognises bots by name. Under systemd a
wrong secret repeats the message every 30 seconds until it is fixed.

## The matches

Real server and real driver on loopback, unattended, one scripted human. Humans won both; no base was destroyed and nothing crashed or stalled.

| | Match 1 | Match 2 |
| --- | --- | --- |
| Length | 20 minutes: I shortened the 60-minute cap | about 48 minutes, normal cap |
| AI faction | Bios (random) | Iron Coalition (I fixed it) |
| AI research | reached step 17 of 152 | reached step 149 of 157 |
| AI stations built | none | 6, a shipyard included |
| AI attack on the base | none; the finale starts at 30 minutes | shield to 0, hull to 49% |
| Kills, humans : AI | 18 : 7 | 27 : 14 |
| How it ended | time cap, decided on kills | finale deadline (15 minutes after its start), decided on kills |

- Nearly all kills on the human side came from the one bot wingman. The scripted human had none.
- After each match the next one started and filled to 5 AI seats and two bots beside the human again.
- Match 1 ran before the finale fix described below. A first try before both was stopped after two minutes, because the lone wingman stayed at home.
  A 23-minute one was stopped when I found the finale problem.
- Shortened log: `docs/reports/P1156B1_assets/match-log.txt`.

## Choices I made

- **Smallest server addition: one message, `BOT_LOGINS` (224).** The driver could not tell a human called `mcp-…` from a bot. The server now lists the
  ships that logged in as bots, and sends that list only to logged-in bots, only in a Humans vs AI game. A test checks that other clients never get it.
  Native message ids end at 200.
- **Hysteresis:** more humans count after 5 seconds, fewer after 30. A lost bot keeps its 30-second grace.
- **The filler leaves one seat free**, so a human can always get in.
- **The commander beside the humans stays**, because it runs their economy. From three humans on it is the only bot there.
- **Lone wingmen fly.** The driver kept fleets under four pilots at home unless a finale was due. In this mode they scout and fight.
- **The finale has no kill floor in this mode.** The ordinary finale waits for five kills in five minutes. Here only the AI side's own kills are
  counted, and they never passed four in my first two matches, so against one human it could wait forever. I found this by running it and fixed it.
- `--backfill-seats` and `--bot-names` are refused together with the new option.

This is port behaviour with no native rule behind it. The rule it builds on, bots only on the AI side, is P1156's
(`Allegiance/src/FedSrv/FedSrv.CPP:6676-6688`).

## Gate

| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 255 tool projects built (before the finale fix; the driver was rebuilt after it) |
| New tests, 3 times alone | all passed each time: 45 in Core (with the P1156 and P1170 tests), 18 in ClientCore |
| Live driver tests, among those 18 | 0, 1, 3 and 8 humans give 5, 5, 5 and 12 AI seats; two of the eight have bot names; drop and return changes nothing; leaving shrinks it after 30 s; a limit of 4 holds |
| Wrong and missing secret, real driver | clear message, exit code 1 |
| `P928` goldens, 3 times | 10 of 10 each time |
| Server option record (`check.py`) | clean; no server option changed |
| Fast suite, once | 19,634 passed, 5 failed, 9 not executed. All five were in the flake ledger; three pass 3 of 3 alone, two are the known HUD hashes |

- `MA039LiveMatchRecordingTests` fails now and then because its recording is a second too short. The unchanged base fails equally often (2 of 5 each), so
  I added it to `docs/TEST_FLAKES.md`.
- **Not run:** `docker compose config`, because Docker is not installed here (I did not change the compose file). The training tests, because no lesson
  changed. The publish guard, because it checks commits and there are none.

## Where to look

`tools/allegiance-mcp/HumansVsAiMode.cs` (sizes, counting), `BotManager.Backfill.cs` (driver), `src/Allegiance.Server/Server.HumansVsAi.cs` and
`src/Allegiance.Core/Wire/BotLogins.cs` (the message). Setup guide: `docs/PUBLIC_PERPETUAL_BATTLE.md`. The scripted human is
`tools/p1156b-human-pilot`.
