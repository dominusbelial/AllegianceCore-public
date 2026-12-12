# RS-F11 — Rust server port: dispatch each packet once in wire order; no rewriting of queued output

Repo: `AllegianceCore` (public). Base: **`base/rs-f11`** in your clone (`git log --oneline -1 base/rs-f11`, quote it in the
report). Report: `docs/reports/RS_F11_DISPATCH_ORDER.md`, created first and kept current, with a `## Brief items` table
(item / `done` or `not done` / actual run evidence) and real start/end times from `date`. Time cap 4 h. Runs on the
**codex lane** after RS-F07. Do not touch `src/rules/loss.rs` or `server/live/death.rs` (RS-F10 on hermes owns them).

## Background (Claude, 2026-12-12, from a verified GPT-6.3 review)

- **Queued output is rewritten.** On every authenticated packet the process calls `world.session.replay_notices(&mut
  process.out)` (`src/Allegiance.Server.Rust/src/server/process.rs:1491-1496`), which scans all packets already queued
  for that peer and replaces every FMID 5 (BUY_LOADOUT_ACK) with `loadout()` → `BuyLoadoutAck::from_parts(..., false,
  false)` (`server/live/session.rs:400-407,427-452`); queued SET_CLUSTER is rewritten and reposition re-authorised too.
  `process.out` is only frozen at `project()` after the whole drain, so a purchase followed by any other packet from the
  same peer in the same drain loses `fBoughtEverything`/`FLaunch`. C# keeps `buy.FLaunch`
  (`src/Allegiance.Server/Server.ShipCommands.cs:3150-3158`). Bots buy, launch and send flight input within ~50 ms, so
  this likely breaks launches at scale. The helper's own doc comment says it is meant only for retained-seat replay.
- **Two dispatch passes.** `process.dispatch(...)` runs first, then `world.session.packet(...)` over the whole body
  (`process.rs:1476-1503`), so behaviour depends on how packets were batched by the transport and on tick timing.
- **Expiry keeps seats.** `retire_departed` (`src/session/resume/engine.rs:731-735`) only sets `alive=false`, but
  `process.rs:1155-1156` tests `!ships.contains_key(&ship)`, so `join.leave` / `teams.departed` never run for an expired
  reconnect seat and the departure packets from `advance` are dropped (`let _ =`). C#: `Server.ReconnectGrace.cs:370-416`.

## Items

1. **Replay without rewriting.** Retained-seat notices are replayed from a dedicated replay list built when a seat is
   resumed, appended in C# order; nothing ever scans or mutates packets already queued in `process.out`. Regression vs C#:
   buy → launch → flight input in one drain keeps the ack's `fBoughtEverything`/`FLaunch` byte-identical to C#; a real
   retained-seat resume still replays exactly what C# replays. Compiled negative controls for both.
2. **One pass, wire order.** Each inbound packet is dispatched exactly once, in wire order, through a single router;
   the outcome must not depend on transport batching. Prove it: the same packet sequence delivered as one batch, as
   single packets, and split across ticks yields identical output (and equals C#) in `tools/rs-process-oracle/dispatch.py`
   scenarios; compiled control (e.g. a second pass) is caught.
3. **Expiry cleanup.** An expired reconnect seat runs the same departure path as C# (leave/departed, the `advance`
   packets delivered, not dropped); test with reconnect enabled against C#.
4. **Ledger and glossary** (owner `RS-F11`, same rules as RS-F07: `classify_changes.py --from base/rs-f11 --to WORKTREE
   --audit-clean`, `PENDING`, LF, 11 fields).

## Home and limits

Your home: `src/Allegiance.Server.Rust/src/server*` (except `server/live/death.rs`), `src/Allegiance.Server.Rust/src/main.rs`,
`tools/rs-process-oracle/`, `tests/Allegiance.Server.Rust.Tests/process*.rs` and fixtures under
`tests/Allegiance.Server.Rust.Tests/fixtures/process/`. `src/session/resume/engine.rs`: additive accessor only if
unavoidable (justify it; refresh exactly the pins it affects with their own `--write`, goldens unchanged). Everything else
read only, including all C# and the native source `/srv/corpus/Allegiance/src/`. No new dependency; `#![forbid(unsafe_code)]`
stays. No commits, pushes or `git stash`. Same shared-file and pin rules as the RS-H69 briefs (no oracle manifest pins a
shared file; strict goldens are committed files).

## Verification

From `src/Allegiance.Server.Rust`: `cargo fmt --all --check`; Clippy `-D warnings` default and `--all-features`;
`cargo test --workspace --locked --no-fail-fast` 3× with `TMPDIR=/tmp`. `tools/rs-process-oracle/dispatch.py` (`--write`
once, then strict) and `tools/rs-process-oracle/check.py` (`--write` then strict); `tools/rs-integration-oracle/check.py`
default 3× (must exit 0, identical inventory); `tools/rs-resume-oracle/check.py`; `tools/rs-join-oracle/check.py` + `live.py`;
`tools/rs-events-oracle/check.py` + `live.py`. `--core $ALLEGIANCE_ARTWORK_PATH/PCore001.igc`
(`ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork`) where taken. Wait for `/tmp/allegiance-test-tiers.lock` before .NET test
runs; never `flock` the oracle scripts. Every item needs actual run output in the report. Public repo hygiene: no absolute
home paths, secrets or private IPs.
