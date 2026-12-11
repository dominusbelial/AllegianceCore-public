# RS-F02 — mutant-crate `Cargo.toml` copiers: report

Base **`347d2755 rs-loss-oracle: repin rules/loss.rs after RS-H69F's additive randoms_mut accessor`**
(`git log --oneline -1 base/rs-f02`). hermes lane. Started **2026-12-10T22:01:27-05:00**
(`date -Is`); end **2026-12-10T22:53:57-05:00**. No commits, pushes or `git stash`; every change is in the
working tree.

## Brief items

| Item | Status | Actual run evidence |
|---|---|---|
| 1 Robust block skipping | done | `grep -l "def mutant_crate" tools/*/check.py` lists **13** files (the brief's 12 plus `rs-identity-oracle`, see Note 1). One shared copier (`tools/rs-oracle/mutant_manifest.py`) now drops a `[[test]]`/`[[example]]` block by *header + every key line up to the next table header*, whatever the key count. Old-vs-new A/B on the current manifest (harness and log `ab.log` kept in the local evidence dir, see the end of this report): **12/12 oracle copiers produce identical manifests except the one line today's copier leaves orphaned**. `rs-export`/`rs-publisher` (wholesale copy) are **byte-identical, 20187 bytes / 727 lines**. All 10 block-dropping oracles differ by exactly `-required-features = ["update-https"]` (the 3-key `update_https` block); every other byte matches. |
| 2 Regression check (no cargo) | done | `tools/rs-oracle/tests/test_mutant_manifest.py`: **6 tests, 3/3 runs OK** (`python3 -m unittest discover -s tools/rs-oracle/tests -p 'test_mutant_manifest.py' -v`, logs `test-mutant-manifest-{1,2,3}.log` in the local evidence dir). Feeds a 4-key `[[test]]` block, a block followed by a comment, a block at EOF, a multi-line array value, and the real `Cargo.toml`; each output must `tomllib.loads` and contain no orphan (`required-features`, `../../tests/`, `rs-journal =`). |
| 3 Real oracle runs | done | All 12 edited oracles in strict mode, controls included, exit 0 — `rs-apply`, `rs-directory`, `rs-export`, `rs-join`, `rs-logon`, `rs-publisher`, `rs-resume`, `rs-rotation`, `rs-social`, `rs-team`, `rs-update`, `rs-ws`. Summaries: "H68 … 33 blocks, 2 negative controls caught", "H32 … 190 scripted rows", "H61 … 9 tapes", "H53 … 86 rows / 5532 packets", "H34 … 76 rows", "H60 … 9 scripts", "H57 … 65 rows", "H52B … 39 rows", "H55 … 246 rows", "H54 … 158 rows", "H67 … 13 blocks, 2 controls", "H30/H31 … clean". Three manifests pin `check.py` and were refreshed by exactly that pin (`rs-directory`, `rs-ws` upgrade and peer). `rs-ws` then passed **3/3 consecutive full runs**; earlier attempts hit a pre-existing counter race (Note 2). |
| 4 Ledger rows | done | `python3 tools/rs-oracle/classify_changes.py --from base/rs-f02 --to WORKTREE --audit-clean`: **1 row** (`PENDING`, `impact=none`, the audit row — all 20 changed files are outside the 825-file watched set), `task_owner=RS-F02`, appended with Python `csv` (`lineterminator='\n'`). Whole ledger re-validated: **662 data rows × 11 fields, 0 violations, 0 CR bytes**. |

## What changed

- **`tools/rs-oracle/mutant_manifest.py`** (new) — `filter_cargo_manifest(text, drop_blocks=('[[test]]', '[[example]]'), keep_examples=(), example_path='main.rs', drop_dev_dependencies=True, replacements=())`.
  A block is dropped from its header to the next table header (`[table]` / `[[array.of.tables]]`, detected by shape so an array literal in a value cannot end a block). Blank and comment lines inside the block are kept (they are inert and today's copier keeps them). `[dev-dependencies]` is dropped by table; its region ends at the next *kept* table header, which reproduces the old `in_dev` flag's behaviour across a following block. An oracle's own example is re-emitted as `name` + `path = "main.rs"`, dropping any other key.
- **Twelve `check.py` copiers** now build the disposable manifest through that helper (a `sys.path` line + import, and the inline `kept/skip/in_dev` loop replaced). Per oracle:

| Oracle | Blocks dropped | Example kept (`path = main.rs`) | Line replacements |
|---|---|---|---|
| `rs-apply`, `rs-update`, `rs-ws` (both copiers) | `[[test]]` | – | members |
| `rs-directory`, `rs-join`, `rs-logon` | `[[test]]` | – | members (+ example path for join/logon) |
| `rs-resume` | `[[test]]`, `[[example]]` | `resume_oracle` | members |
| `rs-rotation` | `[[test]]`, `[[example]]` | `rotation_oracle` | members |
| `rs-social`, `rs-team` | `[[test]]`, `[[example]]` | – | members + example path |
| `rs-export`, `rs-publisher` | none (wholesale copy) | – | members, default-members, `"../../` → `"../../../` |

  `rs-ws` has a second copier, `peer_mutant_crate()`, with the same header-plus-two-lines code; it is routed through the helper too (same oracle, same manifest surgery — leaving it would keep the class of bug alive).
  `rs-export`/`rs-publisher` copy the manifest wholesale and never dropped blocks; their shape-dependent step was the exact-string removal of the `[dev-dependencies]` block (a second dev-dependency key silently broke the offline build). That is now the helper's table drop; their block handling is intentionally unchanged so their copy stays byte-identical.
- **Manifest pins refreshed by exactly one line each** (brief: "refresh exactly that pin"):
  - `tests/Allegiance.Server.Rust.Tests/fixtures/directory/manifest.json` — `tools/rs-directory-oracle/check.py` SHA `f8819914…` → `df349bf7…`.
  - `tests/Allegiance.Server.Rust.Tests/fixtures/ws-upgrade/manifest.json` and `…/ws-peer/manifest.json` — `tools/rs-ws-oracle/check.py` SHA `8cd65ce0…` → `bb4d4612…`.
- **Glossary**: one additive bullet (Rust server section) naming the helper, the test and this report; `tools/check-glossary-links.py` → `1897 distinct paths OK`.
- Not touched: `tools/rs-jobs-econ-oracle/`, `tools/rs-oracle/config/`, anything under `src/`, `tests/` sources (only the three fixture `manifest.json` pins named above), dependencies, goldens, and `tools/rs-identity-oracle/` (Note 1).

## Item 1 proof — old vs new copier output

The harness loads the base `check.py` and the working-tree `check.py` side by side, stubs every build call, runs the real `mutant_crate()`/`peer_mutant_crate()` and compares the manifest bytes each copier writes (disposable trees under the worktree's ignored `.scratch/`, nothing committed):

```
rs-apply:      byte-identical except the orphaned 'required-features = ["update-https"]' line the old copier left (261 lines); new manifest parses
rs-directory:  byte-identical except the orphaned 'required-features = ["update-https"]' line the old copier left (393 lines); new manifest parses
rs-export:     byte-identical (20187 bytes, 727 lines); new manifest parses
rs-join:       byte-identical except the orphaned 'required-features = ["update-https"]' line the old copier left (393 lines); new manifest parses
rs-logon:      byte-identical except the orphaned 'required-features = ["update-https"]' line the old copier left (393 lines); new manifest parses
rs-publisher:  byte-identical (20187 bytes, 727 lines); new manifest parses
rs-resume:     byte-identical except the orphaned 'required-features = ["update-https"]' line the old copier left (264 lines); new manifest parses
rs-rotation:   byte-identical except the orphaned 'required-features = ["update-https"]' line the old copier left (264 lines); new manifest parses
rs-social:     byte-identical except the orphaned 'required-features = ["update-https"]' line the old copier left (261 lines); new manifest parses
rs-team:       byte-identical except the orphaned 'required-features = ["update-https"]' line the old copier left (261 lines); new manifest parses
rs-update:     byte-identical except the orphaned 'required-features = ["update-https"]' line the old copier left (261 lines); new manifest parses
rs-ws:         byte-identical except the orphaned 'required-features = ["update-https"]' line the old copier left (393 lines); new manifest parses
RESULT: 12/12 identical
```

The single diff hunk, for every block-dropping oracle:

```
@@ -208,3 +208,2 @@
 # default graph stays std-only).
-required-features = ["update-https"]
 
```

Why one line and not zero: the current `Cargo.toml` has **154 block regions, 153 with two keys and one with three** (`[[test]] update_https`, `required-features = ["update-https"]`). Today's copier keeps that third line, so it becomes an orphan key inside `[profile.release]`; keeping byte-identity for it would mean shipping the bug. Every other line of every copy is identical, including the 153 two-key blocks and all blank/comment lines. A three-key block now contributes nothing instead of one orphan line.

## Item 2 — regression test output

```
test_array_literal_is_not_a_block_end ... ok
test_block_at_eof_is_dropped ... ok
test_dev_dependencies_dropped_whole_table ... ok
test_four_key_block_and_comment ... ok
test_keep_examples_rewrites_the_kept_path ... ok
test_real_manifest_parses_without_test_or_example_tables ... ok
Ran 6 tests in 0.003s
OK
```

Run three times alone, all `OK`. The test reads no cargo, no network, no scratch.

## Item 3 — real oracle runs

Driver: `run-oracles.sh` (each oracle's normal strict mode; seeds only where the goldens live in the ignored `.scratch`). Run log `index.log`; per-oracle logs alongside it.

| Oracle | Mode | Exit | Summary line |
|---|---|---|---|
| rs-apply | strict | 0 | `RS-H68 update-apply oracle clean (33 blocks, 2 negative controls caught)` |
| rs-directory | strict after pin refresh | 0 | `H32 independent directory/discovery oracle clean (190 scripted rows)` |
| rs-export | strict | 0 | `H61 independent export oracle clean (9 tapes, per-recipient ordered export/status frames)` |
| rs-join | `--write` seed, then strict | 0 / 0 | `H53 independent mission join/roster oracle clean (86 scripted rows, 5532 per-recipient packets, 12 scripts)` |
| rs-logon | `--write` seed, then strict | 0 / 0 | `H34 independent logon/ping/leave oracle clean (76 scripted rows, 16 scripts)` |
| rs-publisher | strict | 0 | `H60 independent publisher oracle clean (9 scripts, ordered offer/completion traces)` |
| rs-resume | strict | 0 | `H57 independent reconnect/departure oracle clean (65 scripted rows, …)` |
| rs-rotation | strict | 0 | `H52B independent restart/rotation oracle clean (39 scripted rows, …)` |
| rs-social | `--write` seed, then strict | 0 / 0 | `H55 independent social oracle clean (246 scripted rows, 122 per-recipient packets, 13 scripts)` |
| rs-team | `--write` seed, then strict | 0 / 0 | `H54 independent team/owner/params oracle clean (158 scripted rows, 10580 packets, 13 scripts)` |
| rs-update | strict | 0 | `RS-H67 update-stage oracle clean (13 blocks, 2 negative controls caught)` |
| rs-ws | strict after pin refresh | 0 (3/3 runs) | `H30 independent WebSocket upgrade oracle clean` + `H31 independent WebSocket framing/queue oracle clean` (both halves; 2 controls each) |

Every oracle that has negative controls reported all of them caught (2 per oracle). `rs-directory` and `rs-ws` first failed on the pinned `check.py` digest — expected, since the pin's subject changed — and passed after exactly that pin was refreshed.

The `.NET` runs waited on `/tmp/allegiance-test-tiers.lock` inside each oracle (`Waiting for shared .NET test lock`); no `check.py` was wrapped in `flock`.

## Item 4 — ledger

Command (exact):

```
python3 tools/rs-oracle/classify_changes.py --from base/rs-f02 --to WORKTREE --audit-clean
```

Output: one header + one row:

```
PENDING,no watched path changed (20 file(s) outside the watched set),none,n/a (the diff intersects no contract path),n/a,none,RS-F02,next review (<=2 working days),,,outstanding
```

Run once after the pin/glossary edits so the row describes the final tree; the draft's `task_owner` was set to `RS-F02` (it drafts `RS-H01 catch-up`), `commit=PENDING`, written with `csv.writer(..., lineterminator='\n')`. Post-append validation with Python `csv`: 662 data rows, every row 11 fields, 0 CR bytes (`grep -c $'\r'` = 0).

## Evidence

Harness `ab_manifest.py`, `run-oracles.sh`, `ab.log`, `index.log`, `ws-runs.log` and every
per-oracle/test log are kept outside the repo at a local evidence directory outside the repo (168 KB).

## Notes

1. **`rs-identity-oracle` also defines `mutant_crate()`** with the same header-plus-two-lines code, but it is not in the brief's edit list ("Edit only … these oracles"), so it was left untouched; it still copies a three-key block incorrectly. One-line follow-up: pass it the same helper (`drop_blocks=('[[test]]',)` for its copier).
2. **`rs-ws` has a pre-existing counter race, not caused by this change.** Its fixture comparison intermittently differs at `[1].source.attempts` (the Rust driver snapshots the source bucket around a settle turn), at a different script each run (`accept-basic`, `origin-list`, `next-id-overflow`, `refusal-cases`). The **unmodified `base/rs-f02` `check.py` reproduces it** (`next-id-overflow`, same field) in this environment (host load average 14–23 while other lanes ran). No oracle logic was changed here — only its manifest copier. After the two pins were refreshed it passed **3/3 consecutive runs** (`rs-ws-run{1,2,3}.log`, exits 0, both halves each time: 18 upgrade fixtures, the live loopback proof, both upgrade controls, 16 peer fixtures, both peer controls).
3. No solution build/fast tier was run: no `src/`, `tests/` source, csproj, dependency or production code changed — the edit surface is Python oracle tooling plus docs, and each run above builds and exercises the C# oracle and the Rust example it touches.

## Review note (Claude, 2026-12-10)

- Accepted as delivered. All work predates the 22:55 DeepSeek crash; the Gemma fallback session changed no file.
- Note 1 is closed in the merge. `tools/rs-identity-oracle/check.py` now uses the shared `filter_cargo_manifest`
  (`drop_blocks=('[[test]]',)`) and gains the `import sys` it lacked. On the current manifest its output equals the old
  copier's except for the orphan `required-features` line. No fixture manifest pins that file. The next gate exercises
  it, with its negative controls.
- Note 2 (`rs-ws` `[1].source.attempts` race, reproduced on base) needs a follow-up and a TEST_FLAKES entry.
- The evidence location is now described without a home path.
