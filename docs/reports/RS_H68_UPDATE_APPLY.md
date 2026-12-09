# RS-H68 — Rust server port: apply and recover staged updates

Task: `RS-H68_BRIEF.md`. Repo `AllegianceCore`, base **ba9ffc9b** (master + RS-H49,
RS-H56, RS-H67). Session 68 of 82, hermes lane. No commits, no pushes, no `git stash` —
everything stays in the working tree.

Started: **2026-12-09 07:01:30 -0500**. Ended: **2026-12-09 08:24:26 -0500** (from `date`; 1 h 23 m
against the 5 h cap).

Lanes untouched: no edit under `src/rules/*` (RS-H51), `src/broadcast/pose*` (RS-H62),
`src/Allegiance.Server.Rust/src/{wire*,net*,transport*}`, the existing `src/{sim,collision,
session,rules,visibility,broadcast,service}/*` modules (call only), the other
`tools/rs-*-oracle/` dirs, `tools/rs-oracle/`, `src/Allegiance.Core/Determinism/`,
`src/Allegiance.Server/`, `src/Allegiance.Update/` (read only), `src/Allegiance.Core/`
production code or any client code. Shared files (`GLOSSARY.md`, `changes.csv`,
`Cargo.toml`) got additive edits only. No new dependency (`Cargo.lock` untouched).

## Brief items

| # | Item | Status | Start → end (-0500) | Evidence |
| --- | --- | --- | --- | --- |
| 1 | Apply and recover (`service/update_apply*`): journaled atomic replace, attempt counting/limit, startup apply, rollback, P976 tombstone, obsolete removal, separate state root, Unix modes; `apply_pending_at_startup` | **done** | 07:02 → 07:20 | `cargo test --test update_apply` **19/19**; journal/installed/pending bytes byte-equal to C#'s in all 33 oracle boots (item 2) |
| 2 | Differential: C# driver vs Rust driver over synthetic installs (tree, `installed.json`, journal, pending state, log lines; all named cases) | **done** | 07:21 → 07:33 | `tools/rs-apply-oracle/check.py --write` then strict from an empty workspace: **33 blocks / 634 rows byte-equal**, golden matched |
| 3 | Restart proof: Rust apply as a real child process that exits at each step, rerun twice; final trees equal C#'s | **done** | 07:26 → 07:33 | 8 crash cases × (death child + 2 restart children); `check.py` asserts every final tree equals `clean-apply`'s and `bin/server` runs after every interrupted boot |
| 4 | Negative controls: skipped journal write and ignored attempt limit caught and named (case, step, field) | **done** | 07:27 → 07:34 | `skipped-journal-write` at `crash-backup-1` run 1 step `Backup#1` field `journal`; `ignored-attempt-limit` at `attempt-limit` run 3 step `AfterCopy#1` field `log` |
| 5 | `tests/Allegiance.Update.Tests` 3× alone, zero failures/skips | **done** | 07:35 → 07:36 | 3 runs: `Passed! - Failed: 0, Passed: 55, Skipped: 0, Total: 55` |
| 6 | Ledger + glossary: glossary bullet; `changes.csv` rows (`--from ba9ffc9b --to WORKTREE --audit-clean`, `PENDING` commit, owner `RS-H68` incl. the audit row, quoted commas, 11 fields); parity CSV (LF only) | **done** | 07:26 → 07:52 | 6 rows appended (533 total; Python `csv`: every row 11 fields, my rows all owner `RS-H68`/`PENDING`, 0 CR); glossary link check OK (1765 paths); parity scorecard validates 14 rows |

## What changed

- `src/Allegiance.Server.Rust/src/service/update_apply.rs` — module docs (native vs port policy,
  boundaries), re-exports; one additive `pub mod update_apply;` line in `src/service.rs`.
- `src/Allegiance.Server.Rust/src/service/update_apply/` — `journal.rs` (the
  `UpdateApplyJournal` record, phases, `.update-new` suffix, System.Text.Json-compatible codec,
  `Read`/`Write`/`Delete`), `paths.rs` (`UpdateApplyPaths`: containment resolve, relative,
  Unix mode, atomic replace, same-content, best-effort deletes; the Windows module lock as a
  documented Linux no-op), `state.rs` (applier-owned writers: `installed.json`, pending clear,
  discard tombstone, staging clear, `RecordApplyFailure`), `recovery.rs` (`Recover` /
  `Rollback`), `applier.rs` (`ApplyPendingIfAny`, `ApplyPending`, `apply_pending_at_startup`,
  the apply steps and the opt-in fault seam).
- `tests/Allegiance.Server.Rust.Tests/update_apply.rs` — 19 module tests.
- `tools/rs-apply-oracle/` — `rs-apply-oracle.csproj`, `Program.cs` (C# driver), `main.rs`
  (Rust driver + child), `check.py`, `README.md`, committed `golden.dump`.
- `src/Allegiance.Server.Rust/Cargo.toml` — only two owned blocks (`[[test]] update_apply`,
  `[[example]] apply_oracle`); no dependency added.
- `GLOSSARY.md` (one bullet), `docs/plans/rust-server/ledger/changes.csv` (6 rows),
  `docs/parity/rs-h68-update-apply.csv` (14 LF rows), this report.

## Item 1 — the apply transaction

Ported in the C# order (`src/Allegiance.Update/UpdateApplier.cs`,
`UpdateApplyJournal.cs`); every rule classified:

| Rule | Native cite | Rust |
|---|---|---|
| staged files moved into the install tree, then restart | `clintlib/AutoDownload.cpp:964-980` (`MoveFilesThenRestartOrRelogOn` → `MoveFiles`); `clintlib/AutoDownload.h:230-278` (one `MoveFile` per file; only the registering file moved back, `:262-268`); restart flag `AutoDownload.cpp:239-240,923` | `applier::run_apply` (replace + obsolete delete + commit) |
| pre-verify the whole staged set before the first mutation | n/a (C# P976; native trusted the FTP list) | `applier::run_apply` step 1: path guard, state-path refusal, staged-manifest entry, existence/size/streamed SHA-256, Windows lock (`UpdateApplier.cs:283-322`) |
| journal written before the tree is touched, phases `backing-up` → `applying` → `committed` | n/a (C# P976) | `journal.rs` + `write_journal` (`UpdateApplyJournal.cs:31-117`, `UpdateApplier.cs:351-375`) |
| back up every replaced/deleted file and `installed.json` (content + Unix mode) | n/a (C# P976) | `applier::run_apply` step 2 (`UpdateApplier.cs:335-370`) |
| atomic replace: same-directory `.update-new`, mode on the temp, rename | n/a (C# P976; `MoveFile` is not atomic) | `paths::replace` (`UpdateApplyJournal.cs:205-221`) |
| obsolete deletions (rolled back on error) | n/a (native deleted nothing) | `applier::run_apply` delete loop (`UpdateApplier.cs:324-333,391-397`) |
| commit: `installed.json`, journal `committed`, then clear marker/journal/backups/staging | n/a (C# P976) | `applier::run_apply` step 4, `state::write_installed` |
| any error restores everything (content + modes), deletes created files/dirs, counts one attempt | `AutoDownload.h:262-268` (only one file moved back); `AutoDownload.cpp:964-978` (caller could only report the error) | `recovery::rollback` + the `apply_pending` catch path |
| boot recovery: finish `committed`, roll back `applying`, abandon `backing-up` | n/a (native had no journal) | `recovery::recover` (`UpdateApplyJournal.cs:309-367`) |
| retry cap 3, discard marker+staging, P976 tombstone | n/a (C# P976) | `state::record_apply_failure` / `record_discard` / `clear_staging` (`UpdateApplier.cs:123-190,243`) |
| startup apply before the world loads | `AutoUpdate/AutoUpdate.cpp:54-109` (relaunch as EXE/service), `:325-356` (standalone `BeginUpdate` between matches) | `applier::apply_pending_at_startup`; C# call site `src/Allegiance.Server/Program.cs:32-37` |
| Unix modes survive replace and rollback | n/a (native FAT attributes rode the transfer) | `paths::current_mode` + `feed::apply_mode` |
| separate app/state roots | `AutoDownload.cpp:225-240` (native `AutoUpdate/` under the EXE dir) | `journal::path_for` + `UpdateState.StateDirectory` layout (`<appRoot>/autoupdate`) |

**Byte compatibility.** `apply-journal.json` is written in System.Text.Json's shape:
declaration order, camelCase, no indentation, `null` never dropped, and — because it is a
public computed property — the trailing `"isCommitted":true|false` the source-generated
context emits (caught by the first differential run; fixed in `journal::serialize`).
`installed.json` reuses RS-H67's manifest codec; `pending.json`/`discarded.json` reuse the
RS-H67 writers. The differential compares all four files byte for byte.

**Decisions (stated, not silently added).**
- *Separate roots.* C# has no separate-root parameter: its state root is always
  `<appRoot>/autoupdate`, so a deployment that wants the bytes on another filesystem mounts or
  symlinks that directory. The port keeps the same logical layout (journal restore paths stay
  under the app root), and the `separate-roots` case exercises the physical separation on both
  arms (the C# driver's seam included) — no C# behaviour change.
- *Windows.* `UpdateApplyWindowsLock` becomes a documented no-op: this port targets linux-x64,
  where the same-directory rename over a mapped file is exactly what makes the replace safe
  (the running image keeps the old inode). The check stays in `paths.rs` for the reader.
- *Startup entry.* `apply_pending_at_startup(app_root, &mut log)` is exposed; `main.rs` is not
  touched (RS-H69/H80). The C# `Program.cs` call is the port's only startup site.
- *Fault seam.* `ApplyOptions.fault` is an owned, opt-in parameter (production `new()` never
  sets it); `Die` stops the run with the journal on disk and no unwind — the disk state a kill
  leaves — and `Fail` is a caught I/O error. It drives the module tests and the differential.

## Item 2 — the differential

`tools/rs-apply-oracle/Program.cs` writes each synthetic install with the production
`UpdateState` writer (a v1 tree with `installed.json`, the staged bytes, the verified manifest
snapshot and `pending.json`) and applies it with the unchanged `UpdateApplier`; the production
internal `UpdateApplyTestSeam` is installed by reflection, so no source is instrumented and the
C# run is its own pristine control. `main.rs` copies the same `install-initial` bytes and runs
every boot through `service::update_apply` as a real child process. Both print `field|value`
blocks (outcome/crash, log lines, `bin/server` SHA+mode+exit, exact `pending`/`installed`/
`discarded`/`journal` bytes, every application file and every state file with SHA-256, mode and
size), compared byte for byte.

| Case | Result (C# == Rust) |
|---|---|
| `clean-apply` | applied 2.0.0: 4 replaced, 2 removed; `bin/server` 0755, runs; staging/journal/marker gone |
| `attempt-limit` | 3 boots fail at `after-copy#1` and roll back (`restored 1`); run 3 discards (`pending`/staging/staged-manifest gone, `discarded.json` = `{"version":"2.0.0"}`, log line names the cap); run 4 `no pending update` |
| `corrupt-journal` | failed: `an interrupted apply is still journaled; it must be recovered first`; journal bytes untouched, no attempt counted, no log line |
| `missing-staged` | failed: `staged file bin/server is missing`; tree unchanged, attempt 1 |
| `obsolete-only` | applied 2.0.0: 0 replaced, 2 removed; player file kept |
| `separate-roots` | applied 2.0.0: 4 replaced, 2 removed with the state on a separate directory |
| `crash-backup-1` | death at `backup#1` (journal `backing-up`) → restart abandons it (attempt 1, tree untouched) → applies |
| `crash-mode-1`, `crash-copy-1`, `crash-copy-2`, `crash-delete-1`, `crash-before-commit` | death (journal `applying`) → restart rolls back (attempt 1, old version) → applies |
| `crash-after-installed` | death after `installed.json` → restart restores the old version too → applies |
| `crash-after-commit` | death after the commit marker → restart reports `completed an already-committed apply` → next boot `no pending update` |

Run: `C# == Rust: 33 blocks / 634 rows byte-equal (golden written)`; strict rerun from a
deleted workspace: `(golden matched)`. No message is normalized: every detail and log line is
compared verbatim (the injected I/O message is the same string both arms produce).

## Item 3 — restart proof

Every Rust boot is a child process (`apply_oracle --apply <root> [--die|--fail step:ordinal]`);
the injected death returns from the applier with the journal and the partial tree on disk and
exits 3 (stdout flushed, no unwinding), then two more child processes restart on that tree.
`check.py` asserts, beyond C#==Rust: every crash case's final application+state rows equal
`clean-apply`'s, no marker/journal survives, and after **every** interrupted boot
`bin/server` is present, hashes to either the old or the new bytes (never torn), keeps mode
0755 and runs with exit 0. Output: `restart proof: 8 interrupted boots left a runnable
bin/server; every crash case reached the clean final tree`.

## Item 4 — negative controls

`check.py` compiles both mutants in a disposable copy of the crate (the tree is never
mutated) and requires each to be caught at a named case, step and field:

```
negative control skipped-journal-write: caught at == case crash-backup-1 run 1 step Backup#1 field journal (expected '<the backing-up journal>', got '-')
negative control ignored-attempt-limit: caught at == case attempt-limit run 3 step AfterCopy#1 field log (expected '[update] discarding the staged 2.0.0 update after 3 failed attempt(s); ...', got '[update] apply attempt 3/3 failed; ...')
```

## Item 5 — the C# suite

`tests/Allegiance.Update.Tests` (all classes, incl. `UpdateApplyAtomicityTests`), 3× alone
under `/tmp/allegiance-test-tiers.lock`:
`Passed! - Failed: 0, Passed: 55, Skipped: 0, Total: 55` every run. No C# source or seam was
changed, so no AOT/pub publish is triggered (Server/Core untouched).

## Item 6 — ledger, glossary, parity

- `tools/rs-oracle/classify_changes.py --from ba9ffc9b --to WORKTREE --audit-clean` reports
  `no watched path changed (18 file(s) outside the watched set)` (the control-plane diff touches
  no pinned path).
- 6 rows appended to `docs/plans/rust-server/ledger/changes.csv`: the audit row (owner adjusted
  to `RS-H68` as the brief requires) plus apply, recovery/cap, startup, differential and docs
  rows; every row `PENDING`, owner `RS-H68`, 11 fields, commas quoted (Python `csv` validation;
  0 CR). `docs/parity/rs-h68-update-apply.csv`: 14 LF-only rows; `scripts/parity-scorecard.py`
  validates 14 rows (all test-only reachability, weight 25).
- `GLOSSARY.md`: one additive bullet; `tools/check-glossary-links.py` OK (1765 paths).

## Verification

| Command | Result |
|---|---|
| `cargo fmt --check` | clean |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean (0 warnings) |
| `cargo test --workspace --locked` 3× (`TMPDIR=/tmp`) | `RUN 1..3 exit=0`, 0 failed results, 93 ok results each; `update_apply` target 19/19 each |
| `cargo deny --locked check` | **not available** on this host (no `cargo-deny` binary) |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | Build succeeded, **0 Warning(s), 0 Error(s)** |
| `tools/build-tools.sh` | green — all 204 tool projects built, 0 Warning(s), 0 Error(s) |
| `tools/rs-apply-oracle/check.py --write` then strict (empty workspace, post-edit rebuild) | 33 blocks / 634 rows byte-equal; golden matched; 2 controls caught |
| `tools/rs-update-oracle/check.py` (strict, empty workspace) | 13 blocks / 153 rows byte-equal, golden matched (RS-H67 unaffected) |
| `tools/rs-identity-oracle/check.py --write` then strict | clean, 111 scripted rows, no drift |
| `tools/rs-crypto-vectors/check.py` | clean — 262 rows, C# == Rust == Wycheproof |
| `tools/rs-oracle/schema/check.py` | clean — 4 files match the shipped C# oracle |
| `tools/check-glossary-links.py` | OK (1765 paths) |
| `scripts/parity-scorecard.py docs/parity/rs-h68-update-apply.csv` | 14 rows valid |
| `tests/Allegiance.Update.Tests` 3× alone | 55 passed, 0 failed, 0 skipped each |
| `tools/run-tests.sh --tier fast` (one run, plain, no flock) | **red, not mine**: 17,749 tests, 668 s; `Allegiance.Update.Tests` 55/55 inside the run; 6 failures and 9 timing offenders in untouched client/core suites (triage below) |

Fast-tier triage (host load from concurrent lanes; every failing family is in `docs/TEST_FLAKES.md`):
`Allegiance.Update.Tests` passed 55/55 inside the tier. The 6 failures, 3× alone under the
tier lock:

| Test | Alone | Ledger |
|---|---|---|
| `P1091HudOverlapTests.Painted_mount_rows_and_entity_readouts_are_distinct` (1920 Classic + Modern) | **fail 2/2 every run** with the software-GL RGBA signature | `docs/TEST_FLAKES.md:138,209` — this host's software rasterisation, not a layout error |
| `P1017BuyFlowLiveTests.Money_change_while_docked_flips_need_and_buy_Live` | pass / pass / pass | `docs/TEST_FLAKES.md:706,1185` |
| `P658SupervisorTests.SpawnRunsInParallelAndMergesHonestCountsFailuresAndBotList` | pass / pass / pass (≈120 ms) | `docs/TEST_FLAKES.md:11037` (load-sensitive spawn family) |
| `NpcWingmanAttackLiveTests.Wingman_with_no_enemy_in_sector_stands_by` | pass / pass / pass | `docs/TEST_FLAKES.md:2705,3709,11855` |
| `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` | pass / fail / pass (2/3) | the long-ledgered intermittent mining-receipt family (`docs/TEST_FLAKES.md:170,287,362,670,...`) |

The 9 `SLOW FAST` offenders (SC2NaniteSupport, P796VariedLoadout ×2, P877MineDamageLive,
P814Gunner, P832bProsperity, SC2Nanite, P999CivStrategy, P1000CivProfile) are runtime-only and
pre-existing. No changed file is on any failing/offending suite's path: the change set is
`service/update_apply*`, its Rust test target and a `tools/` project.

## Not done / follow-ups

- **RS-H69/H80** wire `apply_pending_at_startup` into `main.rs` (and the Docker/service switch).
- **RS-H52** still owns the game-over call site for RS-H67's
  `GameOverGate::end_match()` + `on_game_over(...)`.
- The production HTTPS fetcher remains Domingo's decision (RS-H67 §transport); the applier
  itself performs no network I/O.
- No production server was run; no Docker/service change (RS-H80).
