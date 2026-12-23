# P1156: Humans vs AI, the server side

2026-12-23. Off by default. Nothing is committed or deployed.

## What a player gets

- The game list shows "Humans vs AI: Public Battle".
- "Any side", quick play and the 30-second auto-seat always put you on the human side.
- If you pick the AI side, the screen says "Only bots are allowed on this team." and you can pick again.
- You are never refused because the two sides differ in size. A full human side still says it is full.
- **In a normal game, one thing changes:** if your very first pick of a side is refused, the screen now says why. Before, nothing happened.

| Game list | AI side refused, 1920x1080 | The same, 1024x768 |
|---|---|---|
| ![](docs/reports/P1156_assets/game-list-1920x1080.png) | ![](docs/reports/P1156_assets/refused-1920x1080.png) | ![](docs/reports/P1156_assets/refused-1024x768.png) |

Real client, real window, software GL, real lobby and bot driver. These two screens are identical in Classic and Modern; I compared the files.

## What a server owner gets

- One option, `games[].humansVsAi`, and one secret the bots log in with.
- A server that refuses to start, and says why, if the sides are wrong, there are not exactly two teams, or the secret is missing, a placeholder or
  shorter than 16 characters.
- `[boot] humansVsAi human=0 ai=1` at startup, and one `[sideselect] refused … BotsOnTeam0Only` line per refusal.

## Needs a person

1. **The AI side does not fill to its own size yet.** Today's driver fills both sides to the same number, so bots also play beside the humans. P1156b.
   With no driver running, the AI side is empty.
2. **Put the secret on the server and on the bot machine**, then approve the deployment. See "Config for the VPS".
3. **A converted human stays on the AI side in the next match too**, because the rotation keeps everybody's seat. If they lose the connection for longer
   than the grace period, neither side takes them back until the next match. I read both in the code and did not run them. P1168b.
4. **A human with a bot-like name is still counted as a bot** by the driver and the play log, though not by this mode. In my session the driver counted
   such a pilot as a bot. P1156b should count by login.
5. **Review the three pictures** before a push.
6. **Play it** with several people. My session had one human window at a time.

## The refusal reason

I used `DPR_BotsOnTeam0Only` (`Allegiance/src/Inc/Messages.h:363`), not `DPR_SidesLocked`.

- **The brief says native has no such mode. It does have this rule.** In its drone games, only the bot login may join team 0; anybody else gets this reason
  (`Allegiance/src/FedSrv/FedSrv.CPP:6676-6688`). Native checks it before all other side rules, and so do I.
- "The sides are currently locked" would be untrue, and that lock is a switch the host controls.
- The port already had the text for this reason. Native's own text is a joke about a yellow team (`WinTrek/teamscreen.cpp:3630`).

## How the server knows a bot

**Only by its login:** the connection sent `botAuthenticationSecret`. Names never count, and there is no fallback to names, because the mode
does not start without a secret.

**The driver's two secrets.** A logon has room for one secret, and the driver used that field for the test rig's secret. Now:

| Variable on the driver | What it is |
|---|---|
| `ALLEGIANCE_BOT_SECRET` | new: "I am a bot" |
| `ALLEGIANCE_PRIVILEGE_SECRET` | the test rig's secret, as before |
| both, with different values | the driver stops and says so |

A rig that needs both roles uses one value for both. LAN matches started by the game pass neither to their bots.

`IsComputerPilot` (`src/Allegiance.Server/Server.Conversion.cs:129`) uses the login alone when a secret is configured, and names only when it is not.
So with a secret configured, a human with a bot-like name can be converted, and a bot without the secret can be too.

## What a malicious human can and cannot do

| Attempt | Result |
|---|---|
| Name like a bot, or a wrong secret | Refused on the AI side |
| Quick play, "any side", waiting for the timer, randomized teams | Human side |
| Switching after being seated, before or during the match | Refused at once, no pending request |
| Joining a third team added in the lobby | Refused: every side but the human one is closed |
| **Knowing the secret** | **Gets in.** The server also lets that login hand over ownership of the game |
| Reading the secret off the network | Possible if a bot connects over plain TCP. Use the WebSocket route across the internet |
| Guessing the secret | Wrong bot secrets are not counted or slowed down, hence the 16-character minimum. Use a random one |
| Taking seats on the human side with fake clients | Same as today: only connection and capacity limits |
| Bot-like name, to make the driver miscount | Works (point 4 above) |

## Every way onto a side

| Path | Where (`src/Allegiance.Server/`) | With the mode on |
|---|---|---|
| The rule | `Server.HumansVsAi.cs:12`, called first in `Server.SideIntegrity.cs:44` | |
| First pick of a side | `Server.Lobby.cs:4927` | refused through the shared gate |
| "Any side" | `Server.Lobby.cs:4821` | skips the AI side for humans |
| Quick play | `Server.QuickPlay.cs:12` | same; `quickPlayBalance` has nothing to balance |
| 30-second timer | ends in one of the two above | human side |
| Test-only ship spawner | `Server.Lobby.cs:4947` | its own side counter is not used |
| Switching sides | `Server.Dispatch.cs:1057` | refused through the shared gate |
| Confirming an accepted switch | `Server.Dispatch.cs:1179` | checked again |
| Requests waiting when auto-accept is turned on | `Server.Lobby.cs:4044` | checked again |
| Randomized teams | `Server.Lobby.cs:3781` | humans stay on the human side |
| Side sizes | `Server.SideIntegrity.cs:78` | not compared; `maxPlayersPerTeam` still applies |
| **Moves by the server** (`TryJoinSide`, conversion, seats kept for the next match) | | **not judged**, so conversion works. I added no new move function |

Listing: the name goes through the existing name field (`ServerConfig.cs:239`), so there is no lobby protocol change. "Team slots open" counts only the human
side (`Server.MissionParams.cs:691`).

Client: before you have a seat, the client did not recognise a refusal as its own. It now also knows the ship number from the logon
(`ClientWorld.OwnRequestShipId`). I found this in my own captures: the server was right and the screen said nothing.

## Config for the VPS

Start from `docker/public/server.humans-vs-ai.example.json`: the perpetual example plus these two settings and new names. On a server that already runs the
perpetual example, add:

```json
"botAuthenticationSecret": "<output of: openssl rand -hex 32>",
"games": [ { "humansVsAi": { "humanSide": 0, "aiSide": 1 }, "sideNames": ["Humans", "AI"] } ]
```

On the bot machine, in a file only root can read, named by `EnvironmentFile=` in the service:

```
ALLEGIANCE_BOT_SECRET=<the same value>
```

Leave `ALLEGIANCE_PRIVILEGE_SECRET` unset there. Add `--ws-fraction 1 --ws-url wss://<public-origin>/game --ws-origin https://<public-origin>` to the driver if it
reaches the server across the internet. Install the new driver before turning the mode on: an old one ignores the new variable, so its bots count as humans.

## Tests

| File | Cases | What |
|---|---|---|
| `tests/Allegiance.Core.Tests/P1156HumansVsAiTests.cs` | 24 | every path above over loopback, bot-name impostor, unequal sides, capacity, converted human stays, boot errors, listing, example file |
| `tests/Allegiance.Core.Tests/P1156AdmissionPinTests.cs` | 3 | option off: admission packets identical to the old commit, where I recorded the hashes |
| `tests/Allegiance.ClientCore.Tests/P1156BotLogonTests.cs` | 4 | the two variables; the real driver with and without the secret |
| `tests/Allegiance.ClientCore.MonoGame.Tests/P1156FirstPickRefusalTests.cs` | 2 | the reason is shown before a seat; other players' refusals are not |

With the rule switched off in the code, 17 of the 27 server cases fail.

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| All 248 tool projects | 0 warnings, 0 errors, **but not through `tools/build-tools.sh`**: I stopped the script because it was slow and built the same projects in one run |
| New tests, 3 times alone | 33 of 33 each time |
| P928 Live goldens, 3 times | 2 of 2 each time |
| P1166 and P1168 tests, 3 times | 34 passed, 2 skipped each time: they need the crystal core, which is not set up here |
| Config ledger, clean run | OK, 109 fixtures match |
| Glossary links, parity files | OK |
| One fast suite | **FAIL**: 19,424 passed, 7 failed, 9 not executed |

- **The seven failures are client tests already in `docs/TEST_FLAKES.md`.** All core and server tests passed. Alone, five passed 3 of 3. The other two, the
  `P1091HudOverlapTests` picture tests, fail every time with the picture hashes already in that file.
- 40 tests also ran over the suite's time limit. Other work was loading the machine.
- **Real session (replaces MA-036's):** lobby, server, bot driver and two client windows, one after the other. Both saw the mode in the list, were refused on the AI
  side, got the human side with "any side", and were refused again when they asked to switch. Bots sat on both sides, and one stepped aside for a human.
  I removed identity, WebSocket, enrollment and the minimum client version from the example for this.
- **`check.py --write` cannot add a new setting by itself:** it compares the ledger with the old schema first and stops. I regenerated `schema.v1.json` with
  `tools/rs-oracle/config-dump`, then ran it.
- **The Rust server** refuses this option at startup.
- **Not run:** `docker compose config`, because Docker is not installed here. `docker-compose.yml` is unchanged. Also `scripts/publish-guard.sh`, which checks
  commits. I searched the changes for home paths, addresses and emails and found none.
