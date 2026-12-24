# allegiance-mcp — headless bot fleet

`allegiance-mcp` seats real protocol clients (the same `ConnectionSession`/
`BotClass` peers the game uses) against a running Allegiance server, spawns them
through the MCP stdio tool surface (`spawn_bot`, `spawn_scenario`, …), and drives
them with the bot strategy in this directory. The server stays authoritative: the
bots only send the ordinary player commands (`BUY_LOADOUT`, `ORDER_CHANGE`,
`ACTIVE_TURBO_UPDATE`, chat) that a human client sends.

    allegiance-mcp <host> <port> [--workers N] [--skirmish 5/5] [--pace-home]

- `spawn_scenario` presets: `showcase`, `kills`, `flags`, `artifacts`, `conquest`.
  `kills` requires `goals.teamKills > 0` on the server.
- `--skirmish a/b` runs a game-owned driver for an offline/local match.
- Tests that exercise this tool live in `tests/Allegiance.ClientCore.Tests`
  (`*LiveTests`, `Bot*Tests`); the real-server smoke tests boot
  `Allegiance.Server.Server` in-process and spawn the fleet over loopback TCP.

## Deathmatch without an economy (P1133)

A **death-match mode** has no economy: nobody mines or expands, dying respawns you
replenished, and the match is decided by `goals.teamKills` (native
`nGoalTeamKills`, `Mission.Goals.IsDeathMatchGame`). This tool plays that mode
correctly; the server side is unchanged.

**How the fleet knows** (`BotManager.Deathmatch.cs`, observable client state only):

- the mission's kill goal is the ONLY win goal (`IsDeathMatchGame` and no
  conquest/flags/artifacts/prosperity/territory goal), and
- the map was made without mineable He3: the mission settings every client gets
  with MISSIONDEF say 0 helium-3 rocks per home sector and 0 per neutral sector
  (`nPlayerSectorMineableAsteroids` / `nNeutralSectorMineableAsteroids`,
  `Igc/igc.h:1205-1206`; set with `mapGen.*MineableAsteroids`).

The rocks a side has *seen* prove nothing: under fog it starts with its home
surroundings only (LM1). A map file always advertises the native defaults (2 and 4),
so a kill-goal match on a map file is played with an economy and with scouts.

A deathmatch **with** an economy (mineable rocks, e.g. the P832f kills match) is
detected as NOT economy-free and keeps today's behaviour — miners, constructors
and research exactly as before.

**What the fleet does in the mode:**

- one fighter per pilot, bought as the best legal loadout the side can afford at
  the dock (no support/scout/bomber seats, no civ-duty rotation, no variety spin);
- no miner/constructor purchases and no research commander (no bucket donations,
  no drone build orders);
- no exploration, ripcord, outpost/siege/conquest/flag/artifact duty, no bomber
  finale and no aleph-field duty — nothing waits on a path or an aleph that the
  map does not contain (a Brawl map has no alephs);
- a warp-less map (Brawl) has no staging hold: pilots launch straight into combat;
  a multi-sector map keeps the ordinary wing-crossing staging so the fleets meet.
  Combat uses the existing kill-danger targeting (`PlanKillsDuties`, `KillContacts`,
  recovery at the home station);
- enemies that respawn are hunted, but a hunter never holds inside an enemy home
  station's 2000-unit envelope with no fight on offer (no spawn camping at the
  base that repairs and re-arms respawns);
- with a small `lives` budget the existing native ghost gate stops relaunches
  cleanly once a pilot is out of lives.

**Recommended server settings** (see `examples/server-deathmatch.json`):

| setting | value | why |
| --- | --- | --- |
| `goals.teamKills` | 40–60 for 5v5 | the kill goal ends the match |
| `goals.gameLengthSeconds` | 0 | no countdown win |
| `mapGen.type` | `Brawl` (one shared sector, no alephs) or `PinWheel` (3 sectors) | fight to the kill goal |
| `mapGen.*MineableAsteroids` | 0 | no He3 anywhere |
| `initialMinersPerTeam` | 0 | the server seeds no starting miners |
| `showcase.incomeMultiplier` | high (e.g. 5000) | every pilot can afford its fighter |
| `showcase.matchCapSeconds` | 0 | no preset match cap: only the kill goal ends it |

Real-match receipt (server + 5v5 bots, Brawl seed 1133, `teamKills: 40`): see
`docs/reports/P1133_REPORT.md`.
