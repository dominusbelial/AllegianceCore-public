# RS-F07: process dispatch parity gaps found by the RS-H69B integration replay

Repo: `AllegianceCore` (public). Base: **`base/rs-f07`** (integration with RS-H69B, RS-H69I and RS-F05 merged; `git log
--oneline -1 base/rs-f07`, quote it in the report).
Report: `docs/reports/RS_F07_DISPATCH_PARITY.md`. Create it first, with a `## Brief items` table (item / `done` or
`not done` / actual run evidence) and real start/end times from `date`. Time cap 5 h. Runs on the **codex lane**.

**Your home:** `src/Allegiance.Server.Rust/src/main.rs`, `src/Allegiance.Server.Rust/src/server*`,
`tests/Allegiance.Server.Rust.Tests/process*.rs` and their fixtures, `tools/rs-process-oracle/` (new scenarios/controls
only; never loosen a comparison), and `tools/rs-integration-oracle/findings.json` + `goldens/` + `manifest.json` (rewritten
only by that oracle's own `--write`). **Do not edit:** `src/Allegiance.Server.Rust/src/{wire*,net*,transport*}`; the
existing `src/sim/*`, `src/collision/*`, `src/session/*`, `src/rules/*`, `src/visibility/*`, `src/broadcast/*`,
`src/service/*` modules (call only; an additive accessor only if unavoidable, justified, not splitting a doc comment);
any C# (`src/Allegiance.Server/`, `src/Allegiance.Core/` — C# is the oracle); other oracles' files except pins (below);
client code. Add only your own `[[test]]` blocks to `Cargo.toml` (header + `name` + `path`). **No new dependency.** No
oracle manifest may pin a shared file. If you add an accessor to a fixed-owner file another oracle pins, refresh exactly
that pin with that oracle's own `--write`, confirm its goldens are byte-identical, and list each repin. Public repo
hygiene: no absolute home paths anywhere (write `.scratch/...`). Keep the report concise and your context small.

Native source (read only): `/srv/corpus/Allegiance/src/`. Cite C# file:line for every change and classify differences
(native design / era constraint / bug).

**Read first:** `docs/reports/RS_H69B_COVERAGE_INTEGRATION.md` (§ First divergences and owners), `tools/rs-integration-oracle/
README.md` and `findings.json`, then `docs/reports/RS_H69I_ORDINARY_GAMES_2.md` and `RS_F05_*.md`. **Start by running
`python3 tools/rs-integration-oracle/check.py` (default mode) on your base** and record the current inventory: RS-H69I may
already have closed some of the gaps below. Work from that inventory, not from this list.

## Items (fix in this order; each fix proved by the integration family turning equal plus a compiled negative control)

1. **Own `SHIP_STATUS(90)` after join** (7 families: post-join visibility, admin, movement/fire, metrics and the families
   behind them). C# sends the joining client its own `SHIP_STATUS(90)` (`Server.Lobby.cs:5403-5418`); Rust's join
   acknowledgement/history path (`server/output.rs:280-338`) never does — first missing packet 31 (ordinary fixture) /
   29 (live fixture). Make Rust emit it at the same point with the same body. **Order:** native sends the status block before the
   pose (`FedSrv.CPP:3691-3719` flushed, then the per-player updates at `:4187`). RS-F05's integration contract normalises
   an adjacent own-ship SHIP_STATUS(90)/SINGLE_SHIP_UPDATE(78) pair on BOTH sides (C# writer-thread race), so it cannot see
   a wrong Rust order for that pair: add a Rust test that asserts the RAW wire order status-then-pose without that
   normalisation.
2. **`PLAYER_READY(45)` and `CHATMESSAGE(23)` dispatch:** `server/process.rs:624-858` dispatches only `21` to chat; 23 and
   45 are dropped. Wire them to their existing owners as C# does (`Server.Dispatch.cs:609`, `:1925`). Families:
   join-team, social-chat.
3. **Dock/launch ingress:** `server/live/session.rs:469-477` forwards only a subset; messages 48 and 184 never reach H43/H44,
   so a requested launch does not happen (C# consumes 4 mission draws and sends a new `SET_CLUSTER`; Rust stays docked
   with 1). Follow `Server.Dispatch.cs:916-958`. Family: docking-transit.
4. **Player donation `67` → `MONEY_CHANGE(60)`:** `session.rs:523-530` forwards bucket donation 64 only and
   `process.rs:857-858` drops 67. Route it to the existing H48/H49 owner as `Server.Economy.cs:312-390` does. Family:
   economy-production.
5. **Skill rows:** `process.rs:1064` consumes the latch but nothing calls `Admin::set_skill_rows`; C# emits
   `[skills] match 1 side 0 snapshot` and the SC1 rows (`Server.Skills.cs:11-15`). Family: metrics-output.
6. **Successor map-seed draw (found by RS-F06):** `server/world.rs:161-164` and `rules/rotation/world.rs:118-123` draw the
   fixed-map seed with `next_max(i32::MAX)`; C# `Server.Lifecycle.cs:1534` and `:1659-1662`
   (`Rng.Next(stream, TapeSites.MapSeedFromMission)`) is `Random.Next()` — use `next_i32()` in both (this brief opens
   exactly those two draws in `rules/rotation/world.rs`). It is the current `matchplay-rotation` first divergence
   (`rng.draws.mission[4].argumentA`, Rust 2147483647 vs C# 0). Add a unit test with a seed where the two functions differ
   (see `seed_draws_are_next_not_next_int32_max` in `tests/Allegiance.Server.Rust.Tests/rotation.rs`); refresh any pin of
   `rules/rotation/world.rs` with that oracle's own `--write` (goldens byte-identical).
7. **Update staging** stays refused (`server/bootstrap.rs:423-424`, feature-gated by decision; no new HTTPS dependency or
   trust override). Do not change it; confirm it remains the only expected finding for `update-staging` and say so.
8. **Re-baseline:** `tools/rs-integration-oracle/check.py --write`, then `check.py` (default mode) twice; report families
   equal before/after and the remaining `findings.json` entries, each with its owner. `tools/rs-process-oracle/check.py`
   strict stays green (`--write` only for scenarios you add). Ledger: `changes.csv` rows via
   `tools/rs-oracle/classify_changes.py --from base/rs-f07 --to WORKTREE --audit-clean`, **`PENDING`** commit, owner
   (7th field) **`RS-F07`** on every row including the audit row, validated with Python `csv` (11 fields); glossary bullet.

If the cap is not enough, finish items in order, keep green what was green, and end with the exact remaining list.

## Verification

From `src/Allegiance.Server.Rust`: `cargo fmt --all --check`; `cargo clippy --workspace --all-targets --locked -- -D warnings`
and with `--all-features`; `cargo test --workspace --locked --no-fail-fast` 3× with `TMPDIR=/tmp` (counts per run);
`cargo deny --locked check`. `dotnet build AllegianceCore.slnx` 0 errors. Oracles: `tools/rs-integration-oracle/check.py`,
`tools/rs-oracle/coverage/check.py`, `tools/rs-process-oracle/check.py`, `tools/rs-join-oracle/check.py` + `live.py`,
`tools/rs-events-oracle/check.py` + `live.py`, `tools/rs-admin-oracle/check.py` + `live.py`, `tools/rs-metrics-oracle/
check.py`, `tools/rs-oracle/config/check.py`; any oracle whose pin you refreshed, strict + negative controls. Oracles that
take `--core` get `--core $ALLEGIANCE_ARTWORK_PATH/PCore001.igc` (`ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork`). Wait for
`/tmp/allegiance-test-tiers.lock` before .NET test runs; never `flock` the oracle scripts. Every item needs actual run output
in the report. No commits/pushes; no `git stash`.

## Continuation (Claude review, 2026-12-12) — read this first if your report already exists

Your first run is in this worktree (report `docs/reports/RS_F07_DISPATCH_PARITY.md`, evidence in `.scratch/rs-f07/`).
Items 1-7 are ACCEPTED. The scope exceptions you requested for item 8 are APPROVED, limited to exactly these
harness repairs, so the gate goes green:

A. Legacy process oracle (`tools/rs-process-oracle/normal_game.py` and whatever compares `process.*.migration`): apply
   the SAME adjacent own SHIP_STATUS(90)/SINGLE_SHIP_UPDATE(78) canonicalization the integration oracle already uses
   (RS-F05 `canonical_own_status_pose`: only an adjacent pair, only the recipient's own ship, applied to BOTH sides,
   never dropping or reordering anything else). Reuse that function rather than re-implementing it if practical. Add a
   compiled/scripted negative control proving a non-adjacent or non-own reorder still fails. Rust keeps the native
   90->78 order (item 1); do not change Rust output to satisfy C#.
B. Integration oracle determinism: `TranscriptClient.cs` stops recording at the final PING 69001 barrier (inclusive) on
   both backends; the rotation fixture is allowed to reach its final barrier; `contract.py` follows announced
   replacement own ships (JOINED_MISSION identity) for the same adjacent own-pair rule. No other comparison loosened; no
   finding hidden: a real divergence before the barrier must still be reported.
C. Regenerate `tools/rs-integration-oracle/findings.json` (and its golden if the contract requires) with `--write` once,
   then run the DEFAULT mode 3 times: all three must exit 0 with identical inventory (no drift). Report equal/findings
   counts for each.
D. Process oracle: full write once, then strict once; must exit 0. Repin only through each oracle's own `--write`.

Do NOT touch `tools/rs-oracle/coverage` (the 153-settings drift is already fixed on integration by Claude). Ledger rows
owner RS-F07, LF, 11 fields; update the report's item 8 row and Verification table with the actual new runs. Same
rules: no commits, pushes or stash; time cap 3 h for this continuation; stop and report "not done" rather than widen
anything beyond A-D.
