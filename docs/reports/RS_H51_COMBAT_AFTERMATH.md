# RS-H51 — Combat aftermath (losses, ejection, rescue, captures, scoring)

Session 51 of 82. Base `ba9ffc9b`. Lane: lane-mac. Started **2026-12-09 06:51:57 -05**
(report created first, kept current). All clocks are actual `date` reads from this session.
No commits, pushes or stash; changes left in the working tree.

## Brief items

| # | Item | Status | Evidence |
|---|------|--------|----------|
| 1 | Combat aftermath (`rules/loss*`) | done | `src/Allegiance.Server.Rust/src/rules/loss.rs` (2,417 lines, declared with one `pub mod loss;` in `src/rules.rs`); `cargo clippy --lib` 0 warnings, `cargo test --lib` 49 pass incl. `rules::loss::tests::zero_allocation_steady_state` |
| 2 | Differential (`tools/rs-loss-oracle/`) | done | `check.py` strict C#/Rust byte comparison, owns the .NET lock; smoke (1 step) + scripted (15 steps) + live (1,214 steps) all byte-identical; manifest pins only owned sources/goldens |
| 3 | Live-sourced run | done | `corpus.live()` replays the public RS-H36 `v1/combat.json` 1,200-tick timeline as the mission clock (every tick a compared step) with the aftermath events interleaved; sha `c1343b7b…` |
| 4 | Negative controls | done | `mutants.py` compiles 2 real mutants in disposable crates; both caught + named: `kill-credit-to-ejected-pod` (step 3 `score[conn 700].kills`), `lives-decrement-skipped` (step 4 `side[1].deaths`) |
| 5 | Performance note | done | see "Performance note" below — Rust module hot path **0 allocations** (measured), end-to-end step loop Rust ~0.64 ms vs C# ~157 ms (76 steps) |
| 6 | C# goldens | done | `Allegiance.Core.Tests`, each 3× alone under the tiers lock, artwork set: P928AllocationTests 2/2 (both Live cases), ShipKinematicsGoldenTests 4/4, P746KillCreditOnEjectionTests 12/12, P1087RescueTests 6/6 — all `Passed!` |
| 7 | Ledger and glossary | done | `changes.csv` +4 rows (classifier audit row + module/tooling/ledger-hygiene), all `task_owner=RS-H51`, `commit=PENDING`, validated 11 fields via Python `csv`; glossary bullet (link check OK, 1764 paths); `docs/parity/rs-h51-loss.csv` (10 rows, LF only, RS-H43 lane-file pattern) |

Item clocks (start → end, from `date`):

- Item 1 (rules module): 2026-12-09 06:51 → 09:21
- Item 2 (differential oracle): 2026-12-09 06:51 → 09:21
- Item 3 (live-sourced run): 2026-12-09 06:51 → 09:21
- Item 4 (negative controls): 2026-12-09 09:15 → 09:21
- Item 5 (performance note): 2026-12-09 09:24 → 09:35
- Item 6 (C# goldens): 2026-12-09 09:23 → 09:24
- Item 7 (ledger + glossary): 2026-12-09 09:35 → 09:44

## Performance note (item 5 — report only)

Workload: a 76-step aftermath tape (`.scratch/rs-h51/perf.json`) — 70 lethal `receive_damage`
steps across the 7-ship world in repeated waves (deaths, ejects, respawns, kill/assist credit,
5-peer alert fan-out) plus one station capture, two station kills and a side departure. Both
drivers built Release (`opt-level=3`, `lto=thin`, `codegen-units=1`). Measurement is env-gated
(`RS_LOSS_BENCH=1`) and wraps only the step loop (world build excluded); the golden trace is
untouched. Median of 5 runs each.

| | Rust (`rules::loss`) | C# (production handlers via the oracle driver) |
|---|---|---|
| Step loop, 76 steps | **~0.64 ms** | **~157 ms** |
| Allocations, step loop | 4,109 / 32.9 KB — **all oracle-harness trace serialization** | ~7.1 MB |
| Module hot path alone | **0 allocations** (700 `receive_damage` calls: 0 count / 0 bytes, 0.34 ms) | n/a (allocates per message) |

Reading the numbers honestly:

- **The structural signal is allocation, and it is decisive.** The Rust loss module's
  kill/eject/respawn/credit hot path allocates **nothing** — measured directly under a counting
  global allocator (700 lethal-hit calls → `alloc_count=0`): state and the outbound message ring
  are fixed-size arrays (`MAX_SHIPS`/`MAX_MESSAGES`), encoded in place. C# allocates per message
  (wire packets, strings, the reflection box) — ~7.1 MB for the same 76 steps.
- **The 4,109 Rust allocations are the harness, not the module.** They are the oracle's own trace
  serialization (`f32_hex`'s `format!` and the per-step result `to_string`), which scales with the
  trace, not with deaths. The module-only bench (same world, handlers driven directly, no trace)
  is the 0-allocation row. The only allocation inside the module is the rare side-elimination chat
  (`"<Side> is no more."`, one `format!`+`into_owned` per side elimination) — which C# also
  allocates.
- **The end-to-end timing ratio (~245×) overstates the production gap.** Each fresh C# process
  pays one-time JIT for the handler methods plus reflection to private members plus a dynamically
  growing trace buffer; the Rust binary is AOT with a pre-reserved trace buffer. In a production
  server C#'s JIT is amortised over hours, so its steady-state per-kill cost is far below the
  2 ms/step shown here. Both numbers nonetheless agree the port is orders of magnitude lighter.

## Divergences found and fixed (differential, items 1–3)

Each was a real C#/Rust byte difference, resolved by reading the native/C# source of record
(`FedSrv.CPP`, `Server.Combat.cs`, `Server.Docking.cs`, `Server.Lobby.cs`, `Ship.cs`):

1. `BlastDamage.Mask` is `0x1f` (not `0x0f`); a damage type whose shield column is 0 takes no
   damage at all — station damage must use type 0.
2. Eject direction draws from the server `_rand` `RandomDirection` (two `NextDouble`), not the
   ship mission-RNG direction.
3. The death blast (EXPLOSION_EVENT 207) is sent **before** SHIP_DELETE(20).
4. Station explosion position uses `station.Center` including negative zeros.
5. Side-elimination chat uses ChatData defaults (SidSender −1, VoiceOver −1), distinct from
   `SendMissionChat` (OidRecipient −1, CommandID −1, OtTarget −1).
6. `RemoveStation` must run on the station's **own** sector.
7. `DeactivateSide` snapshot order is sector order × sector-model order (no dead-ship filter; the
   C# walk re-processes a dead ship still listed in a sector).
8. Docked/respawn/vacate move children (`MoveShipToSector` recursion); ghost relocation sets the
   Station only (no sector move); finalize zeroes the fraction and clears the sector but keeps the
   dock latch.
9. A mission-less station (the `AttachStation` injection leaves `Station.Mission` null) credits no
   side base-kill (P752 reads `station.Mission?.Sides…`).
10. The `DeactivateSide` player/NPC branch keys on `PilotType < PilotTypePlayer` (every taped ship
    is a defaulted `PilotTypePlayer`), and a parented player finalizes silently instead of
    force-killing.

## Scope notes

- **Item-2 case coverage.** The committed tapes exercise: simultaneous last-base loss of two sides
  on one tick (scripted step 14 `bothdestroy`); ejected-pilot kill credit P746 (step 3); child/turret
  death (the boarded child 10101 — the no-loot root-ship guard, FedSrv.CPP:11644); pod rescue by
  ship (step 6) and by station (step 8); lives/deaths bookkeeping (the `lives` and `deathset`
  steps) with the lives decrement itself pinned by the `lives-decrement-skipped` negative control;
  station capture with docked ships (the ghost-pod relocation + live-pod undock); station
  destruction; and a mid-match side departure (the live tape's `depart` step). One nuance, stated
  plainly: the P799 ghost *elimination* branch (`is_ghost(o) && !side_has_non_ghost_players` →
  `deactivate_side`, FedSrv.CPP:12068-12072) is implemented as a faithful port and the ghost test
  is read on the kill/respawn path (the `deathset` steps put peers over the lives line), but the
  ghost-*true* elimination is not independently hit by a committed tape — reaching it would need a
  side whose every player is over the lives line at an in-flight death, which the verified tapes do
  not stage. It is covered by the port's fidelity to the cited native lines, not by a dedicated
  golden row.

- Victory, ties and rotation are RS-H52; the engine exposes the last-base / side-out facts but does
  not implement game-over. Event fan-out bytes beyond the ordered alerts are RS-H63.
- The live tape replays the recording's tick cadence as the mission clock with the aftermath events
  interleaved; the surrounding sim is **not** ticked (the aftermath slice is event-driven), so the
  tick steps are pure clock steps. This is stated so the live run is not read as a full-sim proof.
- The oracle manifest pins only this lane's own files (`tools/rs-loss-oracle/*`,
  `src/Allegiance.Server.Rust/src/rules/loss.rs`) and its goldens — never a shared file.

## Verification (all actual run output, clocks from `date`)

Rust gate (`src/Allegiance.Server.Rust`, run 2026-12-09 ~09:45–10:10):

- `cargo fmt --check` → exit 0.
- `cargo clippy --workspace --all-targets --locked -- -D warnings` → exit 0 (the two default-on
  lints `manual_flatten`/`needless_range_loop` in the oracle example were fixed; they are proof
  tooling, not the rules module).
- `cargo test --workspace --locked` (`TMPDIR=/tmp`) → 4 consecutive clean runs; 92 test binaries,
  535 passed, **0 failures** (the in-module `rules::loss::tests::zero_allocation_steady_state`
  is among them).
- `cargo deny --locked check` → `advisories ok, bans ok, licenses ok, sources ok`.
- `#![forbid(unsafe_code)]` still the first line of `src/lib.rs` (the counting allocator used by the
  item-5 receipt lives only in the oracle **example** binary, never the production lib).

Build + tooling:

- `dotnet build AllegianceCore.slnx -c Release -p:NuGetAudit=false` → **0 Warning(s), 0 Error(s)**
  (66 s). `-p:NuGetAudit=false` used as the brief permits.
- `tools/build-tools.sh` → `all 204 tool projects built`, exit 0 (701 s).

Oracle sweep (each owns the .NET lock; none wrapped in `flock`):

- **rs-loss-oracle** (mine): `--write` then strict — smoke (1 step), scripted (15), live (1,214)
  byte-identical; `--negative-controls` re-run after the perf edits caught both compiled mutants
  (`kill-credit-to-ejected-pod` @ step 3 `score[conn 700].kills`; `lives-decrement-skipped` @ step 4
  `side[1].deaths`). Goldens committed under `tools/rs-loss-oracle/goldens/` (≤ 76 KB total).
- **rs-production-oracle** `--negative-controls` → clean (both mutants caught).
- **rs-fire-oracle** → clean (pristine Core control equal).
- **rs-dock-oracle** `--negative-controls --core /srv/corpus/Artwork/PCore001.igc` → clean (both
  mutants caught, pristine Core control equal; 184 s).
- **rs-treasure-oracle** → clean.
- **rs-economy-oracle** → clean (see pin refresh below).
- **rs-flight-oracle** → clean.

Shared-file pin refresh (stated per the brief): the production and economy oracles pin
`src/Allegiance.Server.Rust/src/rules.rs`, which RS-H51 necessarily touches (the one-line
`pub mod loss;` declaration). Their goldens were unchanged (the loss module is inert to them), so
exactly that one stale pin was refreshed in each manifest — `tools/rs-production-oracle/goldens/
manifest.json` and `tests/Allegiance.Server.Rust.Tests/fixtures/economy/manifest.json` — from
`e7cc3628…` to `f2766c6e…`. No other line of either oracle was touched.

Docs/ledger gates:

- `python3 scripts/parity-scorecard.py` → registered matrices **100.00% (16/16, 7/7)**; the new
  `docs/parity/rs-h51-loss.csv` validates explicitly (10 rows, 9 columns, LF-only, test-only /
  implemented).
- `python3 tools/check-glossary-links.py` → `OK (1764 distinct paths checked)`.
- `changes.csv` validated with Python `csv`: 531 rows, every row 11 fields, the four RS-H51 rows
  carry `task_owner=RS-H51` and `commit=PENDING`.

Public-repo hygiene: no secrets, personal emails, absolute home paths or private IPs in any
committed file (scan clean); evidence ≪ 2 MB; no commits/pushes/stash — all changes left in the
working tree (`git status`: 6 modified, 5 new paths).
