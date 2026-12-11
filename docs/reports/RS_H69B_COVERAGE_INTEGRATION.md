# RS-H69B coverage audit and family integration

Codex lane; started **2026-12-11T12:14:43Z** (`date -u`). Base:
`090c04db Repin events/process manifests; drop untestable resolved-path assertion`
(`git log --oneline -1 base/rs-h69b`). No commits, pushes or stash.
Finished **2026-12-11T14:07:25Z** (`date -u`), within the five-hour cap.

## Brief items

| Item | Status | Start / end UTC | Evidence |
|---|---|---|---|
| 1 Coverage audit | done | 12:14:43 / 13:45:38 | Final write → strict passes (`audit-final2-{0,1}.log`): **13,315 responsibilities / 532 files**, 270 settings, 354 config contracts, 35 source CLI labels, 52 source environment names (49 manifest entries + 3 explicitly excluded tool/client inputs), 10 console verbs, 186 wire directions, 13 consumer contracts and 14 parser entry points. **0 unowned / 0 unexplained exclusions**. Conditional branches included. |
| 2 Per-family replay | not done | 12:14:43 / 14:06:18 | All twelve tapes execute. Final `--write --verify-findings`: **12/12, 1 equal, 11 findings, 0 harness errors**, 13:48:25–14:03:53 UTC. This flag permits reference creation with known gaps; it is not a parity pass. Fresh default strict **exits 1**, 14:03:54–14:06:18 UTC: **12/12, 1 equal, 11 findings**, plus C# reference drift and changed first-divergence inventory. Source hashes match. Strict acceptance remains unmet; `integration-final-{write,strict}.log`. |
| 3 Defects to owners | done | 12:14:43 / 14:06:18 | All eleven unequal families have machine-readable first divergences and owner assignments in `tools/rs-integration-oracle/findings.json`; source reductions and replay limits below. Corrected economy produces all expected C# responses in both final runs. |
| 4 Negative controls | done | 12:14:43 / 14:06:18 | Real Roslyn overlays reject added function and setting. **Compiled extra mission draw caught at `rng.total.mission`, 31 → 32, with identical outgoing bytes**, in both final runs. `audit-final2-1.log`, `integration-final-{write,strict}.log`. |
| 5 Ledger and glossary | done | 12:14:43 / 14:07:25 | **6 appended rows, all PENDING / RS-H69B including classifier audit**, 702 ledger rows ×11 fields, original prefix preserved, comma quoting/LF validated. Classifier command: `tools/rs-oracle/classify_changes.py --from base/rs-h69b --to WORKTREE --audit-clean`; audit row reviewed to this lane's owner. **14 parity rows validated**, all test-only/0 production credit. Glossary: **1,932 paths OK**. |

## Verification

Evidence stays under `.scratch/rs-h69b/`; public fixtures contain synthetic
inputs only. `src/` production code is read only; only the permitted Cargo
test registration changes.

| Check | Actual result |
|---|---|
| Solution build | **pass, 0 warnings / 0 errors**, `dotnet build AllegianceCore.slnx -p:NuGetAudit=false`; `solution.log`. |
| New rejection tests | **2 Rust tests / 17 Python tests, 3 final runs pass**, 13:30:54–13:30:55 UTC; owned Rust formatting passes. `rust-final-focus-{0,1,2,3}.log`. |
| Rust formatting / clippy | **fail on unchanged source**: `server/bootstrap.rs` quick-play formatting and `field_reassign_with_default` at line 211. Owners RS-H53/RS-H69; no production fix in this lane. `rust-gates-{0,1}.log`. |
| Rust workspace | **884 passed / 0 failed / 2 ignored, three runs**, 119 result blocks each, 12:36:42–12:46:31 UTC. `--workspace --locked --no-fail-fast`, `TMPDIR=/tmp`; `rust-gates-{2,3,4}.log`. |
| Cargo deny | **unavailable**, `no such command: deny`; `rust-gates-5.log`. |
| Tools build | **all 219 projects pass**, 12:45:34–13:03:45 UTC. Initial shader restore hit a read-only NuGet cache; rerun uses temporary writable NuGet/CLI caches and the existing read-only fallback, with `NuGetAudit=false`. `build-tools-safe.log`. |
| Final integration tool build | **pass, 0 warnings / 0 errors**, 14:06:39–14:06:40 UTC, `-p:NuGetAudit=false`; `final-tool-build.log`. |
| Existing process oracle | **PROCESS_ORACLE_PASS**, 12:38:02–13:14:56 UTC: all three transports/mixed orders, controls, dynamic briefings, provisioning, live/session/economy/production/automation/periodic proofs and 130 s flight plus 150 s automatic rotation. No existing oracle source or C# pin changed. `process-oracle.log`. |
| Wire schema / coverage | **pass**: schema strict and `coverage.py --check`, 12:38:04–12:40:59 UTC; `schema-{0,1}.log`. |
| Unchanged clients | **pass, 6 checks**, including the original explicit WS/UDP capability gaps of `join_serve`; `clients-smoke.log`. |
| Required Fast tier | **fail**, 13:48:27–13:59:48 UTC: **17,750 passed / 4 failed / 7 not executed**, 17,761 results; all **9 infrastructure checks pass**. Four failures match `docs/TEST_FLAKES.md`: P1091 Classic/Modern hashes, spectator victim not dead within 4,800 ticks, missile terminal travel **1432.6329 m / expected 1848.558 m**. Five passing tests exceed calibrated **13.955 s** (P796, P814, SC2 Nanite, P999, P750), also ledgered families. No new isolation or cause claimed; `fast-tier.log`, ignored tier summary. |
| Final artifact validation | **pass**, 14:07:25 UTC: ledger prefix preserved; **702×11 fields / 6 PENDING, RS-H69B rows**, current classifier audit, quoted commas/LF, only-owned hash pins, current source hashes and production-path boundary checked. Public additions **<0.4 MB**, 26 files, **0 hygiene hits**; no secrets, home paths, personal emails or private IPs. `validate_final.py`, `hygiene.json` in scratch. |

The brief's known `ServerConfig.QuickPlayBalance` omission is already resolved
on this base: the current manifest marks it supported by **RS-H53**, and
`server/bootstrap.rs:170,211` passes it to `session/join/engine.rs:79`. Fresh
C# reflection currently finds **zero missing settings**, rather than the
historical missing entry described in the brief.

RNG observations use the existing C# `ISimTape` and an observation-only Rust
copy under scratch. Original Rust main is independently driven to test the
observer's effect. C# `RecordingRandom.NextGuidAt` (`TapeSeam.cs:263–271`)
records OS research-epoch entropy without advancing the seeded generator;
those records are retained separately from seeded-stream draw counts.

## First divergences and owners

Final reference creation (`integration-final-write.log`) executes **12/12,
1 equal / 11 findings / 0 harness errors**, with all C# required responses
complete. Default strict is replayed from a fresh observation directory;
expected data remains under the public oracle/fixture paths. These are proof
findings, not production changes or whole-server certification.

| Fixture / boundary | First observed divergence or missing response | Owner / source |
|---|---|---|
| Identity | Exact packet, HTTP, console and seeded draw equality. Mission **31**, map **229**, remaining eight streams **0**. | H34 admission through main. |
| Join/team; social/chat | After the common wire gap below, Rust never answers `PLAYER_READY(45)` / `CHATMESSAGE(23)`. C# does. | **RS-H69**, `server/process.rs:624–858`: only 21 dispatches to chat; 23/45 are absent. C# `Server.Dispatch.cs:609,1925`; H55 kernel remains owned separately. |
| Post-join visibility; admin; movement/fire | First extra C# own `SHIP_STATUS(90)` is absent in Rust: packet **31** on the ordinary fixture, **29** on the live fixture; byte **0**. The two C# status bodies are identical after the named clock normalization. | **RS-H69E**, `server/output.rs:280–338` join acknowledgments/history versus C# `Server.Lobby.cs:5403–5418`; visibility tape reproduces the prefix with logon + position only. Movement/fire inputs still reach both processes. |
| Dock/transit | C# performs the requested launch and consumes **4** mission draws including boot; Rust stays docked with **1**, and no new `SET_CLUSTER` cookie. | **RS-H69F**, `server/live/session.rs:469–477` filters ingress to a subset; 48/184 never reach H43/H44. C# `Server.Dispatch.cs:916–958`. |
| Match/rotation | Both finish and rotate. Counts match (**mission 5, civ 1**), but `rng.draws.civ[0].argumentA` is **0 / 2147483647** (C# `Next()` / Rust `next_max`). | **RS-H52B**, `rules/rotation/select.rs:573–581`, C# `Server.Lifecycle.cs:1427–1435`; typed tape shape differs despite this sample's matching result bits. |
| Metrics | C# emits `[skills] match 1 side 0 snapshot` and the SC1 rows; Rust emits no skill rows. Counts remain **mission 31 / map 229**. | **RS-H69 / RS-H66**: `server/process.rs:1064` consumes the latch but no server adapter calls `Admin::set_skill_rows`; C# `Server.Skills.cs:11–15`. |
| Update staging | C# verifies/stages the signed public literal and makes three feed GETs; default Rust refuses `updates.enabled` before bind. | **RS-H67 / RS-H69**, `server/bootstrap.rs:423–424`: existing feature gate; no new HTTPS dependency or trust override added. |
| Economy/production | Corrected fixture waits for positive `PAYDAY`, self-donates one credit and invests one in the first published bucket. C# emits the transfer and funded bucket; Rust never emits the required transfer `MONEY_CHANGE(60)`. Both have **mission 1**. Initial empty-wallet/invalid-bucket timeout was a fixture error and is not a production finding. | **RS-H69H / RS-H69**, `server/live/session.rs:469–477,523–530` forwards bucket donation 64 but has no player-donation 67 handling; `server/process.rs:857–858` also drops it. C# `Server.Economy.cs:312–390`; H48/H49 kernels remain owned separately. |

Only `SET_CLUSTER.Ship.Time`, `PING.TimeServer`,
`SINGLE_SHIP_UPDATE.Ship.Time`, `SHIP_STATUS.StateTime`,
`HEAVY_SHIPS_UPDATE.Time`, result `PlayerScore.timePlayed`, assigned HTTP
ports and shutdown tick/overrun totals are normalized. Every frame and repeat
remains compared. Live wall-clock admission can also vary between independent
runs; an observer/transcript variance is reported, never accepted as a float
tolerance or a dropped message.

The final write's unmodified-main witness differs from the observed copy in
social/chat at packet **334**, FMID **218 / 176**, after the missing-response
deadline. This invalidates observer equality for that tape; **RS-H69B** owns
that evidence limitation. All twelve final strict witnesses match. Strict
nevertheless rejects C# self-reference drift at economy packet **29**,
FMID **90 / 78**, byte **0** (the earlier run drifted at admin packet **33**,
FMID **57 / 214**). **RS-H69B** owns reproducibility of these independent live
transcripts. These are evidence limits rather than new native rule defects;
they remain failures. No C# production seam was added, no shared source was
pinned, and no existing oracle pin needed refreshing on this base.
