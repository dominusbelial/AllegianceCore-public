# RS-H69N defend, retreat and launcher receipts

Codex lane; started 2026-12-13T02:24:31-05:00 (`date -Iseconds`); four-hour cap. Finished 2026-12-13T05:02:04-05:00.
Base (`git log --oneline -1 base/rs-h69n`): `1daca37b Merge RS-H69L: live finale from the sim, exactly-once publication/rotation, successor rejoin`.
No commits or pushes; delivery stays in the working tree. Unqualified clock times below are UTC-05:00, sampled with `date`.

## Brief items

| Item | Status | Evidence |
|---|---|---|
| 1 Defend / retreat jobs | done | 2026-12-13T02:24:31–03:18:59-05:00. Write + strict: 33 new scenarios / 1,315 steps / 7,040 exact ship snapshots; seven new and two existing compiled controls caught; 35 new job tests individually 3× (105/105). |
| 2 Launcher reload receipt | done | 2026-12-13T02:29:26–04:05:34-05:00. Four receipt tests individually 3× (12/12); unchanged launcher oracle: 32 scenarios / 2,362 snapshots / six controls; equipment strict canonical bytes/hashes and both controls pass with the real core. |
| L Ledger and glossary | done | 2026-12-13T02:47:38–05:01:16-05:00. Classifier emits `rows=1`; 13 manual rows plus its own RS-H69N audit row: all 11 fields / PENDING / LF. Glossary: 2,001 links OK; parity: 13 valid test-only rows. |

## Verification

Logs are relative to `.scratch/rs-h69n/`; no host automation wiring is in scope.
Portable command clocks, counts, source hashes and control outcomes:
[verification receipt](RS_H69N_assets/verification.json).
Solution build passes: **0 warnings / 0 errors**, `-p:NuGetAudit=false` (`solution.log`, 02:29:56–02:31:29).
Default Cargo/NuGet caches are read-only; checks use writable task/temporary caches with the existing NuGet fallback.
Final jobs write **PASS**, 03:06:32–03:08:51; strict **PASS**, 03:08:51–03:09:40 (`support-final-write.log`, `support-strict.log`). Both print `jobs-support oracle: all support-job events and raw bits equal; zero draws`. All 41 suites pass (eight inherited, 33 new); 33 new chat events and nine compiled controls. The original 16 fixture files are byte-identical; the jobs manifest is refreshed through its own `--write`. No launcher-source pin exists; the coverage manifest mentions the job path as ownership data, not a hash pin.
Final-source tools build passes **220/220** (`tools-final.log`, 03:29:47–03:39:40). The process **write PASS** runs 02:42:34–03:54:13 (`process-write.log`, `PROCESS_ORACLE_PASS`), including both long fixture scenarios and finale network delivery. Managed executions waited on the shared lock; oracle scripts were not externally flocked. Final formatting and default/all-feature Clippy pass with `-D warnings` (`fmt.log`, `clippy-final.log`, `clippy-features-final.log`). All **39 new tests pass individually 3×: 117/117**, 03:09:40–03:09:46 (`isolated-summary.json`). Two draft proof runs overlapped refinements and were rejected by the owned-source guard; neither is qualification evidence. Workspace **3× PASS: 956 passed / 0 failed / 2 ignored on each run**, with `TMPDIR=/tmp` (`workspace-1.log`, `workspace-2.log`, `workspace-3.log`; 03:09:46–03:18:59). All **14 required legacy check/live steps plus equipment strict/control verification pass (15/15)**, 03:54:15–04:05:34 (`legacy-summary.json`). Equipment prints `all C#/Rust canonical bytes and owned source/golden hashes match`; real core argument is `/srv/corpus/Artwork/PCore001.igc`. Fresh full process **strict PASS**, 04:05:34–04:47:36 (`process-strict.log`, `PROCESS_ORACLE_PASS`), including both timed scenarios and finale network delivery. All expected data came from repository references; 589 prior observations were moved aside. `cargo deny` is unavailable (`no such command: deny`); no dependency or Cargo.lock changed.

## Rule scope and reference decisions

Defend follows `Ship.cs:8314-8425,2952-2983`: scanner/ally/pilot filtering,
strict radii, first-enumerated ties, post-transition 200-pass cooldown and native
chatter. Damage retreat follows `Ship.cs:9167-9307`: 31/10-second checks,
wingman exemptions, builder/lay distance, hull/shield thresholds, ordered repair
BFS (ship ability **0x40**, with a lander hull), guarded task snapshot and restore.
The miner clears the economy's accepted station pair; its independent model/wire
accepted order survives (`:9301`). `State::plan_changed` accompanies ordinary
plan resets; no host adapter is added.

Classification: native design for gates, thresholds, ordering and captions;
C# policy for typed tasks, same-sector defend hold and ordered BFS. One inherited
C# bug is preserved explicitly: runaway direction is charge minus own position
(`Ship.cs:8403-8407`), while native uses charge minus current target
(`Igc/shipIGC.cpp:2393-2395`). No production C# seam or era substitution is added.
All 13 new parity rows remain test-only; host integration stays RS-H69M.

`ReloadReceipt` owns the ordered signed-mount/amount entries plus outcome and
removed equipment/mount. Both auto-reload and empty-edge spending have receipt
variants; existing methods delegate and preserve inventory/timing behavior
(`Ship.cs:4113-4235`, `Server.Combat.cs:626-684`; native
`clintlib/clintlib.cpp:3564-3695`). No wire encoder, dependency or fixed-owner
module beyond the brief's expressly opened job/launcher files is changed.

The final rule review also preserves the CommandTarget magazine-lock reset
(`Ship.cs:1850-1862`, native `Igc/shipIGC.h:743-746`) when defend/retreat changes an NPC wingman attack.

## Repins and unchanged references

The jobs oracle's own `--write` refreshed existing pins for
`src/Allegiance.Server.Rust/src/sim/jobs_support.rs` and, under
`tools/rs-jobs-support-oracle/`, `World.cs`, `check.py`, `corpus.py`, `mutants.py`,
`rs-jobs-support-oracle.csproj`, `support.rs`. New owner/probe/test files and
33 script/trace pairs are added. `git diff --stat` for the jobs fixture directory
shows only its manifest; all 16 pre-existing compressed references/inputs are
byte-identical. The frozen 25-source map equals the qualified manifest.
The launcher has no existing hash pin. The process oracle’s own full `--write` adds only the two new process-test pins; all old pins and goldens are unchanged. Before strict replay, observations under 23 process work directories were moved aside, retaining compiled mutation artifacts; expected values remain repository files.

## Fast qualification

Fast ran 04:47:36–04:58:21: **17,758 passed / four failed / seven not executed**
in 633.8 seconds. Infrastructure (nine checks) and quarantine passed. Failures
are the previously ledgered P1066 scene and Hud12b readout allocation tests,
plus both P1091 1920/default software-GL signatures. Both allocation methods
pass individually **3/3** in fresh hosts under the shared lock (05:00:12–05:00:19),
using the unchanged environment and assertions. Four assertion-passing cases exceeded
the calibrated 15.568-second limit: P814b (22.897 s), P796 civ 35 (17.721 s),
SC2 civ 25 (23.407 s), P999 civ 5 (24.528 s). The gate remains **red**;
no client source, assertions, thresholds or rendering references changed.
Details are appended to [TEST_FLAKES](../TEST_FLAKES.md#rs-h69n-fast-recurrence--2026-12-13-utc-0500).

Final audit: prior glossary/ledger bytes are preserved; `git diff --check`
passes. Public additions total under 0.2 MB, with no home paths, secrets,
personal emails, private IPs or new media. No dependencies, Cargo.lock, client
or host source changed. All brief items are complete; the Fast result above and
unavailable `cargo deny` are the remaining qualification limitations.
