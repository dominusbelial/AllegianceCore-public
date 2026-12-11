# P1133 — Bot deathmatch mode: no economy, fight to the kill goal

**Base:** `base/p1133` = `a1806eb8 RS-F01: jobs-econ strict receipt to .scratch; quickPlayBalance binding deferred`
**Start:** Thu Dec 10 23:14:45 -05 2026 · **End:** Fri Dec 11 03:48:08 -05 2026
**Lane:** hermes · **Worktree:** wt-p1133 · changes left in the working tree (no commit, no push)

## Brief items

| # | Item | Status | Evidence (actual run) |
| --- | --- | --- | --- |
| 1 | Detect "economy-free deathmatch" from observable state | done | pure truth table 3× green; both real matches logged `[deathmatch] economy-free mode detected: deathmatch kill goal only; … known asteroids, none mineable He3`; the kills-with-economy P832f live test stays economy (3× green) |
| 2 | Skip the economy in that mode | done | both matches: **0** miner ids, **0** constructor ids, 0 bucket donations, 0 research status lines, 10/10 (Brawl) and 40/40 (PinWheel) pilots Fighter |
| 3 | Defensive edge cases | done | Brawl: homes 5000 u apart, 64 standoff withdrawals, no aleph/path wait on a warp-less map; PinWheel: 0 idle/stuck; lives=1 run: 2 ghost relaunch stops, 0 docked-exhaustion warnings |
| 4 | Two full local matches + economy regression | done | Brawl kill goal 40:32 in 1655 s; PinWheel kill goal 40:28 in 1054 s; economy showcase kill goal with miners/constructors bought |
| 5 | Example config + docs | done | `examples/server-deathmatch.json` (loads + boots in a test), `tools/allegiance-mcp/README.md` |

## What changed (home only: `tools/allegiance-mcp/**`, its tests, `examples/`)

- **`tools/allegiance-mcp/BotManager.Deathmatch.cs` (new)** — the mode's pure
  policy: `EconomyObservation` read from a bot's own `ClientWorld`,
  `EconomyFreeDeathmatch` (kill goal only, no other win goal, known world with no
  mineable He3; the unlimited-wallet fallback for a rock-less world is blocked
  when own production drones exist), 1 Hz per-bot and probe observers,
  `WarpLessMap`, and the enemy-home standoff (`ShouldLeaveEnemyHomeStandoff`,
  `StandoffHoldPoint`, `TryWithdrawFromEnemyHome`).
- **`BotManager.cs`** — `BotEconomyFree` refresh; in the mode `DriveCombat` /
  `EngageCombat` skip finale/siege/aleph-field/research-refit, exploration,
  ripcord, support and escort duties, and staging only on a warp-less map; the
  spawn path takes `economyFree` so the initial dock buy is a best fighter;
  `ActiveBotView.Pod` added for live receipts.
- **`BotManager.Research.cs`** — the mode stops every research commander and
  clears research tactics (no donations, no drone/station build orders).
- **`BotManager.CivStrategy.cs`** — a pilot the civ roster seated as
  support/scout/bomber/coverage is re-seated as a fighter.
- **`BotManager.Kills.cs` / `EngageCombat`** — hunters (and every pilot with no
  fight on offer) withdraw from an enemy home envelope they hold with no contact.
- **`BotManager.Exploration.cs` / `BotManager.Finale.cs` / `BotManager.TechLoadouts.cs` /
  `McpTools.cs` / `Showcase.cs`** — exploration/finale off in the mode; purchases
  forced to the fighter duty and the civ-plan path skipped; `spawn_scenario`
  composes one fighter per pilot (`Showcase.ComposeFighterFleet`), no support
  seats, no minefields.
- **Tests** — `tests/Allegiance.ClientCore.Tests/P1133DeathmatchPolicyTests.cs`
  (detection truth table, standoff geometry, fighter composition, example-config
  boot) and `P1133DeathmatchLiveTests.cs` (real server, Brawl 5v5, kill goal).
- **`tools/p1133-deathmatch/`** — the real-match runner (in-process
  `Allegiance.Server.Server`, real MCP bots over loopback TCP, metrics JSON).
- **`examples/server-deathmatch.json`**, **`tools/allegiance-mcp/README.md`** —
  public example and mode/settings documentation.

## Verification

### Real matches — in-process server + real MCP bots over loopback TCP

Receipts: `.scratch/p1133-brawl.json`, `.scratch/p1133-pinwheel.json`,
`.scratch/p1133-economy.json`, `.scratch/p1133-lives.json` (+ `.log`).
Idle/stuck are measured from the server ship: docked and pod lives are not idle;
a flying pilot below 1 m/s for >5 s accumulates idle seconds.

**Brawl — one shared sector, home stations 5000 u apart, no alephs. 5v5,
`teamKills` 40, 0 mineable asteroids, `incomeMultiplier` 5000, no starting
miners.** (1655 s wall / 1623 s sim)

| metric | value |
| --- | --- |
| final kills | Alpha 32, **Bravo 40** → `Bravo won by killing enough of their opponents` |
| deaths (side counters) | 12 / 7 |
| miner / constructor purchases | **0 / 0** (max alive 0 / 0); 0 bucket donations, 0 `[research]` status lines |
| pilots | 10/10 `Fighter`, hull `Lt Interceptor` (best fighter the initial techs afford) |
| idle-bot seconds | 269 s over 10 pilots (1.6 % of pilot-seconds); max continuous 72.9 s; two pilots held >30 s (hold points, both relaunched normally) |
| deaths → relaunches | 69 pod entries, 69 relaunches |
| enemy-home standoff | 1329 s inside the enemy home envelope with no target, **64 withdrawals** — no pilot held there permanently |
| aleph/path waits | 0 (warp-less map; no staging hold, no exploration) |

**PinWheel — 3 sectors, both home sides joined by alephs. 20v20, `teamKills` 40,
0 mineable asteroids, `incomeMultiplier` 5000.** (1054 s wall / 1016 s sim)

| metric | value |
| --- | --- |
| final kills | Alpha 28, **Bravo 40** → `Bravo won by killing enough of their opponents` |
| deaths (side counters) | 10 / 5 |
| miner / constructor purchases | **0 / 0** |
| pilots | 40/40 `Fighter`, hull `Lt Interceptor`; 0 non-fighter-role seconds |
| idle / stuck | **0 s idle, 0 stuck pilots** (40 pilots crossing sectors) |
| deaths → relaunches | 66 pod entries, 59 relaunches |
| enemy-home standoff | 0 s camp — the two homes are in different sectors (no shared-sector base) |
| staging | ordinary wing-crossing staging kept (alephs exist); every reported wait is a real sector crossing |

**Economy regression — ordinary `showcase` preset, mineable rocks kept, server
initial miners on. 5v5, `teamKills` 6.** (163 s)

Kill goal ended it (`Bravo won by killing enough of their opponents`);
**2 miner + 2 constructor drone ids bought** (the economy still runs); mixed
showcase roles (2× Fighter / Interceptor / Scout / Bomber / support); idle 28.6 s,
no stuck pilot. The kills-preset economy deathmatch (`P832fKillBotLiveTests`,
miners + research asserted) also re-ran **3× alone, green** — a deathmatch with
an economy keeps today's behaviour.

**Lives-limited variant — Brawl, 4v4, `lives=1`, `teamKills` 60 (above the clock),**
840 s (`.scratch/p1133-lives.json`): two pilots reached the native ghost state and
the bot logged `relaunch: … is a ghost (2 deaths > lives 1) — out of lives, cannot
launch`; **0** `remains docked after 3 BUY_LOADOUT` warnings — out-of-lives pilots
stop relaunching cleanly. 22 relaunches / 27 pod entries, 13:14 kills, ending
timeout by design (the goal was set above what the clock reaches). This run
predates the final enemy-home hold guard; the guard does not touch the ghost
relaunch path (P799 `RelaunchDockedPod`).

### Gates

- `dotnet build AllegianceCore.slnx`: **0 warnings, build succeeded with
  `-p:NuGetAudit=false`**. Without that flag the build fails on the environment's
  upstream advisory **NU1903** (`Microsoft.Extensions.Validation 10.0.10`,
  GHSA-rqwp-67g9-2w53) in the browser client projects — unrelated to this change
  and reproducible without it (those projects build green with audit off).
- `tools/build-tools.sh`: every tool project builds except the four browser-linked
  proof tools (`p1065/p1066/p1067/p1069-*-proof`), which fail on the same NU1903
  advisory; all four build green with `-p:NuGetAudit=false`. The new
  `tools/p1133-deathmatch` builds green (0 warnings).
- New/affected tests 3× alone: `P1133DeathmatchPolicyTests` (13 tests) 3× green;
  `P1133DeathmatchLiveTests` 3× green (49/48/46 s); `P832fKillBotLiveTests` 3×
  green (57/71/74 s).
- Fast tier — `tools/run-tests.sh --tier fast --no-build` (the runner's own build
  step hits the NU1903 advisory above; the solution was built green with audit
  off first): **17,761 cases, 669.0 s**. Assertion failures are only the ledgered
  existing families: `P1091HudOverlapTests` 1920/default Classic+Modern (software-GL
  hash signatures recorded in `docs/TEST_FLAKES.md`), `AsteroidMinedLiveTests` (the
  recurring mining-receipt flake) and `FullSessionIntegrationTests` (the ledgered
  side-export ordering flake; pass/fail/pass alone now). Five existing slow-Fast
  families exceeded the calibrated limit (P796 civ35, SC2 civ25, P814b, P750,
  P999 civ5) — all ledgered, not this change.
  Two null-session regressions the mode guards initially introduced in
  reflection-built test managers (`ProbeEconomyFree` → `UpdateFinales`;
  `RefreshCivDuty` → `Now()`) were found by the first two tier runs, fixed with
  probe/clock guards, and re-proved: `BotFixRegressionTests` 304 cases 3× green,
  `P1001CivFleetTests` + `ThreePeerSeededSessionTests` 3× green.
- AOT publish: not applicable — no change under `src/Allegiance.Server` or
  `src/Allegiance.Core`.

## Notes / unfinished

- **Fast tier** is red only on ledgered, pre-existing families
  (`docs/TEST_FLAKES.md`): the two P1091 software-GL goldens, the recurring
  `AsteroidMinedLiveTests` receipt flake, the intermittent
  `FullSessionIntegrationTests` side-export flake, plus five existing slow-Fast
  timing families over the host's calibrated limit. No new failure in this
  change's paths remains: the two reflection-manager NREs the first tier runs
  surfaced are fixed and the affected suites are green 3× alone.
- **NU1903** (`Microsoft.Extensions.Validation 10.0.10`) is an environment/upstream
  advisory that fails the unadorned solution and runner build; every build here is
  green with `-p:NuGetAudit=false` (no dependency was added or changed by this task).
- **PinWheel fleet size:** the brief's 5v5 suggestion did not complete this map's
  40-kill goal within its cap — with two-warp home trips, every damaged/ejected
  pilot costs a multi-minute round trip, and a 5v5 match stalled at ~5 kills in
  14 min (and a 10v10 probe at 14:9 after 26 min). The reported match is 20v20
  with the same 40-kill goal; it completed in 17.6 min with 0 idle pilots. The
  slower 5v5/10v10 attempts were abandoned, not counted as evidence.
- The **lives-limited** receipt predates the final enemy-home hold guard (that
  guard is unrelated to the ghost relaunch gate); the ghost evidence is as stated.
- Expected behaviour for a **`spawn_scenario` spawn taken before the
  mission's static set streams**: composition falls back to today's fleet, then
  the per-bot 1 Hz observation re-seats pilots as fighters and forces fighter
  purchases from the next launch. Both real matches had the static set at spawn
  (logged `spawn composition: fighters only`).
- No commit/push/stash was made; all changes are in the working tree.
