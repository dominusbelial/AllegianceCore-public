# RS-H69L — Rust server port: live finale and rotation

Repo: `AllegianceCore` (public). Base: **`base/rs-h69l`** in your clone (integration with RS-H69K merged; run `git log --oneline -1 base/rs-h69l` and
quote it in the report).
Report: `docs/reports/RS_H69L_LIVE_FINALE_AND_ROTATION.md`, created first and kept current, with a `## Brief items` table (item / `done` or `not done` / evidence)
and real start/end clock times per item from `date`. Time cap 5 h (raised from 4 h for the added items R1-R4). Runs on the **codex lane**. Split from RS-H69I
(Domingo 2026-12-11: smaller tasks): finish THESE items fully rather than starting others.

**Do not edit:** `src/Allegiance.Server.Rust/src/{wire*,net*,transport*}`; the existing `src/sim/*`, `src/collision/*`,
`src/session/*`, `src/rules/*`, `src/visibility/*`, `src/broadcast/*`, `src/service/*` modules (call only; their interfaces
are fixed — an additive accessor only if unavoidable, justified in the report, and placed so it does not split an existing doc
comment); the existing `tools/rs-*-oracle/` dirs other than `tools/rs-process-oracle/`; `tools/rs-oracle/`;
`src/Allegiance.Core/Determinism/`, `src/Allegiance.Server/` and `src/Allegiance.Update/` (read
only); `src/Allegiance.Core/` production code (an opt-in test seam only if unavoidable — justify it); any client code.

**Your home:** `src/Allegiance.Server.Rust/src/main.rs`, `src/Allegiance.Server.Rust/src/server*`, `tools/rs-process-oracle/`,
`tests/Allegiance.Server.Rust.Tests/process*.rs` and fixtures under `tests/Allegiance.Server.Rust.Tests/fixtures/process/`;
**additive, opt-in** changes to `tools/rs-clients/` (existing defaults and options byte-for-byte the same);
`tests/Allegiance.Server.Rust.Tests/config_compat.rs` only if a refusal it asserts changes (RS-H69J owns the config migration; you may not edit
`tools/rs-oracle/config/supported.json` plus `tools/rs-process-oracle/refused-settings.csv` (the RS-F03 format: a setting
leaves the refused list only when a `supported.json` entry names its real Rust consumer `file:line`).

Shared ledger/glossary files: additive edits only. Add only your own `[[test]]`/`[[example]]` blocks to `Cargo.toml`, each
exactly the header plus `name` and `path` (no `required-features` or other keys; gate optional code with `#![cfg(...)]` in the
file). **No new dependency**; `cargo deny --locked check` must stay clean (if a dependency seems unavoidable, stop and say so).
Wait for `/tmp/allegiance-test-tiers.lock` before .NET test runs; never wrap the oracle `check.py` scripts in `flock`.
**No oracle manifest may pin a shared file** (`Cargo.toml`, `Cargo.lock`, `lib.rs`, `sim.rs`, `broadcast.rs`, `visibility.rs`,
`collision.rs`, `service.rs`, `session.rs`, `rules.rs`, `net.rs`, ledgers, glossary): pin only files you own. **If you add an
accessor to a fixed-owner file that another oracle pins, refresh exactly that pin with that oracle's `--write`, confirm its
goldens are byte-identical (`git diff --stat` on its goldens dir shows nothing), and list each repin in the report.**
Goldens and manifests your strict `check.py` compares against must be committed files under your oracle dir or
`tests/Allegiance.Server.Rust.Tests/fixtures/` — never only under `.scratch/` (strict mode must pass on a fresh checkout).
**Public repo hygiene: no absolute home paths anywhere, including evidence lines in the report** (write `.scratch/...`).
**Keep the report concise** and **keep your context small**: read large files in parts, pipe long output through
`tail`/`grep`.


Native source (read only, every lane): `/srv/corpus/Allegiance/src/`. C# process owner: `src/Allegiance.Server/Server.cs`,
`Server.Lifecycle.cs`, `Program.cs`; cite C# file:line for every wiring decision and classify differences (native design /
era constraint / bug). Same method as RS-H69D/H/I: every adapter is proved by a public fixture scenario compared
snapshot-by-snapshot against production C# plus a compiled negative control. Keep earlier reports and ledger rows unchanged;
write your own report and rows (owner `RS-H69L`).

**Read first:** `docs/reports/RS_H69I_ORDINARY_GAMES_2.md` (§ Remaining) and `RS_H69H_ORDINARY_GAMES.md`, then `RS_H52B_RESTART_ROTATION.md`, `RS_F06_ROTATION_SEED_DRAWS.md`, the H59 finale owner under `src/rules/`.

## Goal

A live victory from the actual simulation triggers publication → rotation → `on_game_over` exactly once, through the real tick.

## Items

1. **Finale from the sim:** finale / deadline / elimination decided by the actual simulation (not a fixed countdown or a
   manual ordering test) triggers H52 publication → H52B rotation → H67 `on_game_over` exactly once through the real tick.
   C# comparison scenarios for at least two victory kinds + compiled controls (double fire, missed fire).
2. **Next match:** the rotated successor world serves a rejoin on the same connection path; transcript compared with C#.
L. **Ledger and glossary:** glossary bullet (additive); `changes.csv` rows via `tools/rs-oracle/classify_changes.py --from
   base/rs-h69l --to WORKTREE --audit-clean`; **`PENDING`** commit column; owner (7th field) **`RS-H69L`** on every row including
   the audit row; LF only; validate with Python `csv` (11 fields).

If the cap is not enough, finish items in order, keep green what was green, and end with an exact list of what remains and
why — never leave a half-wired adapter that breaks an existing test.

## Out of scope

Anything another RS-H69 split task owns (RS-H69J configured Games, RS-H69K claimed games + smoke, RS-H69L finale →
rotation, RS-H69N defend/retreat/reload rules, RS-H69M automation host adapters, RS-F07 dispatch gaps), ≥10k replays,
performance work, CI, Docker, rig/VPS, client code, extra suites the brief does not name.

## Verification

- From `src/Allegiance.Server.Rust`: `cargo fmt --all --check`, `cargo clippy --workspace --all-targets --locked -- -D warnings`
  **and** the same with `--all-features`, `cargo test --workspace --locked --no-fail-fast` 3× with `TMPDIR=/tmp`
  (report passed/failed counts of each run); `cargo deny --locked check` if available (else say so). `#![forbid(unsafe_code)]`
  stays. (Gate 13 failed on fmt/clippy alone — run both before you finish.)
- `dotnet build AllegianceCore.slnx` 0 errors / 0 new warnings (`-p:NuGetAudit=false` acceptable — say so);
  `tools/build-tools.sh` green; `tools/rs-clients/check.py` and `smoke.py`, `tools/rs-admin-oracle/check.py` + `live.py`,
  `tools/rs-join-oracle/check.py` (`--write` once, then strict) + `live.py`, `tools/rs-events-oracle/check.py` + `live.py`,
  `tools/rs-resume-oracle/check.py`, `tools/rs-directory-oracle/check.py` + `live.py`, `tools/rs-metrics-oracle/check.py`,
  `tools/rs-oracle/config/check.py`, plus `tools/rs-process-oracle/check.py` (`--write` then strict, from a state where the
  golden exists only as a committed file). Oracles that take `--core` get the real core:
  `--core $ALLEGIANCE_ARTWORK_PATH/PCore001.igc` (with `ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork`), never a literal `core`.
  Any oracle whose pin you refreshed: its strict check and negative controls. Claude runs the full oracle sweep at merge.
- If you add a C# seam: its classes 3× and ONE fast tier.
- **Every item needs actual run output in the report**; an item without a run is `not done`.
- Public repo hygiene: no secrets, personal emails, absolute home paths, private IPs, no private game data. Evidence
  ≤ 2 MB. No commits/pushes; no `git stash`. Leave changes in the working tree.

## Added items (Claude, 2026-12-12, from a verified GPT-6.3 review — the V2b rig smoke needs one clean rotation)

These are in scope for this task. For item R1 only, additive changes to `src/session/resume/engine.rs` are allowed
(justify each; refresh exactly the pins it affects with their own `--write`, goldens unchanged).

R1. **Rotation keeps one record per peer.** `resume.rotate()` (`src/session/resume/engine.rs:487-535`) never touches
    `peers`; `process.rs:497-518` then calls `resume.seat` for every migrant and `insert_peer` (`engine.rs:223-227`)
    appends without dedup, so `peer_count()` doubles per migrant, the directory/discovery count is wrong
    (`process.rs:1204,1827`), `disconnect` (`engine.rs:254`) removes the old record and the new one leaks, and
    `account` is lost. Parked seats are not filtered before `synchronize` (`process.rs:532-537`). Fix to match C#;
    test across two rotations: player count, directory count, disconnect after rotation, account kept.
R2. **Successor world parameters.** The successor's death host is hard-coded `Host::new(20261207, 32767)`
    (`server/world.rs:249`); boot uses the mission seed and configured lives (`process.rs:1316-1319`). Use the
    successor mission's values exactly as C# does; test with configured lives.
R3. **Commit boundary at match end.** `services.rs:339-342` publishes and flushes results, then rotates; the matcher is
    installed only `if declared` after a successful rotation (`process.rs:1704-1708`); emit errors are ignored. Make
    finale → results → rotation → `on_game_over` one ordered, exactly-once transition: a failure part-way is logged and
    never yields repeated results or a half-rotated world (fault-injection test via a test-only seam).
R4. **Countdown projection.** The countdown `deadline` never reaches `countdown_start` (`session/social.rs:1010-1020`,
    `rules/matchplay.rs:253,473`): fix in your home (or by an additive accessor, justified) so the projected countdown
    matches C#.
