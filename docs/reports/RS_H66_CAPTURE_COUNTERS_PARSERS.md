# RS-H66 — Capture, counters and parsers

Base: `base/rs-h66` = `d09b4d1d RS-H65: admin and process (service::admin: console, cheats, spectate, skills, drain)`.
Started **2026-12-10T01:21:37Z**, UTC (`date`). Codex lane; no commits, pushes or stash.
Implementation and Rust/oracle validation are complete. The unchanged C# broadcast fixture gate remains red; item 5 and the complete verification gate are **not done**.

## Brief items

Times are work-item bounds on 2026-12-10, from actual UTC `date` reads;
validation/disposition is included in each item.

| Item | Status | Start → end (UTC) | Actual run evidence |
| --- | --- | --- | --- |
| 1 Capture, counters and receipts | done | 01:21:37 → 03:14:54 | Final focused tests **15 + 1 allocator test, 3× pass**. 100,000 disabled ticks: **0 allocations / 0 sampler calls**, positive control passes; disabled branch has no syscall-capable call. Workspace **686 pass ×3**. |
| 2 C#/Rust differential | done | 01:30:40 → 03:13:44 | Default Release write then clean-scratch strict: **23 tapes / 82 artifacts**, byte-exact stdout/stderr/capture/JSONL/CSV. Persistent goldens only; no shared-file pins. |
| 3 Unchanged parsers | done | 01:56:05 → 03:13:44 | **14 unchanged entry points, C# == Rust**, nonzero ticks/transport, pod/skills and completed matches. `.scratch/rs-h66/strict.log`. |
| 4 Negative controls | done | 02:03:11 → 03:13:44 | Both compiled mutants caught: `profile.csv:3 field=column[6] heavy`; `stdout.log:6 field=suppressed`. Same strict log. |
| 5 C# goldens 3× alone | not done | 01:42:55 → 03:11:03 | P907 **6/6 ×3**, P990 **15/15 ×3**, SC1 **6/6 ×3**, combat log **1/1 ×3**, broadcast units **11/11 ×3**, no skips. Broadcast fixtures **6 pass / 1 fail ×3**; details below. |
| 6 Ledger and glossary | done | 02:10:03 → 03:15:29 | Glossary **1,835 paths valid**; parity **26 rows / weight 31** valid. Classifier audit + four owned rows: **PENDING / RS-H66 / 11 fields / LF**; original shared bytes preserved. |
| Verification gates | not done | 01:21:37 → 03:15:29 | Rust fmt/clippy/focused/workspace and all requested oracles pass; solution/tools builds pass. Existing C# fixture exception remains red. |

## Implementation and source policy

Production changes live only in `src/Allegiance.Server.Rust/src/service/metrics*`,
plus one module declaration and owned Cargo test/example blocks. No dependencies,
C# production seams, parser/client edits, new services/settings, main wiring or
changes to H60/H62/H63/H64/H65 owners. `#![forbid(unsafe_code)]` remains in force;
the counting allocator's unsafe forwarding exists only in its test executable.
Main composition remains H69; runtime budget instrumentation/tuning remains H71.

All telemetry is **C# port design**, with per-rule source citations in
`docs/parity/rs-h66-metrics.csv`: P600/P603/P619/P838/P863 profiling and GC;
P907 scheduling; P983/P990 broadcast; P315/P318/P619c/P654/P829/P855/P964/P1055
console/suppression; P659/P813/P813a/P993/P994 age/tier/fire;
P604b/P634/P646/P661/P866/P898 windows; P942 research, SC1 skills,
P699b/P699c pods (P819 consumer), P745/P825 finale/matchups, P1071 play logs.
Capture framing comes from the unnumbered `fd216f2b` fedmsgdump milestone.
Native had no CSV/JSONL telemetry: only counter ancestry
`FedSrv/counters.h:10-21`, `FedSrv/FedSrv.CPP:4558-4562,4617-4636`, and HackBoot
logging `FedSrv/FedSrv.CPP:2749-2798` apply; soft refusal/rate limiting are C# policy.

Clocks are supplied observations: raw monotonic nanoseconds, UTC and simulation
time remain separate. Stopwatch wall/rate observations truncate to 100ns TimeSpan
units; raw profiler bucket timings retain their original precision. Ordered JSON
keeps STJ escaping, signed zero and seven fractional UTC digits. Cold custom
numbers follow the C# decimal-buffer rounding behavior.

Broadcast retains category attribution after peer retirement and distinguishes
host viewers from telemetry peers. CSV ties follow CLR 10 dictionary bucket/stripe
growth and chains, tested against actual CLR order at **1/4/64 processors**;
console ties use ids. Preserve C#'s clear-before-clone retired tier-message result
and trap rollover suppression behavior. Dense indexed poses avoid repeated linear
stamp lookups. Pod diagnostic homes use directed-hop count, distance and stable
station registration ties; geometry/garage facts remain owner observations.

The C# driver compiles original source bodies under isolated namespaces, swapping
only clock/GC/pool observations and supplying unrelated owner fields. Queue drains
are explicit; an attempted sleep throws. H64's serializer is reused for bounded
monthly receipts, with typed full-precision date tokens. Only the drain performs
disk work; UTC is sampled per record, including a batch crossing the year boundary.
These are deterministic output proofs, not runtime scheduler or production-host claims.

## Consumers exercised unchanged

- `tools/ws-load-report.py`: three protocol rows and nonzero tick samples.
- `tools/p819-side-bias-proof/`: `audit.py` aggregate/position audit,
  `transits.py`, `matchups.py`, `summarize.py`; completed matches and pod/skill data.
- `tools/p907-scheduling-proof/run-cost.py`: original ingestion/assertion block,
  TCP and UDP. Original `LocalHostProof.cs` crash-log filter runs as compiled C#
  for LAN/skirmish. `Program.cs` is the live producer, not a parser.
- Original parser blocks in `scripts/p604b-repro.sh`, `scripts/p605-ab.sh`,
  `scripts/p619c-ab.sh`; `tools/p928-allocation-proof/summarize.py:showcase`,
  `scripts/allegiance-index.py:read_servers`, `tools/play-report.py:aggregate`.

Original parser AST/shell blocks run without their workload launchers; logical
input paths are identical across arms. Parser statements are loaded from existing files; no consumer source is edited.
P819 `p821-copied.py`, `p821-summary.py`, map geometry and worker helpers consume
proof/client data outside this slice. Forced zero-duration profiler windows remain
covered separately; p619c consumes the positive-window tape because its existing
parser divides by seconds. Parsed results: `.scratch/rs-h66/parsers/parsed-results.json`.

## Verification

| Check | Actual result / receipt |
| --- | --- |
| Rust fmt / clippy | Final `cargo fmt --check`; `cargo clippy --workspace --all-targets --locked -- -D warnings`: **exit 0**, 03:07:29–03:07:36. |
| Rust focused / workspace | `cargo test --locked --test metrics --test metrics_alloc`: **16 pass ×3**, 03:07:36–03:07:37. `cargo test --workspace --locked`: **686 pass / 2 existing doc-test ignores ×3**, 03:07:37–03:10:11, 03:10:11–03:12:33, 03:12:33–03:14:54; `TMPDIR=/tmp`. `.scratch/rs-h66/completed-rust-summary.log`. `cargo deny` **unavailable**. |
| Solution build | `dotnet build AllegianceCore.slnx -p:NuGetAudit=false -v:q`: **0 warnings / 0 errors**, 01:34–01:35, `.scratch/rs-h66/dotnet-build.log`. |
| Tools build | `NuGetAudit=false NUGET_PACKAGES=/tmp/rs-h66-nuget tools/build-tools.sh`: **all 215 projects built**, `.scratch/rs-h66/build-tools-writable.log`, complete by 02:22:13. First attempt hit the read-only default NuGet cache; the successful retry used a writable temporary cache, no dependency changes. |
| Existing events oracle | **121 tapes pass**, 02:10:36–02:13:21; `live.py` **34 byte-equal real TCP frames / 2 unchanged clients**, 02:13:21–02:17:40. |
| Existing publisher oracle | **9 scripts pass**, both controls caught, pending-index on/off identical, 02:17:40–02:18:57. |
| Existing results / admin oracles | **6 / 4 scenarios pass**, both controls in each caught, 02:18:57–02:20:52. All existing checks used their strict pins; no refresh. `.scratch/rs-h66/existing-summary.log`. |
| New oracle | Debug and default Release **23 tapes / 14 parser entry points / 2 compiled controls pass**. Release build/write: **03:08:44–03:11:33**; final write with artifact-presence validation **03:12:47–03:13:03**; strict after deleting `.scratch/rs-h66/oracle`: **03:13:22–03:13:44, exit 0**. `.scratch/rs-h66/release-write-final.log`, `strict.log`, corresponding `*-times.log`. |
| Public hygiene | No secrets, personal email, absolute home paths, private IPs or media in additions. **82 persistent golden artifacts / 76,052 bytes**; none ignored; **139 own-file hashes current**. Scripts + goldens + manifest + report **under 230 KB**, below 2 MB. Hygiene scan and `git diff --check` pass. |

C# tests ran class-by-class under `/tmp/allegiance-test-tiers.lock`, with artwork.
`BroadcastTelemetryTests.cs` contains **UnitTests** and **FixtureTests**, rather
than a class literally named BroadcastTelemetryTests. The other named families
passed three repetitions each (01:47:11–01:47:57); broadcast units also passed
three times in Debug (starts 01:49:33/35/36) and Release (02:34:41/43/44).
The initial literal class-name filter matched no tests and is not counted.
Final Debug fixture runs began **02:45:40/46/51 UTC** and each
reported **6 passed / 1 failed / 0 skipped**:
`Enabled_overhead_stays_under_one_percent_of_the_p95_tick` measured
**1.253/1.178/1.238%** against **1%** (incremental **0.0492/0.0485/0.0508 ms**;
baseline p95 **3.925/4.112/4.101 ms**). Earlier Debug attempts: **1.069%, 1.173%**.
Release investigation: **5 pass / 2 fail**, performance **2.461%** and
`Off_mode_records_nothing_and_on_mode_allocates_nothing_extra`
**off/on/onAgain=21,280/29,240/15,536 bytes**. No C# assertions or thresholds
changed; baseline source is untouched. Ledger: `docs/TEST_FLAKES.md`.
Raw receipts under `.scratch/rs-h66/`: `goldens-summary.log`,
`broadcast-goldens-summary.log`, `release-goldens-summary.log`,
`BroadcastTelemetryFixtureTests-final-{1,2,3}.log`,
`BroadcastTelemetryFixtureTests-release-1.log`, `fixture-3x-summary.log`.
The forbidden C# sources/assertions were left intact; no threshold waiver is claimed.

Ledger command: `python3 tools/rs-oracle/classify_changes.py --from base/rs-h66
--to WORKTREE --audit-clean --out .scratch/rs-h66/classifier-final.csv`. Its audit
row is included with owner **RS-H66**; Python CSV validation confirms **596 data
rows**, **5 own additions**, 11 fields per row, correct quoting and LF.
`tools/check-glossary-links.py` and the explicit own-file parity scorecard pass.
Allocation stdout: `.scratch/rs-h66/allocation-proof.log`.

The brief excludes extra suites; no C# seam was added, so the conditional fast-tier
gate does not apply. No training/HUD changes. Goldens and manifest live under
`tools/rs-metrics-oracle/`, ready for integration; strict mode reads no scratch
expected data. They remain uncommitted as explicitly requested by this lane.

Finished **2026-12-10T03:16:02Z** (`date`), within the five-hour cap. HEAD remains `d09b4d1d`.
