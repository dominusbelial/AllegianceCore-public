# RS-H05b — Rust server port: replay driver boots from config + seed + tape only (real-run tapes for the V1 rows)

Session 5b. Base: `42e3aee4` (master `3cb4ded7` + the V1 `--skip-draw` review fix). Oracle C# SHA:
`85ec8623`. Report created at 21:35 and kept current; the work window is **21:26 → 22:50 local**
(UTC−05). No Rust code, no game-rule/wire/draw-order change, no 10,000-tick gate drive, no push,
no commit; every change is in the working tree.

## Brief items

| # | Item | State | Evidence |
|---:|---|---|---|
| 1 | Config-boot replay mode: `record`/`drive` accept a real `server.json` + seed; recording runs the real `Server.Boot(config)` path with its initial population; the tape sidecar carries the config bytes (SHA-256) + seed + build and a replay refuses a mismatch; replay boots without a listener and injects only taped inputs; no world mutation outside config + tape; seams listed with a Rust rationale; boot draws deterministic from the seed; synthetic `Scenario` unchanged | **done** | `tools/rs-oracle/runner/ConfigBoot.cs` (new: config load, sidecar, real-bot population, counters), `Scenario.cs` (`WorldMode.Config` boot + replay), `Program.cs` (`--config/--seed/--script`, sidecar write, `CONFIG-MISMATCH` exit 3), `Driver.cs` (config child arguments), `Server.Replay.cs` (`TestReplayNoListener`), `Server.Lifecycle.cs` (skip listener + discovery in a replay only), `TcpTransport.BeginHostWithoutListener` (server half, no socket). Seam table: `tools/rs-oracle/runner/V1.md` §"Test seams" and below. Synthetic path untouched: `RSH05ReplayTests` 9/9 × 3; sidecar/refusal runs quoted below |
| 2 | Real peers for recording: an in-repo headless client/bot over the real transport, recipe documented | **done** | `ConfigBoot.BotPopulation` drives in-repo `Allegiance.Bot` clients (`src/Allegiance.Bot/Bot.cs`, the live-test headless client) on a real `TcpTransport` socket: connect → LOGONREQ (fixture bearer for the warp row) → SET_CLUSTER → POSITION_REQ → per-row script. `runner.csproj` adds the Core-only `Allegiance.Bot` reference. Recipe: `V1.md` §"Recording more tapes". Bots armed at tick 5–7 in every recording (`[rs-h05b] bots armed at tick N`) |
| 3 | Four V1 tapes from fixed configs under `tools/rs-oracle/runner/v1/` (tapes not committed): (a) tie collisions, (b) cross-sector transfers, (c) loss/backpressure, (d) rotation; each situation recurring within 10,000 ticks, proven with counters | **done** | Configs `v1/tie.json`, `v1/warp.json`, `v1/budget.json`, `v1/rotation.json` (all seeds fixed: `benchmarkSeed`= `civSeed`= `mapGen.seed`). 10,000-tick recordings: tie **9,998 tie drains / 30,030 equal-time frame pairs**; warp **249 sector transfers**; budget **7,602 refused frames / 393 carried-lane drains / max deferred 1,792**; rotation **1 rotation**. JSON lines: `~/allegiance-evidence/RS-H05b/recurrence-10k.log` |
| 4 | Smoke, not the gate: record + drive ≤1,000 ticks (2,000 rotation) per config with no divergence, plus one negative control per config after the situation occurs | **done** | tie: 1,000 ticks `divergence:null`; warp: 1,000 `null`; budget: 1,000 `null`; rotation: 2,000 `null`. Negative controls: `--perturb-offer 100:1:30` / `120:1:30` / `400:1:30` / `500:1:30` each stops at the injected tick, `offers[0]`, peer 1, offset 30, FMID 179. JSON: `~/allegiance-evidence/RS-H05b/{drive,negative}-*.out`, timings `matrix-timings.log` |
| 5 | `V1.md` rewrite: exact commands per row, expected counters, measured run time, how to read output; the "tape-shaped" claim removed | **done** | `tools/rs-oracle/runner/V1.md` rewritten (12,615 B): config-boot commands, sidecar/refusal table, four-row counter table (10k recurrence), measured smoke table, negative controls, seam table, recording recipe, `v1/smoke.sh` matrix, synthetic-mode note |
| 6 | Tests: config-boot C#↔C# no-divergence (Live if >10 s) and a config/seed mismatch refusal (Fast); existing RSH05 tests unchanged and passing | **done** | `tests/Allegiance.Core.Tests/Determinism/RSH05bConfigBootTests.cs`: `Config_boot_record_and_two_fresh_replays_agree_over_the_whole_tape` (150 ticks, Fast: 3 s total) and `Config_boot_replay_refuses_a_foreign_config_seed_or_missing_sidecar` (Fast, exit 3 on changed config bytes / other seed / missing sidecar). RSH05 + new: **11/11 × 3** alone |
| 7 | Ledger + glossary: glossary bullet; `changes.csv` rows (owner RS-H05b, `PENDING`) via `classify_changes.py --from 42e3aee4 --to <WIP>` | **done** | 12 rows appended (`commit=PENDING`, owner `RS-H05b`): the 2 drafted crosswalk rows (`TcpTransport.cs`, `Server.Lifecycle.cs`) plus the new/changed files outside the watched set; `classify_changes.py --check` exit 0 (`outstanding=43 older-than=0`, all pre-existing). `GLOSSARY.md` bullet; `check-glossary-links.py` OK (1,438 paths). Draft: `~/allegiance-evidence/RS-H05b/` (dangling commit object, no ref moved) |

## Clock times per item (−05, `date`/artifact mtimes)

| # | Start | End | Notes |
|---:|---|---|---|
| 0 | 21:26 | 21:40 | brief, lane rules, AGENTS/GLOSSARY, plan §4, H05 report, runner sources |
| 1 | 21:40 | 22:12 | `TcpTransport.cs` 21:40, `Server.Replay.cs`/`Server.Lifecycle.cs` 21:44, `ConfigBoot.cs` 21:56→22:05, `Driver.cs` 21:50, `Program.cs` 22:08, `Scenario.cs` 22:17 (tap gate fix) |
| 2 | 21:50 | 22:00 | `BotPopulation` (inside `ConfigBoot.cs`), bot seat/arm runs |
| 3 | 21:52 | 22:20 | configs 21:52–22:01; 10k recordings 22:15–22:18; smoke recordings 22:19–22:20 |
| 4 | 22:12 | 22:21 | 4 drives + 4 negative controls (`matrix-timings.log` 22:21) |
| 5 | 22:17 | 22:22 | `V1.md` 22:22 |
| 6 | 22:00 | 22:12 | test file 22:08; 3× runs 22:09–22:12 |
| 7 | 22:22 | 22:25 | `GLOSSARY.md` 22:22, `changes.csv` 22:24 |
| — | 22:25 | 22:50 | gates: solution build 22:25 (41 s), build-tools 22:26–22:34, AOT 22:36 (42 s), RSH02/03/04 3× + P928 3× + RSH05 3× 22:37–22:48, fast tier 22:38–22:48 (`fast: 17696 tests, 598.7s`) |

## What was built

### Config-boot mode (the V1 rows stop being a synthetic fixture)

`ScenarioOptions.World = Config` selects the new path:

* **Record**: `ConfigBoot.Load(configPath, seed)` is the production loader
  (`ServerConfigLoader.Load`) with `BenchmarkSeed` imposed; the server boots through the same
  `Server.Boot(ServerConfig)` `Program` calls, so config validation/precedence, the static core,
  the generated map (config `mapGen.seed`), CVH/landing bays, sides/civs, initial miners and the
  rotation catalog are all the production ones. `BotPopulation` then connects real
  `Allegiance.Bot` clients over TCP; their LOGONREQ / POSITION_REQ / PING / chat frames *are* the
  tape's inputs. `record` writes the tape and `<tape>.json` (sidecar): config file SHA-256, seed,
  ticks, build version, script name.
* **Replay**: boots the same config with `TestReplayNoListener` (transport marked as the server
  half by `TcpTransport.BeginHostWithoutListener`; **no socket**), serves the recorded clock
  (`TestClockPlayback`), and applies only the recorded arrivals/externals through the existing
  host seams (`OnPeerJoined/OnPeerLeft/OnSessionLost/OnReceive(Owned)`, late-ready via
  `TestQueuePendingReceive`/`TestCompletePendingReceive`, console/writer/barrier/timer/cancel
  re-minted from their recorded values). No `PlaceCrowd`, no `SeedPeers`, no harness tick draw.
* **Refusal** (`ConfigBoot.Verify`, before any boot): config-file SHA-256, seed, sidecar build,
  the tape header's oracle SHA and the journal's admission config digest must all match; a
  mismatch exits **3** with `CONFIG-MISMATCH <reason>` on stderr.
* The synthetic manifest world is untouched and is still the fast unit fixture
  (`--manifest`), which is what the existing RSH05 tests exercise.

### Boot draws are a function of config + seed

| Draw | Where | Seed input |
|---|---|---|
| mission/chatter/weapon jitter (`_rand`) | `Server.Lifecycle.cs:78` | `SimulationRandom = new Random(seed)` (the production `benchmarkSeed` path) |
| warp-exit RNG | `Server.Lifecycle.cs:928` | the same seeded instance |
| the mission's own `Random` (treasure/weapon/loot streams) | `Mission.Assemble` (called with `SimulationRandom`) | the same seeded instance |
| generated-map seed | `Server.Lifecycle.cs:1515` | config `mapGen.seed` (fixed per config) |
| civ selection | `Server.Lifecycle.cs:1433,1486` | config `civSeed` + fixed `civIds` |
| file-map/treasure placement seed | `Server.Lifecycle.cs:1642` | the same seeded stream when no file-map seed is configured |

No world input comes from the harness: the only "extra" the runner hands the server is that
seeded generator (equal to the production seed path), plus the RS-H03 clock playback on replay.

### Test seams the config-boot replay path uses (Rust rationale)

| Seam | Where | Why the Rust server can provide it |
|---|---|---|
| journal + `TestRecordTap` | `Server.Lifecycle.cs` Bind, `InboundJournal.cs` | input-side diagnostic, opt-in, no rule change |
| `TestClockPlayback` | `Server.Lifecycle.cs:887` | injected clock source (the plan already requires injected clocks) |
| `TestJournalMaxBytes` | seam for a long tape | a byte budget, not behaviour |
| `TestOfferPerturbation` | `Server.TickHashes` consumer | comparison-side byte flip; a Rust harness can flip its own digest byte |
| `TestReplayNoListener` / `TcpTransport.BeginHostWithoutListener` | `Server.Replay.cs`, `TcpTransport.cs` | Rust's replay host simply does not start its accept loop |
| `ServerHost.MinPingReplyIntervalMs = 0` | P645 PING echo throttle reads the wall clock | Rust needs an injectable clock for that throttle; the rule is unchanged |
| `TestQueuePendingReceive` / `TestCompletePendingReceive` | late predecode-ready replay | the tape carries the ready boundary; same ingress event in Rust |
| `TestSkipDrain` / `TestHandleTransportEvent` (`--selected-only`) | scheduler-free replay | optional Rust flag/dispatch, no rule change |

No seam touches a game rule; the only wall-clock decision (P645) is pinned identically on both
sides, and the relocate privilege in the warp row comes from the **taped** LOGONREQ bearer
(`Server.Privileges.cs` compares the taped CD key fixed-time), not from live socket state — a
transport-state check would not be replayable.

### One harness defect found and fixed while proving it

A config-boot recording has **real receive threads**, and the journal's record tap fires on the
thread that wrote the record (arrivals are recorded at enqueue time). `BuildTickLine` copied the
shared tap while a receive worker appended to it: the 10,000-tick warp recording died at tick 580
with `Destination array was not long enough` (`Scenario.cs:538`). Fixed by gating the tap append
and snapshotting it (`_tapGate`/`TapSnapshot`); this is a harness bug, not a server one, and the
synthetic path (all on the sim thread) was never affected.

## Proof results (all from the final code, this container)

### Four V1 rows — smoke (record + drive, two fresh replay processes)

| Row | ticks | record | drive | tape | result |
|---|---:|---:|---:|---:|---|
| tie | 1,000 | 2.9 s | 3.8 s | 6.2 MB | `{"divergence":null,"ticksCompared":1000,"lastCommonTick":1000,…}` |
| warp | 1,000 | 2.9 s | 4.0 s | 6.3 MB | `{"divergence":null,"ticksCompared":1000,"lastCommonTick":1000,…}` |
| budget | 1,000 | 4.2 s | 4.0 s | 7.3 MB | `{"divergence":null,"ticksCompared":1000,"lastCommonTick":1000,…}` |
| rotation | 2,000 | 4.7 s | 5.8 s | 9.5 MB | `{"divergence":null,"ticksCompared":2000,"lastCommonTick":2000,…}` |

Recorded counters in those same runs:
tie `tieDrains=997, tieFramePairs=2991`; warp `sectorTransfers=24`; budget `refusedFrames=760,
carriedSegments=33, maxDeferred=1792`; rotation `rotations=1`. (`matrix-final.log`, the final
code, via `v1/smoke.sh`.)

### Negative controls (one per row, injected after the situation occurred)

| Row | injection | reported divergence |
|---|---|---|
| tie | `--perturb-offer 100:1:30` | tick 100, `offers[0]`, `offers/whole`, peer 1, offset 30, **FMID 179**; bisect confirms 100 between checkpoints 50 and 100 |
| warp | `--perturb-offer 120:1:30` | tick 120, `offers[0]`, peer 1, offset 30, FMID 179 (bisect 100→120) |
| budget | `--perturb-offer 400:1:30` | tick 400, `offers[0]`, peer 1, offset 30, FMID 179, packet #257 (bisect 350→400) |
| rotation | `--perturb-offer 500:1:30` | tick 500, `offers[0]`, peer 1, offset 30, FMID 179 (bisect 450→500) |

### Recurrence within 10,000 ticks (recording only — not a gate drive)

`record … --ticks 10000` per config (tapes deleted after counting; 237 MB total transient):

| Row | wall | tape | counters |
|---|---:|---:|---|
| tie | 22.4 s | 59.7 MB | ticks 10,000, arrivals 30,009, drained receives 30,003, **tie drains 9,998**, frame pairs 30,030 |
| warp | 23.0 s | 61.2 MB | arrivals 40,694, **sector transfers 249** |
| budget | 37.9 s | 71.7 MB | arrivals 132,260, drained 130,462, **refused 7,602**, **carried drains 393**, max deferred 1,792 |
| rotation | 22.2 s | 55.4 MB | arrivals 260, **rotations 1** (a match ends and the next world boots) |

## Verification

| Gate | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 errors / 0 warnings (41 s; `~/allegiance-evidence/RS-H05b/build-solution.log`) |
| `tools/build-tools.sh` | **all 169 tool projects built**, 0 warnings (7 m 43 s; `~/allegiance-evidence/RS-H05b/build-tools.log`) |
| Server Native AOT publish (`-c Release -r linux-x64 --self-contained -p:PublishAot=true`) | **succeeded**, **0 IL2026 / 0 IL3050** (42 s; `aot-publish.log`) |
| New + affected tests 3× alone | RSH05ReplayTests (9) + RSH05bConfigBootTests (2): **11/11 × 3** on the final build (`rsh05-3x-final.log`); RSH02 + RSH03 + RSH03Unrouted + RSH04 classes: **31/31 × 3** |
| `P928AllocationTests` both cases (Live) 3× | **both cases pass in all 3 runs** (`supplemental: True` and `False`, 3 s each; `p928-3x.log`) |
| ONE full fast tier on the final code | **17,696 tests, 598.7 s, FAIL** — 4 real failures + 6 slow (>10 s) rows, every one ledgered and outside this diff: `LiveShieldRegenBroadcastTests.Stationary_ship_streams_its_regenerating_shield_over_the_wire` (5/6 isolated runs pass; the one failure is the ledgered *"target shield never dropped below 0.74 (ended 1)"* load flake, `TEST_FLAKES.md:2410,4353`), `P1066NativeSceneTests…allocate_zero_bytes` (13/13 × 3 alone), `P1075PackSchedulingTests.Visible_priority…` (13/13 × 3 alone), and `P1091HudOverlapTests.Painted_mount_rows…` 1920 Classic + Modern (**fails 3/3 alone** with the ledgered software-GL baseline signatures `RGBA 1920 Classic C100F69A43C7A4E8…` / `RGBA 1920 Modern 1093B39B5B9BA161…`; RS-H05 proved the same signature on base `33e5a760`, and this diff touches no HUD/MonoGame/browser file). The 6 slow rows are the same load-only names as the ledger (`SC2Nanite`, `P814Gunner`, `P796VariedLoadout`, `P999CivStrategy`, `P750`, `P1000`). The two new tests passed in the sweep (2 s / 601 ms) |
| `Seams off` — identical packets/state vs master | `Recorder_off_produces_the_same_packets_and_state` and `Recorder_off_hooks_allocate_nothing` (RSH04), `Seams_off_allocate_nothing` (RSH05) all pass in the 31/31×3 and 11/11×3 sets; `TestReplayNoListener` is a default-false field test and `BeginHostWithoutListener` is never called by production |
| `python3 tools/check-glossary-links.py` | OK (1,438 distinct paths) |
| `python3 tools/rs-oracle/classify_changes.py --check` | exit 0 (`outstanding=43 older-than=0`, all pre-existing) |
| Public hygiene | no secrets/personal emails/absolute home paths in tracked code; configs carry no `artPath`; `directory.invalid`/loopback only; the warp config's bearer is a committed fixture token (`rs-h05b-fixture-bearer`), not a credential; CSV LF only (`grep -c $'\r'` = 0); evidence < 2 MB in the report, raw logs outside the repo |

## Notes and limits

* **Only the record side is compared to itself through the tape.** `drive` spawns two replay
  processes (the RS-H05 method): the proof is "same taped inputs → same outputs", which is what a
  Rust↔C# comparison will use. The recording's own state hashes are not cross-checked against the
  replays (a pre-existing property of the H05 driver, unchanged here).
* **The warp row's transfers come from a real chat input** (`relocate`), whose server handler calls
  the same warp-transit body (`RelocateShipToSector`: sector remove/add + `ShipWarped`/SET_CLUSTER)
  that a natural warp uses; `Server.AdminCheats.cs` is a port extension, so the Rust side needs the
  same handler for this tape. Natural NPC flight produced 0 sector transfers in 1,000 ticks on
  these configs (the mines sit in the home sectors), which is why the row drives the transit path
  explicitly.
* **Rotation count is 1 per tape**: after the P439 rebuild the fresh world is `NotStarted` and the
  configs do not enable `autoNextMatch`, so a second draw is not offered. The brief asks for "at
  least once in the run".
* **Config-boot tapes carry no lobby HTTP records**; a tape that has them is refused loudly by the
  replay (the configs configure no lobby). Writer-progress/barrier records are re-minted from the
  tape if a future recording writes them.
* **The player's-eye view is unchanged**: clients are untouched; the only production-visible change
  is a default-false field test in `BindHostAndTransport`.

## Evidence index

| Path | Contents |
|---|---|
| `~/allegiance-evidence/RS-H05b/matrix-final.log` | the final `v1/smoke.sh` matrix: per-row wall times, RECORDED counters and the drive/negative JSON lines |
| `~/allegiance-evidence/RS-H05b/{record,drive,negative}-*.out`, `matrix-timings.log` | the earlier per-row outputs and timings |
| `~/allegiance-evidence/RS-H05b/recurrence-10k.log` | 10,000-tick recording counters |
| `~/allegiance-evidence/RS-H05b/build-solution.log`, `build-tools.log`, `aot-publish.log`, `fast-tier.log` | gate logs |
| `~/allegiance-evidence/RS-H05b/` | ledger draft; the dangling commit object (`263a48157dea0a0d81cc10d512ce9a32b7d3ec76`, tree `0db83ba5…`, no ref moved) built for `classify_changes.py --from 42e3aee4 --to <WIP>` and the `scripts/publish-guard.sh` run (the last file changed after it was this report's own wording) |

Reproduce: `tools/build-tools.sh`; `dotnet build AllegianceCore.slnx`;
`tools/rs-oracle/runner/v1/smoke.sh` (record → drive → negative control for the four rows); `dotnet test tests/Allegiance.Core.Tests --filter
"FullyQualifiedName~RSH05"` (3×); one `tools/run-tests.sh --tier fast` with TMPDIR outside the
worktree.