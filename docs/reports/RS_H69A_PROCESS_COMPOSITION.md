# RS-H69A process composition

Base `7056cc30 RS-H66: capture, counters and parsers (service::metrics)` (`git log --oneline -1 base/rs-h69`). Codex lane. Started **2026-12-10T03:36:57Z** (`date -u`). No commits or pushes.

## Brief items

| Item | Status | Start / end UTC (2026-12-10) | Actual evidence |
|---|---|---|---|
| 1 Process owner and listeners | not done | 03:36:43 / 04:45:19 | `main` owns H24/H36 clock/cold boot, H26 ingress, H53/H57 sessions, H60 publication, TCP/WS/ADU2/LAN IO and directory workers. Synthetic ordered transport proof passes. Live sim/rule/visibility/event adapters and a Rust Brotli producer remain missing; normal `games` config is refused before bind. |
| 2 Signals and stdin EOF | done | 03:36:43 / 04:40:05 | Real `/dev/null` logon; SIGINT and SIGTERM exit 0 with H65 receipt. `process-test-final-{1,2,3}.log`: **5/5 ×3**. Services proof: both processes serve after console EOF, register, answer LAN, SIGINT and DELETE. No `StdinEof` trigger is wired. |
| 3 Continuity hooks | not done | 03:36:43 / 04:45:19 | H70 external fault: Rust and C# **sameSeat=true**. Address guard test passes before H65 comparison. H52 → publication → rotation → H67 `on_game_over` test passes once; automatic live victory still has no world adapter to invoke it. |
| 4 Unchanged consumers | not done | 03:36:43 / 04:45:19 | `external-final.log`: **10/14** pass. TCP/WS browser companion, WS proof and both HUD captures equal under H70 normalization; both reconnect faults pass. Four private-world UDP comparisons fail on extra C# periodic packets. Nine consumer/core assemblies have identical before/after hashes. |
| 5 Process oracle | done | 03:36:43 / 04:44:44 | `process-write-udp-first.log` then `process-strict-final.log`: **PROCESS_ORACLE_PASS**, including both compiled controls. Ordered TCP/WS join+resume and UDP fresh join; all listeners together with cross-transport continuity, fake-lobby bodies, console, discovery and exit. Strict rebuilt after moving scratch outputs aside; expected data lives in `tools/rs-process-oracle/goldens/process.json`. |
| 6 Ledger/parity/glossary | done | 03:36:43 / 04:44:28 | Classifier: one audit row, **41 files outside watched contracts**. **6 appended PENDING/RS-H69 rows**, **606 rows ×11 fields**, original prefix preserved, quoted commas/LF validated. Parity **9 rows validated**, all test-only (0 production credit); glossary **1,849 links OK**; manifest **26 owned files, 0 shared pins**. |

All starts include the shared brief/source review at the first recorded `date -u` checkpoint. Workstreams overlap. End checkpoints are actual `date` reads, not artifact mtimes.

## Scope and remaining composition gaps

This is an **incomplete RS-H69A**, not a production server certification. The executable runs explicit process fixtures; normal configured games are refused instead of advertising an incomplete simulation. RS-H69B's coverage audit cannot replace the remaining H69A wiring.

| Boundary | Closed or exact missing piece / owner |
|---|---|
| TCP/WS/UDP listeners | H25 reader and H27 writer; H30 Upgrade/subprotocol/physical+source leases and H31 binary framing; H28 Hello/Challenge/Confirm/Accept plus H29 output scheduler. Socket IO stays on one IO owner. |
| Cold load/tick | Explicit synthetic fixture loads H19 core/map, H23 population, H24 world ownership and H36 stages. The join-world projection is separately frozen from the production C# probe. Runtime entity adapters into H35–H59, H50 visibility and H61–H63 outputs remain **RS-H69A** work. No placeholder stage hook is claimed as gameplay. |
| Dependency stop | H16's `wire/extensions.rs:27-33,1285-1291` only borrows/re-emits compressed 992/996 payloads. Dynamic mission briefing requires the Brotli encoder used by C# `Wire/MissionBriefingInfo.cs:60-69` and `ResearchBriefing.cs:26-35`; H53/H58 obtain it from a C# host. No safe Rust encoder exists in the fixed interfaces/dependency graph. A standalone dynamic producer needs another dependency; the brief explicitly says to stop and report that case. None was added. This blocks full H69A alongside the remaining world adapters; prebuilt fixture bytes do not close it. |
| Reconnect | Composition retains a logical seat while mapping a replacement physical socket. H57 owns the park/rejoin/expiry decision and token; H53 replays its current seat. One unavoidable additive accessor, `JoinSession::replay_join`, reuses the existing burst, resets the new connection's join cookie and clears recipient latches. Its changes do not split a doc comment. |
| Periodic output | Full private-world UDP join differs at message 334/335 (382 Rust vs 389 C# messages). A public mixed run in TCP→WS→UDP order also receives C# FMID 176 before UDP LOGON (`process-write-mixed.log`), absent in Rust. No packet filtering was added. H69A must compose H62/H63 output. The accepted mixed script explicitly orders UDP fresh join first, then TCP/WS resumes; it does not certify the failing reverse order. |
| Admin credentials | H34 per-address guard wraps H65 before its secret comparison; mapped IPv4/IPv6 share the proper source key. H65 exposes failure/success effects, so no service accessor was needed. Full relocation/social/world mutation remains in the missing H69A world adapters. |
| Updates | H68 apply runs before listener boot; H67 gate runs on its own worker. `MatchEnd` consumes H52 output and enforces publication → caller's H52B rotation hand-off → update permission. Test proves the real gate executes exactly once. Automatic live match completion/rotation remains unconnected. HTTPS updates require the existing opt-in `update-https` feature. |
| Directory/provisioning | Complete registration JSON, DELETE and LAN reply match for the one-mission fixture with `maxGames: 1`; H64 heartbeat client is reused. Player-game polling/claims/completion relay and authenticated enrollment are absent from composition (H64→H69A). The fixture has no spare provisioning capacity; larger-capacity production service behavior is unproved. |
| Unsupported settings | Identity/enrollment, inbound journal, capture, civ strategy, receive predecode, profiler/broadcast telemetry, player-name publication, play log, admin world cheats/debug/test harness/unlock are refused when enabled. Normal live games remain refused. No Docker/backend switch or C# production seam was added. |

The only new direct dependency is `signal-hook = "=0.4.6"`, default features disabled (Cargo registry checked during the run). Main and library retain `#![forbid(unsafe_code)]`; no handwritten signal FFI was added. The parity sheet classifies native behavior, C# port policy and H69A ownership choices with source citations.

## Verification

| Check | Actual result |
|---|---|
| Solution build | **pass: 0 warnings / 0 errors**, `-p:NuGetAudit=false`; writable temporary NuGet package/cache roots with the existing read-only fallback. `solution.log`. |
| `tools/build-tools.sh` | **pass: all 217 tool projects built**. `build-tools.log`. |
| New process tests | **5/5 ×3**, actual executable EOF/signals, same-seat TCP replacement, address limit, H52/H67 ordering and LOGOFF echo before close; 04:40:03–04:40:05 UTC. |
| Format/clippy | **pass**, final `cargo fmt --check` and workspace/all-target clippy with warnings denied; 04:40:02–04:40:03 UTC. |
| Rust workspace 3× | **698 passed / 1 failed / 2 ignored ×3**, 110 result blocks/run, 04:40:05–04:47:30 UTC. Uses `--no-fail-fast` to execute every target. H17 `config_compat.rs:159` requires `ServerConfig.Port` in the old startup refusal; the next assertion requires the removed generic runtime stub. Existing tests are outside this lane's edit scope; no test or golden was weakened. |
| `cargo deny --locked check` | **unavailable**: Cargo reports `no such command: deny`. No substitute audit result claimed. |
| H70 adapters/default smoke | **pass**: parser 20 / launcher 4 / generated help 6; smoke 6 external-consumer checks, retaining its explicit old WS/UDP capability gaps. Default `join_serve` behavior preserved. `clients-check.log`, `clients-smoke.log`. |
| Existing admin oracle | **pass**, four scenarios and both controls; live retry **pass**, SIGTERM → DELETE → receipt → exit 0. Initial live run failed: fake lobby never saw POST. Retry corrected the temporary lock/execution wrapper before launching the live test. No oracle source was changed. |
| Existing join oracle | **pass write → strict → live**: 12 scripts / 86 rows / 5,532 packets; both controls caught. Live join-sync bytes equal (the existing oracle excludes post-burst periodic frames). `join-{write,strict,live}.log`. |
| Existing events/resume | **pass**: events 121 tapes and live 34 frames / two clients / two sides / four audited inputs; resume 12 scripts / 65 rows / 69 packets. `events-{check,live}.log`, `resume-check.log`. |
| Existing directory/metrics | **pass**: directory 190 rows plus actual live registration/heartbeat/disconnect; metrics 23 tapes. `directory-{check,live}.log`, `metrics-check.log`. |
| New process oracle | **pass write → strict**, both compiled controls caught and named: EOF drain → `scenario=stdin-dev-null step=logon field=process.alive`; fresh seat on resume → `scenario=tcp step=reconnect field=shipId/sameSeat`. Only two message clock fields are zeroed; original CRCs checked and normalized CRCs recomputed. Endpoint ports and shutdown tick/overrun counts are explicitly normalized for services. |

All log names above are relative to ignored `.scratch/rs-h69/`. Named .NET executions waited for `/tmp/allegiance-test-tiers.lock`; no `check.py` was wrapped in `flock`. Older scripts without a lock used an external wrapper gating only their .NET executions. No pre-existing oracle source/manifest needed refreshing. No C# production seam was added, so the conditional extra C# test tiers were not run.

Public inputs are synthetic; core/map are byte-identical copies of the existing population fixtures. Private H53 probes, Classic/Modern artwork captures, runtime paths and raw logs stay ignored in scratch. New public files total **under 410 KB**, below 2 MB. Worktree additions scan: **0 secrets, personal emails, absolute home paths or private IPs**. `git diff --check` and new Python syntax checks pass. No commits, pushes or stash.

Final verification checkpoint: **2026-12-10T04:48:27Z** (`date -u`); stopped at the brief's dependency boundary, with items 1/3/4 explicitly not done.
