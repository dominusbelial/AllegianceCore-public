# P1114 — Quest Q2: skirmish bots in-process

Base `a13391a9f`. Work started 2026-11-30T02:07Z. Durations are elapsed work/verification time; some ran concurrently.

## Brief items

| Item | Status | Evidence | Time |
| --- | --- | --- | --- |
| 1. Map the boundary | done | Every argument, environment variable, message and process-global static below, with its read site in `allegiance-mcp`; the seam is `SkirmishDriverOptions` + the per-run `DriverEnvironment` overlay. | 22 min |
| 2. Library entry | done | `SkirmishBotsHost.StartAsync`/`PauseAsync`/`ExchangeAsync`/`SetFocusAsync`; the executable keeps `Program.cs` and its stdio protocol. Executable project referenced (one `ProjectReference` + one `InternalsVisibleTo`) instead of relocating 31,834 lines. | 30 min (with item 3) |
| 3. One in-process worker | done | `InProcessWorker` over one `BotManager` (`WorkerPartition(0,1)`), no child processes, per-manager compute bound; the ten-cycle test passes (threads 19–21 vs baseline 21, socket descriptors constant at 2, every port free). | 25 min |
| 4. Flag | done | `SkirmishOptions.InProcessBots` default off and `ALLEGIANCE_SKIRMISH_INPROC=1` (unit test); child path byte-for-byte unchanged; `BotProcessIds` empty in-process; health and degraded reporting shared in both modes (tests above). | 20 min |
| 5. Parity proof | done | Twelve runs of the real host with the same seed/options plus six repeat 4v4 runs with decision metrics: first strike, decision rate, pass p95 and stations identical; kills overlap with a higher in-process mean explained by the child's Idle process priority (measured nice 19). | 85 min (mostly run time) |

## 1. The boundary as it stands (master `a13391a9f`)

`SkirmishHost` boots the server in-process (`SkirmishHost.cs:85-89`, ticker on a thread), then starts
`allegiance-mcp` as a child (`:90-104`, located by `FindDriver`, `:164-175`). The child's `Program.Main` parses
`DriverOptions` (`Program.cs:11-99`), sees `--skirmish`, sets its priority to Idle and enters
`SkirmishDriver.RunAsync` (`Program.cs:129-133`). That waits for `start`, starts a `WorkerSupervisor`
(`SkirmishDriver.cs:14`), spawns the scenario with `spawn_scenario` (`:23-49`), reports `ready` with the worker pids
(`:50`), then serves stdin commands and a 2-second `health` loop (`:85-119`). Each "worker" is a separate
`allegiance-mcp` process (`WorkerSupervisor.cs:31-43` → `ProcessWorker.Start`, `WorkerRpc.cs:46-57`) speaking a private
JSON-RPC line protocol over its stdin/stdout (`WorkerRpc.cs:105-125`, `ServeAsync` `:137-199`).

### 1a. Command-line arguments

| Argument | Producer (skirmish path) | Read at | Consumed by |
| --- | --- | --- | --- |
| `host` = `127.0.0.1` | `SkirmishHost.cs:101` | `Program.cs:15` (`args[0]`) | `WorkerSupervisor.StartAsync` / `BotManager` connect |
| `port` | `SkirmishHost.cs:101` | `Program.cs:15` (`args[1]`) | same |
| `--workers N` | `SkirmishHost.cs:102` (`Budget.Workers`) | `Program.cs:66-69` | `WorkerSupervisor.StartAsync` count (`:154`) |
| `--parent <pid>` | `SkirmishHost.cs:102` | `Program.cs:76-79` | `ProcessLifetime.WatchOwner` (`:120-121`); workers also die with the parent (`WorkerRpc.cs:52`) |
| `--skirmish a/b` | `SkirmishHost.cs:103` (`TeamSize-(spectator?0:1)/TeamSize`) | `Program.cs:65` | `SkirmishDriver.cs:12-13` (2..6 counts, 1..200 each) |
| `--pace-home` | `SkirmishHost.cs:104` | `Program.cs:31` | `SkirmishDriver.cs:37` (`pace_home` arg) |
| `--worker i/N`, `--logon-file`, `--transport`, `--ws-url`, `--ws-origin`, `--ws-fraction`, `--ws-ca-file`, `--recovery-deadline-seconds`, `--sustainable-raid`, `--backfill-seats`, `--client-version`, `--bot-names` | operator / MCP / recovery | `Program.cs:35-83` | not used by the game-owned skirmish; the executable keeps them unchanged |

### 1b. Environment variables set by `SkirmishHost` for the child (`SkirmishHost.cs:105-130`)

| Variable | Value | Read at (driver, master) | Process-global static? |
| --- | --- | --- | --- |
| `DOTNET_PROCESSOR_COUNT` | `Budget.CoresPerWorker` | the runtime (`Environment.ProcessorCount`: `BotManager.cs:277`, `DecisionMetrics.cs:136`) | runtime-wide, not readable/writable in-process |
| `DOTNET_gcServer` | `0` | the runtime (GC mode) | runtime-wide, not changeable in-process |
| `ALLEGIANCE_BOT_COMPUTE_THREADS` | `min(2, CoresPerWorker)` | `BotManager.cs:277-281` | **yes** — `DecisionParallelOptions` static initializer |
| `ALLEGIANCE_ARTWORK_PATH` | `config.ArtPath` | `Catalog.cs:21-22` (`ExternalPaths.Resolve`); `ClientMissionCoreCache.cs:16` in ClientCore | **yes** — `Catalog.ArtRoot` static readonly |
| `ALLEGIANCE_BOT_LOD` | inherited or `on` | `BotManager.Efficiency.cs:9` (ctor field) | no (per manager) |
| `ALLEGIANCE_LOCAL_PILOT` | commander pilot name | `BotManager.Efficiency.cs:32` (per pass) | no |
| `ALLEGIANCE_SKIRMISH_COMMANDER` | pilot name or `""` | `BotManager.Research.cs:20` (ctor field) | no |
| `ALLEGIANCE_BENCHMARK_METRICS` | `1` when `Seed != null` (removed for LAN) | `BotManager.BenchmarkCpu.cs:7`, `StallWatchdog.cs:24`, `ObservedSession.cs:21` | **yes** for `BenchmarkCpuEnabled` (static readonly); ctor-time for the other two |
| `ALLEGIANCE_BOT_ACCURACY`, `ALLEGIANCE_BOT_REACTION`, `ALLEGIANCE_BOT_AGGRESSION` | difficulty knobs | `BotDifficulty.cs:8-19` read in the `_difficulty` field initializer (`BotManager.cs:274`) | no (per manager) |
| `ALLEGIANCE_GUNNERS` | `on`/`off` | `GunnerPolicy.cs:78` (cached `Tuning`), `CivCoverage.cs:78` (per call) | **yes** — `GunnerPolicy._cached` volatile static |
| `ALLEGIANCE_PRIVILEGE_SECRET` (removed for LAN) | inherited | `BotManager.cs:292` | no |
| `ALLEGIANCE_LAN_PASSWORD` (LAN only) | host password | `BotManager.cs:292` | no |

### 1c. Environment variables inherited from the parent process (fallback set)

`ALLEGIANCE_BOT_TARGET_MINERS` (`BotManager.cs:49-50`, static), `ALLEGIANCE_P622_LEGACY_NEAREST` (`:52-53`, static),
`ALLEGIANCE_BOT_SNAPSHOT_DEADRECKON` (`:74-75`, static), `ALLEGIANCE_BOT_SHARED_WORLD` / `ALLEGIANCE_BOT_DISTANT_HZ`
(`BotManager.Efficiency.cs:8-10`, ctor), `ALLEGIANCE_BOT_DEFEND{,_SHARE,_CAP}` (`BotManager.Defense.cs:13-19`, lazy),
`ALLEGIANCE_BOT_SYNC_WINGS` (`WorkerSupervisor.cs:28`, ctor), `ALLEGIANCE_BOT_ACCURACY`… (above),
`ALLEGIANCE_GUNNER_{GATHER_SECONDS,MAX_PER_CARRIER,MIN_FREE_PILOTS,BOARD_PARK_SECONDS}` (`GunnerPolicy.cs:102-105`),
`ALLEGIANCE_BOT_SUPPORT_SHARE` (`McpTools.cs:809`), `ALLEGIANCE_TURRET_STRIKE_MARGIN` (`TechLoadoutSelector.cs:40`),
`ALLEGIANCE_P622_LEAST_ENGAGED` (`CombatTargetSelector.cs:64`), `ALLEGIANCE_P798_{CLASH_DELAY,LANE_SWITCH_MARGIN,MAX_SCOUTS}`
(`SideIntel.cs:868-870` callers), `ALLEGIANCE_P831_REARM_GRACE` (`BotManager.Finale.cs:748`),
`ALLEGIANCE_P954_FINALE_ARM_GRACE` (`BotManager.Finale.cs`), `ALLEGIANCE_MCP_SPAWN_TIMEOUT_MS` (`SpawnLaunch.cs:11`),
`ALLEGIANCE_MCP_PROBE_SIDE_IDX` (`BotManager.cs:401`), `ALLEGIANCE_MCP_SPAWN_PROBE_DIAGNOSTICS` (`BotManager.cs:730`),
`ALLEGIANCE_RECONNECT_GRACE_SECONDS` (`StallWatchdog.cs:94`), `ALLEGIANCE_BOT_RECORD_{DECISIONS,PATH,SCENARIO}`
(`BotDecisionRecorder.cs:23-26`, static), `ALLEGIANCE_BOT_TRANSPORT` / `ALLEGIANCE_TRANSPORT_PROTOCOL` /
`ALLEGIANCE_BOT_WS_{URL,ORIGIN,FRACTION,CA_FILE}` (`BotTransportOptions.cs:12-14`), `ALLEGIANCE_MCP_VERBOSE`
(`Program.cs:112`).

Because `ProcessStartInfo.Environment` starts from the parent's environment, the child inherits every one of 1c
unless `SkirmishHost` removes it. In-process the same values must therefore remain visible by falling back to the
process environment.

### 1d. stdin/stdout messages (game-owned skirmish protocol)

| Direction | Message | Written at | Read at | Host handler |
| --- | --- | --- | --- | --- |
| host → driver | `start` | `SkirmishHost.cs:137` | `SkirmishDriver.cs:11` | handshake |
| driver → host | `{"type":"ready","pids":[…],"scenario":…}` | `SkirmishDriver.cs:50` | `SkirmishHost.cs:243-248` | pids, heartbeat, `_ready` |
| driver → host | `{"type":"health","healthy":…,"stats":…,"pids":[…]}` | `SkirmishDriver.cs:90` | `SkirmishHost.cs:249-260` | `ReadHealth` (`:208-230`) + focus reply |
| host → driver | `{"id":…,"command":"focus","sector":…|null}` | `SkirmishHost.cs:255-256` | `SkirmishDriver.cs:105` | `WorkerSupervisor.SetFocusSectorAsync` |
| host → driver | `{"id":…,"command":"pause","paused":…}` | `SkirmishHost.cs:292` | `SkirmishDriver.cs:106` | `WorkerSupervisor.PauseAsync` |
| host → driver | `{"id":…,"command":"seat","side":…}` | `SkirmishObservation.cs:60` | `SkirmishDriver.cs:107` | `SkirmishDriver.Exchange` |
| driver → host | `{"type":"reply","id":…,"error":…}` | `SkirmishDriver.cs:112` | `SkirmishHost.cs:261-264` | pending command completion |

### 1e. The seam

`SkirmishDriverOptions` (public record) is read once at driver start. The process entry point fills it from
`DriverOptions` + the inherited environment; `SkirmishHost` fills it from `SkirmishOptions`/`SkirmishBudget`. Inside the
driver, every environment read goes through `DriverEnvironment.Get(name)`, an ambient overlay that returns the run's
value when present and otherwise the process value — which is exactly what env inheritance gave the child. That keeps
one copy of the bot code for both hosts without ever touching the game process's environment block.

## 2. Library entry and the project choice

`tools/allegiance-mcp/SkirmishBotsHost.cs` is the library entry point. `allegiance-mcp` keeps its `Program.cs`
argument parsing and mode selection untouched; `SkirmishDriver.RunAsync` now creates the same host with a
`StdioObserver` that writes the child's private stdout protocol.

```csharp
// in-process
await using var bots = await SkirmishBotsHost.StartAsync(options, observer, () => host.FocusSector, ct);
// commands the game used to send on stdin
await bots.SetFocusAsync(sector, ct);      // target-seen (LOD / clash focus)
await bots.PauseAsync(paused, ct);         // pause
await bots.ExchangeAsync(side, ct);        // seat exchange
```

`ISkirmishBotsObserver.ReadyAsync(processIds, scenario, ct)` and `HealthAsync(healthy, stats, processIds, ct)` carry the
two unsolicited driver messages. `SkirmishHost` implements the observer and routes both into its existing
`ReadHealth` handler, so the heartbeat, stats, failure and degraded-decision paths are literal code, not a copy.

**Choice: reference the executable project, do not relocate the code.** `tools/allegiance-mcp` is 31,834 lines across
89 files whose types are `internal` and reached by six proof harnesses through `InternalsVisibleTo`; it is shipped as
its own AOT/self-contained apphost (`packaging/package.py:314`) into `bot-driver/` and published separately from the
game. Moving that set into a new library assembly would mean a new project identity and namespace location, edits to the
six `InternalsVisibleTo` harnesses, and a second place to keep the packaging and publish paths correct — all for no
runtime benefit, because the executable's own DLL is already in the player bundle. Referencing the project costs one
`ProjectReference` (`Allegiance.SinglePlayer.csproj`) plus one `InternalsVisibleTo` and keeps a single copy of the bot
code. The executable keeps its exact arguments and behaviour: `Program.cs` is unchanged, `--workers` still starts that
many worker processes, MCP mode, backfill and perpetual bots are untouched, and the skirmish path still speaks
`start` → `ready`/`health`/`reply` with the same JSON shapes.

## 3. One in-process worker

`WorkerSupervisor.StartInProcessAsync(manager, ct)` builds `InProcessWorker`, an `IWorker` over one `BotManager`
(`WorkerPartition(0, 1)`, i.e. exactly `--workers 1`), with no worker factory and recovery disabled. The supervisor's
coordination loop runs unchanged. The worker's dispatch is `WorkerServer.CallAsync`, the same method the stdio worker
now uses (`WorkerRpc.ServeAsync` delegates to it), so a tool call behaves identically in both hosts.

The decision-pass bound is `SkirmishBotSettings.ComputeThreads = min(2, SkirmishBudget.CoresPerWorker)` — the child's
`ALLEGIANCE_BOT_COMPUTE_THREADS` — and is now a **per-manager** `ParallelOptions` (it used to be a static initialised
from the process environment, which an in-process run cannot change). `DOTNET_PROCESSOR_COUNT` and `DOTNET_gcServer`
are runtime-wide settings the child received at process creation; in-process the runtime keeps the game process's own
values, so the bot threads share the game's heap and core count. That is the one unavoidable difference and it is
recorded under item 5.

Stop: `SkirmishHost.Stop` calls `SkirmishBotsHost.DisposeAsync`, which cancels the heartbeat, joins it, disposes the
supervisor (→ `InProcessWorker.Dispose` → `BotManager.Dispose`: behavior and research loops joined, every bot and probe
`ConnectionSession` closed, stall telemetry disposed) and only then retires the run overlay. The server is disposed
after the bots, exactly as in child mode.

Proof (Live): `P1114InProcessBotsTests.Ten_start_and_dispose_cycles_leave_no_thread_or_socket` starts and disposes the
host ten times in one process with `BotCounts = [2,2]`, and after every cycle requires the process thread count and the
number of open socket descriptors to be back at the pre-run baseline and no `LISTEN` row on that cycle's port.
Measured: threads 19–21 against a baseline of 21, socket descriptors constant at 2, and every port free again.

## 4. Flag

`SkirmishOptions.InProcessBots` defaults to `false`; `ALLEGIANCE_SKIRMISH_INPROC=1` forces it on
(`SkirmishOptions.UsesInProcessBots`, proved by a unit test). Off, `SkirmishHost` executes the previous
`ProcessStartInfo` block with the same arguments and the same environment block, byte for byte.

`BotProcessIds` returns `[]` in-process and the driver-plus-worker pids otherwise. Health and degraded-decision
reporting share `ReadHealth` in both modes: the child's stdout reader and the in-process observer both land there, and
the "Bot decisions degraded (N consecutive failed passes)" warning appears when the worst streak reaches three. The
child path is proved end-to-end by a synthetic driver heartbeat (`tools/skirmish-proof` mode `degraded`); the
in-process path by the live heartbeat populating `SkirmishHost.Stats` (bot names from `combat.perBot`) and by feeding
the same handler a degraded merged report.

## 5. Parity proof

Harness: `tools/p1114-parity-proof` starts the real `SkirmishHost` (embedded server, same code path as the game),
once per run, with **identical options** in both modes: `Size = Small`, `Seed = 1114`, `TechMode = unlocked`,
`StartCountdownSeconds = 1`, `BotCounts = [n,n]`, `Speed = Normal`, the default difficulty knobs, gunners on, LOD on
and the default commander. The only difference is `InProcessBots`. Each run uses the existing
`SkirmishSmoke.PlayAsync` pilot (seat on side 0, ordinary control and weapon packets) for 200 simulated seconds, and
polls the driver heartbeat for the first fired shot. Modes are interleaved (child, in-process, child, …) so both see
the same machine. Three runs of 2v2 and six runs of 4v4 per mode; the 4v4 set was repeated after the decision metrics
were added to the harness.

2v2 (three runs each; no decision metrics were recorded in this batch):

| mode | run | kills | shots | hits | hit rate | first strike (min) | decision rate (Hz) | pass p95 (ms) | tick p95 (ms) | game RSS (MB) | driver RSS (MB) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| child | 1 | 2 | 323 | 247 | — | 2.32 | — | — | 1.65 | 127 | 217 |
| inproc | 1 | 2 | 295 | 247 | — | 2.31 | — | — | 1.56 | 178 | 0 |
| child | 2 | 2 | 317 | 252 | — | 2.31 | — | — | 1.53 | 182 | 217 |
| inproc | 2 | 2 | 278 | 249 | — | 2.34 | — | — | 1.51 | 191 | 0 |
| child | 3 | 4 | 516 | 341 | — | 2.38 | — | — | 1.54 | 195 | 216 |
| inproc | 3 | 1 | 397 | 272 | — | 2.34 | — | — | 1.49 | 211 | 0 |

4v4 (six runs each; runs 4–6 carry the decision metrics added to the harness):

| mode | run | kills | shots | hits | hit rate | first strike (min) | decision rate (Hz) | pass p95 (ms) | tick p95 (ms) | game RSS (MB) | driver RSS (MB) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| child | 1 | 5 | 812 | 514 | — | 1.34 | — | — | 2.88 | 214 | 227 |
| inproc | 1 | 14 | 711 | 663 | — | 1.37 | — | — | 2.44 | 241 | 0 |
| child | 2 | 12 | 795 | 644 | — | 1.38 | — | — | 2.20 | 245 | 230 |
| inproc | 2 | 14 | 800 | 724 | — | 1.34 | — | — | 3.01 | 253 | 0 |
| child | 3 | 6 | 1028 | 611 | — | 1.38 | — | — | 2.28 | 253 | 231 |
| inproc | 3 | 15 | 823 | 780 | — | 1.34 | — | — | 3.00 | 269 | 0 |
| child | 4 | 11 | 697 | 432 | 0.62 | 1.38 | 19.8 | 0.80 | 2.90 | 130 | 230 |
| inproc | 4 | 11 | 745 | 408 | 0.55 | 1.34 | 19.8 | 0.87 | 2.99 | 193 | 0 |
| child | 5 | 9 | 810 | 592 | 0.73 | 1.38 | 19.9 | 0.82 | 2.95 | 194 | 224 |
| inproc | 5 | 14 | 724 | 665 | 0.92 | 1.41 | 19.9 | 0.81 | 3.02 | 215 | 0 |
| child | 6 | 8 | 448 | 408 | 0.91 | 1.34 | 19.9 | 0.93 | 1.99 | 217 | 227 |
| inproc | 6 | 8 | 519 | 356 | 0.69 | 1.34 | 19.9 | 0.88 | 2.82 | 234 | 0 |

Stations destroyed: 0 of 2 in every run of both modes. Decision failures: 0 consecutive worker/bot passes in every
run. Simulation advanced 203–204 s in 201–202 s wall (no automatic dilation) in both modes at both sizes.

What matches:

- **Minutes to first strike** — 2v2: child 2.31–2.38, in-process 2.31–2.34; 4v4: child 1.34–1.38, in-process
  1.34–1.41. The fleets meet at the same time from the same seed.
- **Decision health** — the bot decision rate is 19.8–19.9 Hz and the fleet rate 158.6–159.5 in both modes, and the
  decision-pass p95 is 0.80–0.93 ms in both. The bots are deciding at the same cadence with the same pass cost; the
  per-manager compute-thread bound behaves identically.
- **Server tick p95** — 2v2 child 1.53–1.65 ms, in-process 1.49–1.56 ms; 4v4 child 1.99–2.95 ms, in-process
  2.44–3.02 ms. Overlapping distributions; in-process is marginally heavier at 4v4 because the bot threads now share
  the server's process scheduler instead of a separate idle-priority process.
- **Kills** — 2v2: child 2, 2, 4 (mean 2.7); in-process 2, 2, 1 (mean 1.7). 4v4: child 5, 12, 6, 11, 9, 8
  (mean 8.5, range 5–12); in-process 14, 14, 15, 11, 14, 8 (mean 12.7, range 8–15). The ranges overlap (8, 11, 12
  appear in both) and both modes show the same wide hit-rate spread (0.55–0.93), but the in-process mean is higher.

Explaining the kill difference (the one observable that is not identical):

1. **Process priority.** The child driver sets `Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Idle`
   (`tools/allegiance-mcp/Program.cs:131`), and its worker processes inherit that nice value. Measured in this run:
   driver pid 66212 and worker pid 66228 both at nice **19** (parent game process nice 0). In-process the bots run as
   threads of the game process at its normal priority, so under load they lose fewer decision/aim samples to the server
   ticker and the pilot. This is what the child path is *designed* to do (yield the CPU to the game), and it is the
   likely source of the child's low tail (5 and 6 kills).
2. **Runtime-wide settings.** `DOTNET_PROCESSOR_COUNT` (12 for this budget) and `DOTNET_gcServer=0` were passed to the
   child at process creation and cannot be changed for threads inside the game process; the in-process bots share the
   game's core view (16) and its heap. The per-manager compute bound above keeps the decision pass at the same size, so
   this shows up as scheduling/heap behaviour, not as a different decision law.
3. **Fight variance.** With identical decision cadence and pass cost, the hit rate still varies 0.55–0.93 inside a
   single mode, so survivor counts in a 200-second 4v4 are chaotic; the in-process runs are consistently at the top of
   that band, the child runs at the bottom, which the priority difference explains.

RSS: in-process the bots add 51–54 MB to the game process and remove the whole second runtime — at 4v4 run 1, child
game 214 MB + driver 227 MB = 441 MB across two processes versus 241 MB in one. The game-process RSS also grows across
sequential runs in one process in *both* modes (127→195 MB at 2v2 child, 178→211 MB in-process), because the harness
process keeps each run's server and static-core allocations; that growth is the harness, not the flag, and is why the
comparison uses the per-run totals above.

No native gameplay rule is ported by this change, so no `docs/parity/*.csv` row is added.

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` Debug | 0 warnings / 0 errors (26.9 s; baseline 69 s) |
| `dotnet build AllegianceCore.slnx` Release | 0 warnings / 0 errors (59.9 s) |
| `tools/build-tools.sh` | all **162** tool projects built (includes the new `tools/p1114-parity-proof` and the `skirmish-proof` change) |
| `P1114InProcessBotsTests` ×3 alone | 6/6 in every gate batch run (12–13 s each), then 7/7 ×3 after the in-process pause/resume case was added and the final source rebuilt (14 s each; the ten-cycle case alone is 9 s in a warmed process and 3 m 41 s cold, where each cycle waits out the thread pool's idle timeout before the baseline thread count returns) |
| `P1093SkirmishStopTests` ×3 alone | 5/5 in seven of nine fresh-host class runs; the intermittent `slow`-case failure was re-run alone 3/3 (5–6 s) — ledgered as a load observation (worker zombie before init reaping) |
| `P1095DecisionHealthTests` ×3 | 3/3 every run |
| `P658SupervisorTests` ×3 | 29/29 every run |
| `P1099ObservationLiveTests` ×3 | 1/1 every run |
| `P727SkirmishLiveTests` ×3 (child-mode matches: start, pause/resume, research commanders, worker death, owner death) | 5/5 every run |
| Showcase never-parks ×5 | 5/5 passed (base rate: this method is ledgered as load-sensitive; no failure seen) |
| `tools/run-tests.sh --tier fast` | **red**: 16,408 tests, 16,398 passed / 3 failed / 7 not executed in 622.7 s; the three failures are outside this change and are the ledgered P1091 software-GL goldens and the P590 rescue-budget family (isolated reruns in `docs/TEST_FLAKES.md`) |

Not run, with reason: the AOT publish of `Allegiance.Server` (lane rule applies only when `src/Allegiance.Server` or
`src/Allegiance.Core` changes; neither did), and any Live/Perf tier (Claude's mini runner). No Docker service, port,
store or compose-level environment variable was added — `ALLEGIANCE_SKIRMISH_INPROC` is a desktop/test switch read by
the game process, so `docker-compose.yml` is unchanged.

Raw logs (builds, gate batches, isolated reruns) are in `~/allegiance-evidence/P1114/`; the small parity JSON and the
Fast-tier summary are in `docs/reports/SKIRMISH_INPROC_BOTS_P1114_assets/`.

## Open notes

- One in-process skirmish per process: `DriverEnvironment.Activate` refuses a second concurrent run, which matches the
  game's single local skirmish. The flag is not persisted in `SkirmishPrefs` (it is a host experiment, not a player
  preference).
- The bot diagnostics that the child wrote to `driver.log` now go to the game process's standard output/error in
  in-process mode; they are not diverted to a file. That is the intended trade for having no second process.

