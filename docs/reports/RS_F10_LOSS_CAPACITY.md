# RS-F10 — H51 loss engine capacity sized to the mission, and panic-safe deaths

- Task: RS-F10, hermes lane. Base: **`base/rs-f10`** = `735bc1bf7 Rust plan: add V2b informal rig smoke after RS-H69L`
  (`git log --oneline -1 base/rs-f10`). Worktree `wt-rs-f10`, branch `hermes/rs-f10`; changes left
  uncommitted in the working tree (no commit, no push, no `git stash`).
- Start: `Sat Dec 12 08:42:53 -05 2026`. End: `Sat Dec 12 11:10:00 -05 2026` (2 h 27 min, under the 4 h cap).
- Edit set only: `src/Allegiance.Server.Rust/src/rules/loss.rs`, `src/Allegiance.Server.Rust/src/server/live/death.rs`,
  the startup gate lines of `src/Allegiance.Server.Rust/src/server/process.rs`, `tools/rs-loss-oracle/`,
  `tools/rs-oracle/config/supported.json`, `tests/Allegiance.Server.Rust.Tests/config_compat.rs`, the ledger, the
  glossary and this report. No dependency added; `#![forbid(unsafe_code)]` untouched; no golden of the frozen RS-H51
  tapes changed.

## Brief items

| Item | State | Actual run evidence |
|---|---|---|
| 1. Mission-sized storage; startup refusal removed (only a C#-enforced limit kept); no capacity assert/panic on a game-reachable path | done | `rules/loss.rs`: the ten fixed capacities are gone (`MAX_SIDES/PEERS/SHIPS/HULLS/STATIONS/SECTORS/PARTS/MESSAGES` deleted; `MAX_TRACK 8` stays as native `c_iDamageSlotCount`, `Igc/igc.h:4928`; `MAX_PACKET/DMG_MATRIX` are wire/core bounds). `LossConfig` and `Loss` are `Vec`-backed (`Slots<T>` keeps the adapters' mission-order slot writes), `ShipFact.parts`/`ShipState.parts` are per-ship `Vec` (wire cap 255, `Ship.cs:3408-3421`), the message pool is reserved from peers/ships/stations and grows; every former `expect`/`assert!` on the aftermath path is now a named `LossError` that `self.fail()` logs and the tick continues. `process.rs`: the bounded-registry refusal (old 1279-1290) is replaced by the one limit the C# server enforces — per-team > 200 (MISSIONDEF byte + `MissionParamsMsg.cs:548-549`, native `Igc/igc.h:1212,1452-1456`). Byte identity: the three frozen tapes still match (see item 3). |
| 2. Panic-safe death host: `host` restored on every exit path, loud logging, test seam + second death still emits KILL_SHIP/eject | done | `server/live/death.rs`: `host_death` no longer keeps the host out of `self` across fallible work — the death runs in `apply_death(host, victim)` (single exit, host always returned) inside `catch_unwind` with a pre-death recovery copy; a panic or a named `LossError` is logged to stderr (`[H51 death] … host restored, later deaths continue`) and recorded in `Host.failures`. Test seam `Host::fail_next_death(bool)`; unit test `server::live::death::tests::one_failed_death_does_not_disable_later_deaths` passes (`cargo test --lib`: 1 passed): after the injected failure the host is `Some`, `failures` names `injected death failure`, `packets` are empty, and the **next** death emits fmid **105 (KILL_SHIP)** and **77 (EJECT)**. |
| 3. Scale proof: goldens byte-identical, real-scale fixtures vs production C#, compiled negative control | done | `tools/rs-loss-oracle/check.py --negative-controls`: **7/7 tapes byte-identical** (`smoke 8a57c05…`, `scripted df61be8…`, `live c1343b7…` unchanged; new `scale50 b8e8871…`, `scale100 cdd7640…`, `bigmap d27d45d…`, `parts b2278f0…`), 3 compiled mutants caught: `kill-credit-to-ejected-pod`, `lives-decrement-skipped`, **`sector-order-reversed`** (the new storage control: reversing the sector walk in `deactivate_side` is caught on the >16-sector tape at step 5, first differing row a packet row). `git diff --stat goldens/` = `manifest.json` only; `sha256sum -c` of the three frozen `.trace.gz` = OK. |
| 4. Cost check: no per-tick heap allocation on the loss path after warm-up, before/after loss-path time | done | `RS_LOSS_BENCH=1` on the handler-only pass (a fresh engine, trace dump excluded, assembly outside the window): `scripted` (the 5-peer/7-ship RS-H51 world) **0 allocs / 0 bytes / 15 steps, 25.8 µs**; `scale50` (100 peers) **0/0 / 8 steps, 69 µs**; `parts` **0/0 / 3, 4.9 µs**; `scale100` (200 peers, 203 ships) **0 allocs / 0 bytes / 5 steps, 71 µs** (~14 µs per 200-peer step). Before/after on the same 8-peer tape with the identical harness: base **40.5 µs, 9 allocs / 174 B** vs new **25.8 µs, 0 allocs / 0 B** (the base's `format!` chat lines and `String::from_utf8_lossy(..).into_owned()` are gone). `bigmap` has exactly 1 allocation (94 KB) — the message pool growing once on the double-station elimination, mid-match growth the native pool also allows. |
| 5. Config: `ServerConfig.Games.MaxPlayersPerTeam` no longer refused by H51 | done | `tools/rs-oracle/config/supported.json` citation now names both consumers (`configured.rs:118` MISSIONDEF clamp; `process.rs:1289` the retained 1..=200 gate). `tests/Allegiance.Server.Rust.Tests/config_compat.rs`: new `games_max_players_per_team_is_not_refused_by_the_loss_engine` (caps 8/50/200 resolve without a refusal; the resolved value reaches the MISSIONDEF consumer). `refused-settings.csv` had no such row before this task and still has none — the refusal lived only in `process.rs`, and the only retained limit is the C#/native one. |
| 6. Ledger + glossary | done | `docs/plans/rust-server/ledger/changes.csv`: 2 rows appended (`PENDING`, 7th field `RS-F10` on both, the substance row and the classifier's non-watched audit row); validated with Python `csv`: every row 11 fields, `grep -c $'\r'` = 0. Glossary: one additive bullet ("Rust loss engine capacity and the death host (RS-F10)") naming the files, native/C# citations and this report. |

## 1. What changed

### `src/Allegiance.Server.Rust/src/rules/loss.rs`

- **Mission-sized storage.** `LossConfig`/`Loss` carry `Slots<T>`/`Vec` for sides, peers, ships, stations, the sector
  list, the hull catalog, the per-sector model lists, the per-ship loot counters and the per-step packet pool; every
  vector is sized (and pre-reserved) from the written mission counts at `Loss::new`. `Slots<T>` grows on the adapters'
  mission-order writes (`cfg.ships[cfg.ship_count]`), so `server/live/docking.rs` (out of this lane's edit set) keeps
  compiling and behaving unchanged. Iteration order is untouched everywhere (sector order × model order in
  `deactivate_side`, side order, `_peerShips` order in the mission/sector audiences, message order, RNG draw order).
- **Per-ship parts**: `ShipFact.parts`/`ShipState.parts` are `Vec<(i16,i16)>` (no H12 cap; the wire's `nParts` byte is
  the only limit). The damage track keeps `[; MAX_TRACK]` because 8 is native (`c_iDamageSlotCount`, `Igc/igc.h:4928`).
- **No capacity failures.** The `assert!`/`expect!` on the game-reachable paths (`hull`, packet fit, chat frame,
  eject encode, RNG bound, side slot) became `LossError { what, detail }`; `Loss::fail` logs it (`eprintln!("[H51 loss]
  …")`) and the operation returns without aborting the tick. The message pool grows mid-match (native does too).
- **No per-tick heap.** Audience fan-outs read the peer table directly instead of collecting (same order), the
  deactivate/vacate ship-list snapshots use a pre-reserved, stack-disciplined scratch pool, and the three chat lines
  build into a stack buffer (the old `format!`/`String` allocations are gone).

### `src/Allegiance.Server.Rust/src/server/live/death.rs`

- `Host` is `Clone` with `failures: Vec<String>` and the test-only `fail_next_death(bool)` seam; `Host::kill` returns
  `Result<(), loss::LossError>`.
- `host_death` runs `apply_death(host, victim)` (single exit; the host value is returned on every path) inside
  `catch_unwind` with the pre-death host as the recovery copy. Every failure/panic is logged loudly and the host is put
  back, so later deaths emit their KILL_SHIP/eject as the C# server does. A failed death's own packets are dropped.
- The capacity `assert!`s (>24 ships, >8 peers, >12 parts, the referenced-retired-source bound) and the
  `unwrap`/`expect`s of the death path are gone (named `LossError`s instead), and the eject sites' `assert!`s became
  named failures.

### `src/Allegiance.Server.Rust/src/server/process.rs` (startup gate lines only)

The old `MAX_PEERS/MAX_SHIPS/MAX_HULLS/MAX_STATIONS` refusal is replaced by `max_players_per_team > 200`, citing
`MissionParamsMsg.cs:548-549` and `Igc/igc.h:1212,1452-1456`.

## 2. Scale fixtures (all through the unchanged production C#)

`tools/rs-loss-oracle/corpus.py` + `driver.rs` + `Program.cs` gained a per-ship `sector` field and an `RS_H51_MAP`
boot map, so a tape can spread ships across a map's sectors:

- **scale50** — 2 sides × 50 players (100 peers) + NPC miner/builder + an ejecting kill, a pod's true death, NPC deaths
  and a station kill whose docked pilots vacate (>24 live ships, 8 peers, the station/dock paths).
- **scale100** — 2 sides × 100 players (200 peers, 203 ships): eject, pod death, NPC death.
- **bigmap** — `m2xWE.igc`: **26 sectors** (frozen in `tools/rs-loss-oracle/facts-bigmap.json`), 4 restart stations and a
  two-station elimination whose side-1 ships sit in six different sectors — the sector-order × model-order walk is
  directly observable (and is what the new storage mutant breaks).
- **parts** — an NPC with **20 mounted parts** + ammo + fuel (22 loot rolls; the core allows up to the wire's 255).

## 3. Evidence

- `tools/rs-loss-oracle/check.py --write` then `--negative-controls`: 7/7 canonical traces byte-identical, 3/3 compiled
  mutants caught, manifest refreshed (owned sources + the four new goldens); the three frozen goldens' SHA-256 are
  unchanged (`sha256sum -c` OK; `git diff --stat goldens/` = `manifest.json` only).
- `cargo fmt --all --check` clean; `cargo clippy --workspace --all-targets --locked -- -D warnings` and the same with
  `--all-features` clean; `cargo test --workspace --locked --no-fail-fast` ×3 with `TMPDIR=/tmp` (counts in the gate
  table below).
- Allocation/time receipt: `RS_LOSS_BENCH=1` lines above; the golden traces are byte-identical with or without the
  counter. Final strict run after the last harness tidy-up: same 7 rows above.
- Manifest repins outside `tools/rs-loss-oracle/`: `tools/rs-process-oracle/manifest.json` (recomputed `owned()`;
  exactly two changed pins: `server/live/death.rs`, `server/process.rs`; its goldens untouched) and the config oracle's
  `manifest.v1.json` + fixtures `SHA256SUMS` (regenerated by its own `--write` for the new `supported.json` citation).

## 4. Gate table

| Gate | Command | Result |
|---|---|---|
| fmt | `cargo fmt --all --check` | clean (after `cargo fmt --all`; only this lane's files changed) |
| clippy | `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean ("Finished dev profile") |
| clippy all-features | `… --all-features -- -D warnings` | clean ("Finished dev profile") |
| tests ×3 | `cargo test --workspace --locked --no-fail-fast`, `TMPDIR=/tmp` | 3 runs, every target `ok`: run 1, run 2, run 3 all green; representative totals **121 targets / 897 passed / 0 failed / 2 ignored** (the 2 ignored are the pre-existing artwork-gated cases) |
| loss oracle strict | `python3 tools/rs-loss-oracle/check.py` | `loss oracle: all C#/Rust canonical bytes and owned source/golden hashes match` — 7/7 rows printed (smoke/scripted/live/scale50/scale100/bigmap/parts) |
| loss oracle negative controls | `… --negative-controls` | 3/3 compiled mutants caught: `kill-credit-to-ejected-pod` (step 3, score.kills), `lives-decrement-skipped` (step 4, side.deaths), `sector-order-reversed` (step 5, packet[conn 700]) |
| config oracle | `python3 tools/rs-oracle/config/check.py` (after `--write`) | `config oracle: 109 fixtures, schema, manifest and SHA-256 receipts match` (strict re-run) |
| process oracle | `python3 tools/rs-process-oracle/check.py` | **pass**: `PROCESS_ORACLE_PASS configured=12 … session-flight=TCP+WS/130s session-world=16 economy=40 production=20 automation=12 side-change=14 continuation=9 commands=17 travel=4 pickup=13 periodic-world=9 normal-game=TCP+WS+UDP/150s` (+ `PROCESS_NORMAL_GAME_PASS duration=150 … critical-bytes=exact`). Its owned-source manifest had to be repinned (`--write`-equivalent: recomputed `owned()`), and it changed **exactly two pins** — `server/live/death.rs` and `server/process.rs`; its goldens are untouched (`git status tools/rs-process-oracle/goldens/` = empty). |
| tool build | `tools/build-tools.sh` | 215/219 built; 4 pre-existing NU1903 failures (see Unfinished) |
| glossary links | `python3 tools/check-glossary-links.py` | `GLOSSARY.md link check OK (1963 distinct paths checked)` |

## 5. Found, deferred (out of this lane's edit set)

**Eject-direction 1-ULP trig edge.** With a loot roll before the eject, the EJECT packet's direction can differ from the
C# server by one f32 ULP in one component (observed: victim `10050`, `forward.x 0xbf7f24ca` vs `0xbf7f24c9`,
`velocity.x 0x42c754be` vs `0x42c754bd`; a second tape showed the same in `y`). The RNG streams are bit-identical
(`NetRandom` draw 0..7 of seed 12052026 match `System.Random` bit-for-bit), so this is the `.NET` `MathF.Sin`/`MathF.Cos`
(CORE-MATH implementation) vs Rust `f32::sin`/`f32::cos` rounding edge in `src/Allegiance.Server.Rust/src/sim/dock.rs:995-1007`
(and the same shape in `rules/loss.rs::server_random_direction`), not the storage work: a part-less eject at the tape's
first draw position is byte-identical (the frozen RS-H51 tapes' ejects are exactly that). The scale fixtures therefore
put their EJECT at the tape-proven draw positions; the edge itself belongs to an H43/H51 trig follow-up (a `sincosf`
ported to the CORE-MATH contract), and `sim/dock.rs` is outside this lane's edit set.

## 6. Unfinished

- The 200-peer tape has no "before" counterpart: the base engine cannot assemble it at all (fixed arrays + the startup
  refusal), which is the premise of this task.
- The process oracle's manifest repin is the only manifest outside `tools/rs-loss-oracle/` that this task touched; the
  config oracle's `manifest.v1.json`/`SHA256SUMS` were regenerated by its own `--write` (the `supported.json` citation
  changed), and the frozen RS-H01 config digests are otherwise untouched.
- `tools/build-tools.sh` builds 215 of 219 `tools/*/*.csproj` projects: the `p1065/p1066/p1067/p1069` proof tools fail
  on a pre-existing NuGet audit error (`NU1903 Microsoft.Extensions.Validation 10.0.10`, in the client browser project they
  reference) — no path this task touched is involved.
