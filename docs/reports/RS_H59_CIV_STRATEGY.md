# RS-H59 — civ strategy and research telemetry

Base `34189d79`; hermes lane. Started **2026-12-09T22:48:17Z**. Finished
**2026-12-10T01:15:00Z** (2 h 27 min, within the 5 h cap). All clocks are actual
UTC `date` readings. No commits, pushes or `git stash`; changes remain in the
working tree. Scratch receipts are under `.scratch/rs-h59/`. The report was
authored from the live receipts at the close of the run; every row records an
actual run.

## Brief items

| Item | Status | Start / end (UTC) | Actual run evidence |
| --- | --- | --- | --- |
| 1. Civ strategy and telemetry (`rules/strategy*`) | done | 2026-12-09T22:48:17Z / 2026-12-10T00:47:59Z | `rules/strategy.rs` + 9 submodules: profile + core-identity fingerprint, 207 routes for civ 18 (C# identical), seeded selection, execution plan, coverage receipts, telemetry, disabled case. Focused `strategy` **7 passed** and `strategy_alloc` **1 passed** (allocations=0 over 10 000 steady-state ticks), 3× alone. |
| 2. Differential C#/Rust | done | 2026-12-09T23:57:13Z / 2026-12-10T00:41:44Z | Strict `check.py`: **13 scenarios / 12 plans / 2 290 routes / 6 receipt rows / 6 research rows**, every f32/f64 compared as IEEE bits and every receipt line as text; pristine C# repeat equal. Explicit draws per scenario, e.g. civ 18 seed 999: primary `1034244357` of 1, counter `696749937` of 1. |
| 3. Negative controls | done | 2026-12-10T00:41:44Z / 2026-12-10T00:43:30Z (re-run 01:12:55Z / 01:14:53Z saved in `.scratch/rs-h59/last-check.json`) | Both compiled mutant crates caught: `primary-drawn-from-the-wrong-digest-bytes` at scenario `civ-1`, field `choice.primary.id`; `coverage-receipt-drops-one-event` at scenario `receipt`, step `flush-1`, field `line`. |
| 4. C# goldens | done | 2026-12-10T01:04:16Z / 2026-12-10T01:05:02Z | `P999CivStrategyTests` **15/15 ×3 alone**, `P942ResearchTelemetryTests` **2/2 ×3 alone** (artwork, shared test lock); combined re-run **17/17**, zero failures/skips. |
| 5. Ledger and glossary | done | 2026-12-10T01:05:00Z / 2026-12-10T01:15:00Z | Classifier audit row plus 4 rows appended, commit `PENDING`, owner `RS-H59` on all 4; Python `csv` validation: **582 rows, every row 11 fields**, LF only. Glossary bullet added; `check-glossary-links.py` green after the report. |

## Delivered policy and boundaries

These are **C#-port policies**, not native rules: native has no server-side civ
strategy (the native AI is `Wopr`/drones and the human commander). P942 research
attribution; P999/P1000 civ profiles and portfolios; P1001 execution plans.
Native parameters read are only the decoded `Igc/igc.h` civ/tech fields
(civ masks/attributes 2071-2084; bucket cost/time scaling `bucketigc.cpp:66-74`;
buy gates `stationIGC.h:383-391`, `sideigc.h:237-280`; successor walks
`stationIGC.h:394-433`, `stationtypeigc.h:185-195`; damage row mask
`missionigc.h:149-155`; hull/probe capability bits `igc.h:726-741,1998-2053`).

The module owns: the canonical core-identity document (`CoreProfileIdentity`
serialized exactly as `System.Text.Json`, SHA-256 uppercase hex — equals C#'s
`5B13E6E2…522BA6` for PCore001), profile routes/economy/purchases, the seeded
selection (two `u32` indices of the portfolio input digest, no RNG and no
sleeping), the execution plan marker, bounded receipt windows (256 grant/damage
keys) and research attribution lines. The compared surface is log-only: these
C# paths emit no outgoing wire packet, so both arms carry no packet bytes; the
only selection draws are the two digest indices per side, compared explicitly
with their close-set sizes rather than through resulting seeds alone. The MCP commander and the native bot AI
stay out; nothing enables `main` (RS-H69). Shared source edits are one
`pub mod strategy;` line and owned Cargo example/test blocks. No dependency,
production C# seam, client edit or foreign-lane edit was added.
`cargo deny` is unavailable on this host (`no such command: deny`).

## Verification

| Check | Actual result |
| --- | --- |
| Solution build | `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` + build-server flags: **0 warnings / 0 errors** (1:05.90). |
| All tool projects | `tools/build-tools.sh`: **all 212 tool projects built**, exit 0 (`.scratch/rs-h59/build-tools.log`). |
| Rust fmt/Clippy | `cargo fmt --check` pass; `cargo clippy --workspace --all-targets --locked -- -D warnings`: pass. `#![forbid(unsafe_code)]` intact. |
| Rust workspace, 3 runs | **643 passed / 0 failed / 2 existing ignored** each run, locked, `TMPDIR=/tmp` (`.scratch/rs-h59/workspace-{1,2,3}.log`); includes `strategy` 7/7 and `strategy_alloc` 1/1. |
| New oracle write → strict | `--write --negative-controls` then strict: C# == Rust, tape/trace goldens present as committed files, **20 owned source hashes + 2 goldens** match the manifest, no shared-file pin. |
| Existing oracles | `rs-showcase-oracle` strict: 10 cases / 59 steps / 126 frames equal. `rs-production-oracle` strict: live 2 406 steps / 2 400 ticks equal. `rs-jobs-econ-oracle` strict: ordered events and raw bits equal, pristine core equal. |
| C# goldens | P999 **15/15 ×3**, P942 **2/2 ×3**, combined **17/17** (artwork; shared lock). |
| Hygiene | No absolute home paths, secrets, personal emails, private IPs or media in owned files; `git diff --check` clean; working-tree only. Public evidence ≈84 KB (goldens) + report, far below 2 MiB. |

The economy/production/showcase/jobs ledgers and every other lane's module are
untouched; `rs-jobs-econ` regenerated the tracked `RS_H46A` proof asset during
its run and it was restored, leaving only this task's files changed.
