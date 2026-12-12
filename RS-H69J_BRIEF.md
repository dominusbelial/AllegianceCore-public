# RS-H69J — Rust server port: ordinary configured games

Repo: `AllegianceCore` (public). Base: **`base/rs-h69j`** in your clone (integration with RS-H69I merged; run `git log --oneline -1 base/rs-h69j` and
quote it in the report).
Report: `docs/reports/RS_H69J_ORDINARY_CONFIGURED_GAMES.md`, created first and kept current, with a `## Brief items` table (item / `done` or `not done` / evidence)
and real start/end clock times per item from `date`. Time cap 5 h. Runs on the **codex lane**. Split from RS-H69I
(Domingo 2026-12-11: smaller tasks): finish THESE items fully rather than starting others.

**Do not edit:** `src/Allegiance.Server.Rust/src/{wire*,net*,transport*}`; the existing `src/sim/*`, `src/collision/*`,
`src/session/*`, `src/rules/*`, `src/visibility/*`, `src/broadcast/*`, `src/service/*` modules (call only; their interfaces
are fixed — an additive accessor only if unavoidable, justified in the report, and placed so it does not split an existing doc
comment); the existing `tools/rs-*-oracle/` dirs other than `tools/rs-process-oracle/`; `tools/rs-oracle/` except the
config files item 1 names; `src/Allegiance.Core/Determinism/`, `src/Allegiance.Server/` and `src/Allegiance.Update/` (read
only); `src/Allegiance.Core/` production code (an opt-in test seam only if unavoidable — justify it); any client code.

**Your home:** `src/Allegiance.Server.Rust/src/main.rs`, `src/Allegiance.Server.Rust/src/server*`, `tools/rs-process-oracle/`,
`tests/Allegiance.Server.Rust.Tests/process*.rs` and fixtures under `tests/Allegiance.Server.Rust.Tests/fixtures/process/`;
**additive, opt-in** changes to `tools/rs-clients/` (existing defaults and options byte-for-byte the same);
`tests/Allegiance.Server.Rust.Tests/config_compat.rs` per item 3; and for item 1 only,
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


Item 1 may edit `tools/rs-oracle/config/supported.json` and `tools/rs-process-oracle/refused-settings.csv` (RS-F03 rule).

Native source (read only, every lane): `/srv/corpus/Allegiance/src/`. C# process owner: `src/Allegiance.Server/Server.cs`,
`Server.Lifecycle.cs`, `Program.cs`; cite C# file:line for every wiring decision and classify differences (native design /
era constraint / bug). Same method as RS-H69D/H/I: every adapter is proved by a public fixture scenario compared
snapshot-by-snapshot against production C# plus a compiled negative control. Keep earlier reports and ledger rows unchanged;
write your own report and rows (owner `RS-H69J`).

**Read first:** `docs/reports/RS_H69I_ORDINARY_GAMES_2.md` (§ Remaining) and `RS_H69H_ORDINARY_GAMES.md`, then `RS_F03_CONFIG_LEDGER.md` (supported/refused format), `tools/rs-process-oracle/refused-settings.csv`, `tools/rs-oracle/config/supported.json`, `src/Allegiance.Server.Rust/src/server/bootstrap.rs`.

## Goal

`ServerConfig.Games` boots the world and serves joins instead of refusing, on the real resolved-config path.

## Items

1. **Consumers:** `Bootstrap::resolved` refuses every default config today (unported consumers such as AutoNextMatch and
   Broadcast). Compose the consumers an ordinary default config needs; each setting moves from `refused-settings.csv` to
   `tools/rs-oracle/config/supported.json` only with its real Rust consumer `file:line` (RS-F03 format). List every setting
   you leave refused and why.
2. **Start:** the real binary starts an ordinary configured Game (public fixture config) and accepts a TCP and a WS join;
   compare the join/admission transcript with C# (process oracle scenario + compiled control). Remove the RS-H69D refusal
   rows that no longer apply.
3. **`config_compat.rs`:** assert the real resolved start, including `quickPlayBalance` reaching `join.quick_play_balance`;
   add a fixture that is still refused, exiting 1 naming a `ServerConfig` path. `tools/rs-oracle/config/check.py` green.
L. **Ledger and glossary:** glossary bullet (additive); `changes.csv` rows via `tools/rs-oracle/classify_changes.py --from
   base/rs-h69j --to WORKTREE --audit-clean`; **`PENDING`** commit column; owner (7th field) **`RS-H69J`** on every row including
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
