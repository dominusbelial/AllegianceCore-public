# Public perpetual battle

One two-team battle runs continuously. Players join through the browser or desktop client, choose a side, fit a ship and launch. External MCP clients fill vacant seats. Bot processes run on a separate bot host, never on the game server.

This change supplies files and tools only. The operator reviews and authorizes any deployment separately; no public host, rig or bot host is changed by this task.

| Setting | Public example |
| --- | --- |
| Teams / baseline seats | 2 / 5 per side, including commander/economy seats |
| Civilizations | `[-1, -1]`, fresh legal random selections per assembly |
| Civilization replay | Each `[matchup]` prints its seed, IDs and civilization names; set `games[0].civSeed` to replay the first tuple |
| Map cycle | SingleRing → PinWheel → DoubleRing; rotation seed 927 |
| Research | `research`; income multiplier 5000; build-time scale 8; plans do not loop |
| Developments | Enabled, including shipyard, expansion, tactical and supremacy paths |
| Initial miners | 1 per team |
| Deadline | Match cap 3600 simulation seconds; armed research finale timeout 900 seconds |
| Winner at deadline | Existing goals, then enemy station destructions, then ship kills; ties may draw |
| Between matches | Automatic next match after 30 simulation seconds |
| Side selection | Auto-seat after 30 simulation seconds; `maxTeamImbalance: 1` |
| Team capacity | 32 players per team, allowing humans beyond baseline seats |
| Connections per source | 64 (the default); bots share the operator's source with the operator's own clients |
| Guests | `identity.allowAnonymous: true` is required for browser guests |
| Play log | On in this example; off by default elsewhere |

DiamondRing from the three-team rig is invalid with two teams (`Igc/mapmakerigc.cpp:1930-1937`). The public preset uses DoubleRing as its legal third entry; it does not alter native map validation.

The imbalance gate counts **all seated player clients**, including bots. Native low-rank players may exceed the numeric gate by two seats; bot authentication also has its existing exception. Automatic selection chooses an eligible side, but the gate does not force every explicitly selected human seat to the smaller team. This preserves `FedSrv/fsmission.cpp:4612-4642`. Backfill withdraws a combat bot after a human seats, normally within five wall-clock seconds. It does not move humans or add an admission rule.

Use `docker/public/server.perpetual.example.json` as the starting point for the private server configuration. Fill the existing public-origin, enrollment and trust placeholders as described in `docker/README.md` and `docs/BROWSER_HOSTING.md`. Its empty game password allows drop-in play; set a private password if desired and supply the same password to external bot clients through the existing configuration. Keep guest admission enabled. The named `server-identity` volume is already mounted at `/server-identity` in `docker/public/docker-compose.yml` and the root compose file. Logs use `/server-identity/plays/plays-YYYY-MM.jsonl`; enrollment remains in its existing file. No new volume, public port or bot service is needed. The brief's `docker/public/compose.yml` name refers to the actual `docker/public/docker-compose.yml` file.

After separate deployment approval, install the private configuration as `server.json` beside the public compose file and use the existing public stack lifecycle:

```sh
docker compose -f docker/public/docker-compose.yml up -d server
docker compose -f docker/public/docker-compose.yml stop server
```

Give the server **and** the bot host the same `.cvh` files (the solid shapes of ships and stations, beside `PCore001.igc` in the artwork folder). Without them every station is a
plain ball: the server warns when it starts, and ships miss the landing bays. With the files on one of the two only, bots aim at a door the server does not have.

Build the external driver on the bot workstation, then run its wrapper there. `SERVER` and `PORT` are operator-supplied arguments, not repository values. Artwork must be available on the bot host through the existing artwork resolver. The wrapper uses the Release assembly; it does not build or install packages:

```sh
dotnet build tools/allegiance-mcp/allegiance-mcp.csproj -c Release --disable-build-servers
tools/allegiance-mcp/scripts/bots-spawn-perpetual.sh SERVER PORT CLIENT_VERSION
```

Stop the foreground driver with Ctrl-C or send SIGTERM to its recorded PID. Its owned client connections are disposed. Stop only that driver process. For local verification, use a loopback server; no remote run is part of P1071.

The wrapper selects `--backfill-seats 5`. Supply the version of the bot release you built/installed as its third argument (`--client-version` on the driver); the public example enforces the existing minimum-version gate. Omission reports unknown `0.0.0`, which that gate refuses rather than inventing a release identity. Backfill sends no legacy dummy ticket: its ordinary anonymous LOGONREQ is admitted only when `identity.allowAnonymous` permits it. Verified identity fixtures remain loopback-only. The driver discovers the roster's sides rather than assuming two. Each side's total includes humans, its protected commander/economy client and combat clients. The manager's probe doubles as one side's commander in this mode. Human departures start a **30 wall-clock second** refill grace; reconnecting before expiry cancels the deficit. A new mission settles its wire roster before refilling, so staying humans retain their seats. The initial combat fleet uses the existing small-battle meeting-engagement option and showcase finale controller, including its pending discovery and rotation re-arm. A replacement inherits the departed combat slot in that controller, preserving its timer and discovery state. The server match cap remains the hard bound when a finale cannot arm. Each action prints `[backfill] side … humans … bots … → …` on the external driver.

For an opt-in experiment, pass `--sustainable-raid true` to the backfill driver.
In ordinary research play, each AI-controlled side can order one wing before
the finale once it has a current station sighting, known route, mounted volley
and home defender. Dedicated objective modes keep their own commanders. The driver default is off. The corresponding
`spawn_scenario` option is `sustainable_raid` (default false).

The driver recreates a terminally lost, disposed or unvalidated probe after its owned reconnect window has ended. It uses the original side preference/auto-pick and sends PLAYER_READY before publishing the new probe as that side's commander. A changed probe settles its fresh roster before backfill resumes. Healthy sessions remain owned by the same driver. Probe recovery, commander seating and failed combat admissions wait **1, 2, 4, 8, 16, 32, then 60 wall-clock seconds** after consecutive failures, with up to 20% positive jitter and a strict 60-second cap; successful seating resets that session's schedule. Existing owned session resumes retain their bounded reconnect window and transport routes.

Probe state changes print `[backfill] probe lost reason=…` and `[backfill] probe restored side=… ship=…` once per transition. Failed recovery attempts print their next retry delay, without per-tick failure logs. After **600 continuous wall-clock seconds** without a ready roster, the driver emits one `[backfill] stalled seconds=… reason=…` line. Reasons distinguish probe loss/reconnect, world not ready and stage over. Readiness rearms this signal for the next incident. Operators can grep the existing driver log for `[backfill] stalled` and check for a subsequent probe restoration and seat joins. The driver keeps retrying instead of exiting: a partial outage need not discard surviving combat sessions. A stall during a long stage-over interval is diagnostic, so check the stated reason before taking action. No systemd unit change is required.

The driver also logs `[bot-decision]` with the worker, consecutive failed passes, exception type and message. A bot-specific failure includes the pilot name and its own streak. The first failure logs immediately, then at most one line per worker every 30 seconds while failures continue. Each streak clears on its next successful decision.

Only combat clients owned by this driver can yield seats. Research/commander sessions, miner/builder clients, current team leaders and foreign bot clients are protected. If protected clients are the only bots remaining, the side stays above the target and logs that decision. A side already composed of humans needs no additional bots. Protected economy clients already present remain protected even if humans fill every baseline seat. More than five humans is allowed within native admission/capacity rules. Use one backfill owner per battle: independent owners cannot withdraw each other's clients.

Both analytics and backfill classify names with exact or trailing-`*` prefix patterns, case-insensitively. Defaults are `mcp-*` and `research-cmd*`; the second covers older MCP commander names. If customizing `playLog.botNames`, pass the identical comma-separated list to the driver with `--bot-names`. Names classify telemetry only and confer no privileges; a human choosing a bot-pattern name is classified as a bot.

Copy monthly files from the existing data volume using the operator's normal private backup procedure, then run the standard-library report tool locally:

```sh
python3 tools/play-report.py /path/to/copied-plays/
python3 tools/play-report.py /path/to/copied-plays/ --json
python3 -m unittest discover -s tools/tests -p test_play_report.py
```

The report counts completed session segments by UTC start date and ISO week-year. Returning means an active callsign has appeared on at least two distinct dates by the end of the displayed period, within the supplied files; first-visit days do not count as returning. It includes unique callsigns and guest/account counts, sessions, median/nearest-rank p90 minutes, returning callsigns, browser/desktop/unknown session counts, launched/only-joined sessions and matches with humans. Guests are only random public callsigns: cleared storage, rerolled or edited names count as new people, and shared names cannot establish unique physical people. A reconnect is a new session segment; staying across a match boundary also starts another segment. Account classification requires a server-verified join ticket; no account ID is persisted. Bot sessions are excluded; per-match summaries count distinct human and bot callsigns observed during that match, including players who left before the end. Match summaries start at assembly and end at game over, retirement or clean shutdown; they include the pre-game/intermission interval. `winner` is a side ID, or null for a draw or shutdown. Match participation does not prove simultaneous overlap.

Monthly files are selected by completion time in UTC. The writer appends and flushes lines on a background worker and retains the current UTC month plus eleven preceding months. Each file is capped at 64 MiB by default (`playLog.maxFileBytes`); subsequent records that month are dropped. A full bounded queue (`queueCapacity`, default 1024) also drops rather than blocks the simulation. `[playlog]` diagnostics count written/dropped/failed records; the server exposes `PlayLogDropped` for in-process observation. Disk errors drop records and preserve gameplay. Shutdown drains the queue. Abrupt process termination can lose open sessions or queued records, so the data is an estimate of completed play, not billing or identity evidence. Files contain public callsigns and gameplay aggregates only: no addresses, ports, agents, account IDs or ticket contents. Protect these volume files using the operator's existing access policy.

## Humans vs AI

`docker/public/server.humans-vs-ai.example.json` is the same battle with people on one side and bots on the other. It differs
from the perpetual example only in names and in two settings:

```json
"botAuthenticationSecret": "<bot-authentication-secret>",
"games": [ { "humansVsAi": { "humanSide": 0, "aiSide": 1 } } ]
```

- **Secret:** make one with `openssl rand -hex 32`. The server refuses to start with the placeholder, or with fewer than 16
  characters. Give the driver the same value in `ALLEGIANCE_BOT_SECRET`. A plain-TCP bot sends it unencrypted at logon, so
  send the bots over the WebSocket route (`--ws-fraction 1 --ws-url wss://…`) when they cross the internet.
- **Humans** who ask for the AI side read "Only bots are allowed on this team". "Any side", quick play and the 30-second
  auto-seat give them the human side. A bot-like name does not help.
- **Bots** may join both sides: the driver keeps a few beside the humans. A bot without the right secret counts as a human and ends up on the human side or is refused.
- **Balance:** `maxTeamImbalance` and `quickPlayBalance` do nothing for humans here. `maxPlayersPerTeam` still limits both sides.
- **Game list:** the name appears as "Humans vs AI: Public Battle". With `"difficulty": "hard"` beside `humanSide` and `aiSide` it
  is "Humans vs AI (hard): Public Battle". That setting is **only the label** (`easy`, `normal` or `hard`); the driver's
  `--difficulty` makes the bots what they are. Set both alike: neither program can see the other's value.

Boot prints `[boot] humansVsAi human=0 ai=1` (and `difficulty=hard` when set), and each refusal prints `[sideselect] refused … BotsOnTeam0Only`.

### The driver: an AI side that grows with the humans (P1156b)

Start the driver with `--humans-vs-ai HUMAN_SIDE:AI_SIDE` instead of `--backfill-seats` (with the start script: instead of
`--seats`). Without it the driver fills both sides to the same number, as before.

```sh
ALLEGIANCE_BOT_SECRET=... tools/allegiance-mcp/scripts/bots-spawn-perpetual.sh SERVER PORT CLIENT_VERSION --humans-vs-ai 0:1
```

| Option | Default | Meaning |
| --- | --- | --- |
| `--humans-vs-ai H:A` | off | `0:1` or `1:0`, the same sides as in the server's `humansVsAi` |
| `--difficulty L` | `normal` | `easy`, `normal` or `hard`: how the AI side flies and how large it is (see below) |
| `--min-ai N` | by level: 4 / 5 / 8 | the AI side never has fewer seats |
| `--ai-ratio R` | by level: 1 / 1.5 / 2 | AI seats per human, rounded up |
| `--min-human-side N` | 3 | bots fill the human side up to this many seats, humans included |
| `--ai-commander C` | `auto` | `auto`, `on` or `off`: the bot commander beside the humans (see below) |

- **Sizes are seats and include the commander**, which stays docked and runs research, building and miners. So 5 AI seats are
  a commander and four pilots. Neither side's commander is ever removed: from three humans on, one bot stays beside them.
- **The limit** is the server's `maxPlayersPerTeam`. The filler also leaves one seat free, so a human can always get in.
- **Humans** are the ready players on the human side. A player who is away (AFK) does not count, as in the ordinary backfill.
- **When it changes:** more humans count after 5 seconds, fewer after 30 seconds, and then only as many fewer as stayed away all
  that time. Somebody who drops and returns, or looks in for a moment, moves nobody.
- **Who is a human** is decided by login, never by name. The server tells its logged-in bots which ships are bots
  (`BOT_LOGINS`, message 224; nobody else receives it). `--bot-names` is refused in this mode. The play log still goes by name.
- **Strikes:** the AI side attacks a base as soon as it has bombers for it, not only in the final phase. The number of bombers
  follows the size of the team. A small side also goes for a base that needs two runs, sends spare pilots along as
  escorts, and may go with fewer bombers just after one of its own kills.
- **Finale:** only the AI side gets one, from 30 minutes on. It waits neither for a ready human side nor for a number of kills.
- **A wrong or missing secret stops the driver** and says what to check; so does a server without the mode or older than this
  one. Under systemd it is started again every 30 seconds and repeats the message until it is fixed.

The driver prints a line whenever a number changes:

```
[humans-vs-ai] humans 8 ai target 12 ai now 5 filler 1
```

`ai now` is everybody on the AI side, converted humans included. `filler` is the bots on the human side. Each join and quit
still prints its `[backfill]` line.

**Levels** are those of the offline skirmish, from the same table (`tools/allegiance-mcp/BotDifficulty.cs`):

| Level | Aim | Extra reaction | Aggression | Smallest AI side | Per human |
| --- | --- | --- | --- | --- | --- |
| `easy` | 0.55 | 0.4 s | 0.75 | 4 | 1 |
| `normal` | 1 | none | 1 | 5 | 1.5 |
| `hard` | 1.5 | none | 1.25 | 8 | 2 |

- `--min-ai` and `--ai-ratio` win over the level. So do the environment variables `ALLEGIANCE_BOT_ACCURACY`,
  `ALLEGIANCE_BOT_REACTION` and `ALLEGIANCE_BOT_AGGRESSION`.
- A level gives no money, damage or knowledge. The bots beside the humans always fly as on `normal`.

**The bot commander beside the humans** runs research, building and miners (`--ai-commander`):

- `auto`: it stops as soon as a human commands and starts again 30 seconds after no human does. The team chat says so both
  times. A human who wants to command types `#mutiny` in the chat; the bots vote yes when that is the only
  human on the side. A commander who drops and returns gets the command back.
- `on`: it also stops for a human commander, but starts again at once and never hands command over by itself.
- `off`: there is no bot commander. The first human on the side commands.
- **It never spends while a human commands**, unless that human donates to it automatically. The first pilot on a side is its
  commander, so somebody who is there before the bots commands from the start.

**In a zombie game** (`games[].zombieMode`) the driver learns the rules from the server and needs no option (P1172):

- **Humans of both sides count**, so a conversion changes no size. The converted pilot takes a seat of the AI side and a bot
  there leaves: one that is not on a strike if there is one, never the commander or an economy client.
- **The human side** is filled to `--min-human-side` again at once. A seat left by a disconnect still waits 30 seconds.
- **The AI side stays one seat below `maxPlayersPerTeam`**, because the server converts nobody into a full side. Leave room
  above the size you expect: at the limit, a second pilot infected within about a second only loses the ship.
- The line ends with the number of converted humans, who are part of `humans` and of `ai now`:
  `[humans-vs-ai] humans 8 ai target 12 ai now 12 filler 1 converted 3`

**Bots know the infection** (P1171b). In a zombie game a bot that is half infected docks and comes back, and hive bots finish the
pilots they began to infect. `ALLEGIANCE_BOT_INFECTION=0` in the driver's environment turns both off. The server does not tell the
driver which guns infect: if you change `zombieMode.infectingPartIds`, set the same ids in `ALLEGIANCE_BOT_INFECTING_PARTS`
(default `1010`). The log has one `[infection-bot]` line for each decision.

Update the server before the driver. `transport.maxConnectionsPerIp` must cover all bots of one host: at most
`maxPlayersPerTeam` + `--min-human-side`, plus a few for reconnects.

## Operating notes (live host, 2026-11)

- **Bots** run under systemd on the external bot host:
  [`tools/allegiance-mcp/scripts/allegiance-perpetual-bots.service.example`](../tools/allegiance-mcp/scripts/allegiance-perpetual-bots.service.example)
  uses a self-contained published driver, `Restart=always` and a log file. A server redeploy or a lost link
  recovers by itself, and the driver refills seats after reconnecting.
- **Mixed transports:** `--ws-fraction 0.5 --ws-url wss://<host>/game --ws-origin https://<host>` sends every
  second bot over the public WebSocket route, so the bots exercise the same Caddy/WSS path as browser players.
  The live host runs this split since 2026-11-23. The unit restarts the driver itself: after replacing the driver
  or the start script, restart the unit (`systemctl restart allegiance-perpetual-bots`), never start a second copy
  by hand.
- **Do not reuse a rig's secret** (`ALLEGIANCE_PRIVILEGE_SECRET`) against a public host. A bot login has its own variable, `ALLEGIANCE_BOT_SECRET`. An empty game
  password needs no `ALLEGIANCE_LAN_PASSWORD`: the join gate is skipped when the game has no password.
- **Pass the client version** at or above the server's `minimumClientVersion`. A missing version reports `0.0.0`
  and is refused.
- **Exclude test visits** from the play report. Operators' own browser test guests are ordinary `Pilot-…`
  sessions in the log; note their callsigns when testing.
- **Fly a browser guest on the rotation's generated maps** after any client or art change. See
  `docs/BROWSER_HOSTING.md` ("Lessons from the live host").

## Native intent

Preserve native side counts and admission exceptions (`FedSrv/fsmission.cpp:4612-4642`), creation-time random civilization drawing (`FedSrv/fsmission.cpp:175-198`, `Igc/igc.h:1280-1281`), per-player kills/deaths/ejections (`Igc/igc.h:5940-5943`), voluntary logoff (`FedSrv/FedSrv.CPP:5787-5802`) and result/reset ordering (`FedSrv/fsmission.cpp:3225-3263,3427-3454`). Existing native gates remain authoritative.

## Modern approach

Durable aggregate analytics, retention, perpetual preset pacing and external seat backfill are port orchestration. Logging and backfill default off. Backfill reuses ordinary client logon, side selection, purchases and logoff, plus the existing research/constructor driver; it creates no server bot service or gameplay rule. This work performs no deployment.
