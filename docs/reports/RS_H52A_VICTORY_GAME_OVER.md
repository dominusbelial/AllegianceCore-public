# RS-H52A — Victory, ties and game over

Base `587e25d7`; codex lane. Started **2026-12-09 12:25:04 -0500**; report created before implementation. Finished **2026-12-09 14:37:45 -0500** (within the 5 h cap). No commits, pushes or stash; changes remain in the working tree. All item clocks below are actual `date` reads on 2026-12-09, offset -0500.

## Brief items

| Item | Status | Start → end | Evidence |
| --- | --- | --- | --- |
| 1 Victory and game over | done | 12:25:04 → 13:42:14 | `rules/matchplay.rs` + `matchplay/`: goal/ranking seeds, native/C# ordered predicates and reasons, countdown, restart/side-out facts, f32 scores, frozen GAME_OVER/roster, side-only results, stage/stop gates and one ordered H67 permission. Focused tests **12 + 1 pass, 3× alone**; directory-feed integration proves exactly one check after publication and none mid-match; allocation proof below. |
| 2 Differential | done | 13:42:00 → 13:42:02 | Strict **82 cases / 181 steps / 2,637 rows**: production C# == Rust, every predicate, raw score bits, stage, recipient/frame bytes and draws. Fresh pristine-production C# repeat equal. `tools/rs-match-oracle/check.py --write` then strict; golden/manifest under `goldens/`, scratch inputs/traces removed before strict. |
| 3 Live-sourced conquest | done | 13:42:02 → 13:42:08 | Fresh H51 C#/Rust **1,213-step whole traces equal** on H36’s **1,200 exact recorded dt values**, then H52 **1,203 steps / 14,456 rows equal** including the additional H51 double-loss fact case. Final recorded tick: side **0**, stage **Over**, reason `Alpha has destroyed Bravo's Garrison in Quaoar.`; upstream draws `[0,0,4]`, H52 adds **0**. |
| 4 Negative controls | done | 13:42:08 → 13:42:14 | Actual source mutants compiled in disposable crates: reversed tie selection caught at `kills-tie-first`, tick **1**, side **0**, `flagsWinner` **0→2**; omitted stage change at `kills-win`, tick **1**, side **2**, `stage` **3→2**. Both caught in write and strict runs. |
| 5 Performance | done | 13:39:19 → 13:39:23 | Both Release; 10,000 warmup + 200,000 batches/run, median of 5. Four predicates/batch: **Rust 30.45 ns**, **C# 2,210.61 ns** (~73×); C# **2,464 B/batch**. Separate Rust allocator proof: **0 allocations** across 10,000 predicate batches plus a 101-player, three-chunk game over. |
| 6 C# goldens | done | 12:57:44 → 12:58:57 | Each class **3× alone** under the shared lock, artwork present: P928 **2/2** (both Live cases), P954 **2/2**, GameOverPlayers **6/6**, P655 **4/4**, P752 **1/1**; every run **0 failed / 0 skipped**. |
| 7 Ledger and glossary | done | 12:51:50 → 14:37:45 | Classifier `--from 587e25d7 --to WORKTREE --audit-clean`; **4 additive changes.csv rows**, all **11 fields**, `PENDING`, owner `RS-H52A` including audit row. Python CSV validation passes; parity **22 valid LF rows / weight 47**; glossary **1,789 paths OK**. |

Required all-green verification is **not done**: the full sweep ran, but two forbidden-to-edit legacy shared-file manifest pins fail after the required declaration; the AGENTS Fast gate also finished red. The seven implementation/proof items above have actual runs. Details follow.

## Implementation and proof boundaries

The new module is declared by one line in `rules.rs`; Cargo adds only its two test targets and one example. No dependency, existing interface, C# production source, client, transport, service, or rotation module changed. H51 score/side-out facts feed the match boundary; H48/H49 own bucket state, H47 owns goal-object bodies. Starting tech, visibility and first payday are ordered synchronous owner hand-offs. Native/C# citations and classification are in `docs/parity/rs-h52a-match.csv`.

Ordinary flags/kills and prosperity/artifact recomputes choose the first qualifying registered side; station recomputation keeps the last changed qualifier; countdown restarts the candidate set at every criterion and draws on an unresolved kill/death tie. Allied inactive-side selection, empty-team/debug/training gates, departed roster/time rules, backwards 50-player chunks, career damping and commander credit retain the C# order and f32 expression widths. After setting Over, the frozen result is published to the mission audience before rotation hand-off and the single `UpdateCheckMayStart` output. H67 I/O stays outside the match tick.

The live proof composes the **existing event-driven H51 boundary**, not an enabled all-simulation server. It freshly compares H51 damage/ejection/assist/NPC death/rescue/last-base outputs before using their station, side-out and score facts at every recorded tick. The additional all-inactive observation uses H51’s actual double-loss facts in a fresh fixture; a separate sequential-loss fixture proves the first declared result remains final. H52B owns rotation, H64 result submission, and H69 main wiring. Result fixtures use the C# server’s existing unlisted-mission no-rotation path; startup fixtures remain listed. No production C# seam or copied predicate/encoder is used.

The expanded differential caught two **target .NET runtime cast policies**: clock double→uint32 saturates at `ffffffff` beyond 49.7 days; roster float→int maps positive infinity to `int.MaxValue` and NaN to zero before the short clamp. Rust now matches those conversions. Latin-1/surrogate replacement, 24-code-unit name truncation, packet padding and CRC also match. Packet diagnostics name FMID/record/field and first differing byte.

The performance workload is the tiny three-side, thirteen-sector, two-station fixture, timing only warmed predicate calls. It excludes boot, JIT, trace formatting and result publication; it is not a whole-server throughput claim. Rust keeps reusable sector/ranking, reason, roster and packet storage; admission growth is a slow path and never drops participants or guaranteed output to preserve capacity.

## Verification

| Check | Actual result |
| --- | --- |
| Own oracle write + strict, live + compiled controls | **pass**; strict finished 13:42:14; owned source/golden hashes match; no shared file pinned |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | **pass**, **0 warnings / 0 errors**, 12:42:31 → 12:43:24 |
| `tools/build-tools.sh` (`NuGetAudit=false`) | **pass**, all **207** projects, 12:43:24 → 12:57:44; final own C# tool Debug rebuild **0 warnings / 0 errors**, 13:45:00 → 13:46:34 |
| Final Rust fmt / workspace all-target clippy `-D warnings` | **pass**, 13:32:59 → 13:33:04 |
| Final focused tests 3× alone (`TMPDIR=/tmp`) | **pass**, 13:33:04 → 13:33:06; allocator count **0** each run |
| Final `cargo test --workspace --locked` 3× (`TMPDIR=/tmp`) | **pass 3×**, 13:33:06 → 13:39:57 |
| `cargo deny --locked check` | **unavailable**: `no such command: deny` |
| Existing oracle checks / every live.py / specified extras | **56/58 runs pass**, 53 entry points, 13:08:08 → 14:33:56; all **11 live.py pass**. Two strict manifest guards fail (below); all behavioral comparisons match. Required all-green gate: **not done**. |
| One `tools/run-tests.sh --tier fast` (AGENTS gate) | **red**, 13:08:09 → 13:19:14; 17,738 passed / 4 failed / 7 not executed; six timing offenders (see below) |
| Glossary / parity / ledger arity-owner-LF | **pass**, outputs summarized in item 7 |
| Public hygiene and evidence size | owned-source/report and decompressed-golden scan **pass**; goldens + manifest **83,096 bytes**, total with report **under 100 KB** (limit 2 MB); no media added; HEAD unchanged |

Runtime receipts/logs: `.scratch/rs-h52a/{write-check,last-check,live-chain,csharp-gates,rust-gates,oracle-sweep,fast}.json`; concise checker output in the corresponding `.log` files. The report contains summaries, not transcripts. New goldens/manifests live in the oracle directory ready for the merger; the lane’s no-commit instruction is preserved.

The final review separated the configured countdown `AllowEmptyTeams` from the mutable mission flag used by victory checks (`Server.Lobby.cs:2159-2170`, `Server.MissionParams.cs:342`, `Server.Dispatch.cs:1664`). Both mismatched-state fixtures pass the expanded differential.

Fast-tier failures are in unchanged C# code: P871b's created-game join/profile race (`docs/TEST_FLAKES.md:4410,9417`), P1091's two 1920/default Classic/Modern software-GL digests (`:11794`), and the wingman lead refusal discriminant (`:12152`). The six slow executions also passed their assertions. No C# production/client code changed and the Rust backend remains disabled. The one requested AGENTS Fast run is recorded as red, not waived or presented as green.

Station exclusion now uses a stable instance key (normally the owner’s packed slot/generation) rather than the recyclable wire ID, matching C# `ReferenceEquals` and native `fsmission.cpp:3596`. The independent replacement fixture has tied 50% qualifiers: the correct winner is side 2, whereas excluding the replacement by wire ID would incorrectly select side 0.

Existing sweep: economy and production smoke/scripted/live (2,400 ticks each) bytes all match, but both strict checks end red because their historical manifests pin shared `rules.rs`. The pins match the supplied base; this lane’s required one-line module declaration changes that hash. Their checkers/manifests remain unchanged under the lane restriction on existing oracle edits and shared pins. The new oracle pins no shared files.

The sweep’s unrelated regenerated RS-H46A proof receipt was restored byte-for-byte from HEAD after the sweep. No existing oracle source, golden or manifest changed; the five requested identity/logon/join/team/social write-then-strict runs passed without retained changes. Final worktree, glossary links, parity, CSV and public-hygiene checks passed at 14:37:45 -0500.
