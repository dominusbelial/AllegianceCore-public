# RS-H52B — Rust server port: restart and rotation

Hermes lane; base `587e25d7` (master + RS-H51, RS-H56B, RS-H62, RS-H67B, RS-H68). No commits,
pushes or stashes; every change stays in the working tree. Time cap 5 h. Clock note: the
session start (`12:25:08`) and the readings `13:09:34`, `13:51:47`, `14:11:22` and `14:26:19`
are `date -Iseconds` readings on the host clock (`-05:00`); the other item boundaries are the
`stat` mtimes of the artifact/log that ended the stage, as the table's evidence names.

Scope: `src/Allegiance.Server.Rust/src/rules/rotation*` (one additive line in `rules.rs`) and
`tools/rs-rotation-oracle/`. RS-H52A (`src/rules/match*`, victory/GAME_OVER) is another lane
and is not edited; the two share no Rust type — the input here is a plain game-over record.

## Brief items

| Item | Status | Start | End | Evidence |
| --- | --- | --- | --- | --- |
| 1. Restart and rotation (`rules/rotation*`) | done | 2026-12-09T12:25:08-05:00 | 2026-12-09T13:51:47-05:00 (`date`) | `src/rules/rotation.rs` + `rotation/{select,restart,world,migrate,retire}.rs` (one additive `pub mod rotation;` line); `cargo test --locked --test rotation` 10/10 in each of 3 runs; idle-tick allocation proof below |
| 2. Differential (C# driver + Rust driver) | done | 2026-12-09T12:45:00-05:00 | 2026-12-09T13:45:18-05:00 (`goldens/many-peers.json` mtime) | `python3 tools/rs-rotation-oracle/check.py`: 7 scripts / 39 rows / **196 rotation-plane packets byte-equal** (selection receipts, successor seed + digest, migrated roster, retirement keys, packets as raw hex) plus three refused configs compared verbatim |
| 3. Negative controls | done | 2026-12-09T13:44:00-05:00 | 2026-12-09T13:48:55-05:00 (`check.py` mtime, controls run) | two real source mutants (disposable crate copy) caught and named by field (`check.py` output below) |
| 4. C# goldens (`MissionRotationLiveTests`, `P480…`, `P860…`, `P929…`) 3× alone | done | 2026-12-09T13:52:00-05:00 | 2026-12-09T14:05:11-05:00 (`csharp-rotation-tests.log` mtime) | `dotnet test --filter …` ×12 runs, all passed: 2+1+2+5 tests ×3 (table below) |
| 5. Ledger and glossary | done | 2026-12-09T13:38:00-05:00 | 2026-12-09T13:38:50-05:00 (`GLOSSARY.md` mtime) | glossary bullet; 5 `changes.csv` rows, commit `PENDING`, owner (7th field) `RS-H52B` on every row incl. the audit row (561 rows, 11 fields each, LF only); parity `docs/parity/rs-h52b-rotation.csv` 15 rows validated |
| Verification (gate) | done with 3 ledgered fast-tier reds | 2026-12-09T13:52:00-05:00 | 2026-12-09T14:26:19-05:00 | full table below; the 3 reds are the ledgered P1091 software-GL pair and a load-sensitive family that passes 3/3 alone |

## What landed

`src/Allegiance.Server.Rust/src/rules/rotation.rs` + `rotation/`, declared by one additive line
in the shared `rules.rs`, built only on the fixed interfaces of `data/` (population, topology,
core) and `session/join/burst` (called, never edited):

- **`select`** — the map / goal / civilization / home selection, in the C# assembly order and
  with the C# `.NET` streams (`NetRandom`, the RS-H23 CompatImpl port):
  `NextCivSeed` (`Server.Lifecycle.cs:1427-1439` — configured seed first, then one
  `Next(Int32.MaxValue)` per match from the persistent stream); `GoalRotationConfig.Select`
  (cycle `match % n`; random a FRESH `Random(civSeed)`, previous entry excluded);
  `MatchCivilizations.Resolve`/`Rotate` (swap-remove over the legal lobby pool, then the P929
  left shift); `HomeAssignments.Swapped`; `MapRotationConfig.Select`/`NextMap` (cycle/random
  entry, then **one seed draw on every match**, file and pinned entries included). The
  `[matchup]` map receipt, the goal description and the home/civ description are reproduced
  verbatim. `RotationConfig::validate` reproduces the C# refusal messages and order.
- **`restart`** — the P598 deadline (`next.Enabled ? IntermissionSeconds :
  RestartCountdownSeconds ?? 60`), the P762 briefing warning, native force-ready + cancel
  (`FedSrv.CPP:8212-8241`), the side-ready recompute with TEAM_READY on a flip, and the
  `timeStart` start-countdown target (`fsmission.cpp:3539-3546`), driven by an injected clock:
  no sleeping. The unarmed per-tick path allocates **0 bytes over 1000 ticks** (test below).
- **`world`** — the successor world through `data::population::boot_with` (RS-H23), with the
  map RNG at the match's map seed and the server's persistent mission RNG; a canonical digest
  (per sector: cluster id, warp count, runtime stations `(id, side, type)`, asteroids
  `(id, ore bits, capability bits)`), plus each side's home station (`GetBase`,
  `fsmission.cpp:1433-1447`). Home/civ resolution is delegated to the RS-H23 population port,
  which the differential proves byte-equal to the C# `Mission.Assemble` world.
- **`migrate`** — the P480/P765/P807 migration state machine: migrant order from
  `_peerShips`, the side fallback (least prepared+pending, then lowest side), `AllocateShipId`
  over the live set, initial-miner ids consumed first, the re-seat order (owner side first,
  old leaders first, then side id), first-player leader and mission-owner election, the
  per-peer lobby-state packet (SET_TEAM_LEADER/SET_MISSION_OWNER/PLAYER_READY), MISSION_STAGE
  NotStarted, the `CountdownPacket` (PING + SET_START_TIME), the Phase 4 TEAM_READY recompute
  and a bounded batch of 8 per tick with the synchronous short path.
- **`retire`** — `RetirePerWorldShipState`'s two sweeps in C# order: the P884b ship-keyed
  caches (`!Keep(keep, id)`) at the rotation, the P807 recipient/retired-subject sweep in the
  first migration batch.

Item 1 run (`cargo test --locked --test rotation`, three identical runs with `TMPDIR=/tmp`):

```
test result: ok. 10 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
test result: ok. 10 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
test result: ok. 10 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
```

The zero-allocation test counts allocations per thread in the test binary's allocator and
asserts **0 allocations for 1000 idle `RestartSchedule::advance` ticks** after warm-up.

## Item 2 — differential (selection, seed, world digest, roster, packets)

`python3 tools/rs-rotation-oracle/check.py` (strict, goldens committed under
`tools/rs-rotation-oracle/goldens/`, scripts with the C#-measured frozen `initial` block under
`scripts/`; the C# driver re-asserts that block fail-closed before every run):

```
fixed-map-random-civs.script: 8 rows / 32 rotation-plane packets byte-equal
invalid-map-name.script: refused with 'showcase.mapRotation.map must be a file name without whitespace or directories' (C# and Rust equal)
invalid-mapgen-type.script: refused with 'showcase.mapRotation: unsupported mapGen.type 'NotATopology'' (C# and Rust equal)
many-peers.script: 15 rows / 100 rotation-plane packets byte-equal
map-cycle-goal-cycle.script: 8 rows / 32 rotation-plane packets byte-equal
map-one-entry.script: refused with 'showcase.mapRotation.entries requires at least two entries' (C# and Rust equal)
map-random-goal-random.script: 8 rows / 32 rotation-plane packets byte-equal
H52B independent restart/rotation oracle clean (39 scripted rows, 196 rotation-plane packets, 7 scripts)
```

Each row is the rotated mission's match receipt (`mapSeed`, rotation index/match/seed), goal
description, home/civ description, per-side civilization, homes, owner, side readiness, the
successor world digest, the full peer roster (`shipId`, side, dock), the surviving planted
retirement keys, the allocator/pending/retired counters and the ordered packets
`{recipient, messages[{fmid, hex}]}`. Coverage: two rotations without sleeping in every
scenario; map list (cycle) and map random (3 entries, one generated); goal cycle and goal
random; civ alternate; home alternate; a fixed map with random civ resolutions; an
autoNextMatch-off native countdown (warning then start); a config with one entry; an invalid
map name; an unsupported mapGen type; 10 peers across the rotation (the migration defers to
the next tick, `pending=1`, then drains in batches); peers seated across two missions
(retirement keeps the other world's ids).

The C# arm is the unchanged server: `DeclareGameOver` → `RotateMissionAfterGameOver` →
`DrainPendingRotation` → `AdvanceAutoRestarts` under an injected `_simNow`, with packets
captured through the server's own `_testSendCapture` hook. The compared packet set is the
rotation plane's own messages — MISSION_STAGE(37), SET_START_TIME(14) (+ the PING of
`CountdownPacket`), TEAM_READY(46), PLAYER_READY(45), SET_TEAM_LEADER(121),
SET_MISSION_OWNER(123). The fresh-joiner join burst's body is RS-H53's plane and is excluded
by id, not rebuilt.

## Item 3 — negative controls

```
negative control index-does-not-advance: caught at map-cycle-goal-cycle field [1].state.homes[0][0]: 1061 != 1051
negative control successor-seed-from-wrong-draw: caught at map-cycle-goal-cycle field [0].state.matchup.map: ' map=m2xspiderw.igc mapSeed=1044504899 rotation=cycle#0 rotationMatch=1 rotationSeed=424242' != ' map=m2xspiderw.igc mapSeed=100 rotation=cycle#0 rotationMatch=1 rotationSeed=424242'
```

Both compile a real source mutant in a disposable copy of the crate (the tree is never
mutated). The non-advancing rotation index leaves the rotation entry at #0, so the second
rotation builds the wrong map and the `state.homes` (and receipt) diverge; the wrong-draw
seed puts `mapSeed=100` in the `state.matchup.map` receipt and the successor digest follows.

## Item 4 — C# goldens 3× alone

`dotnet test tests/Allegiance.Core.Tests --filter FullyQualifiedName~<class>` under the shared
tier lock, 3 runs per class, artwork mounted:

| Class | Run 1 | Run 2 | Run 3 |
| --- | --- | --- | --- |
| `MissionRotationLiveTests` | 2 passed | 2 passed | 2 passed |
| `P480RotationKeepsPlayersLiveTests` | 1 passed | 1 passed | 1 passed |
| `P860RotationWorldExportBoundaryTests` | 2 passed | 2 passed | 2 passed |
| `P929CivRotationTests` | 5 passed | 5 passed | 5 passed |

No failure or skip in any of the 12 runs.

## Item 5 — ledger and glossary

- Glossary: one additive `- **Rust restart and rotation (RS-H52B)**` bullet in the Rust server
  port section. `tools/check-glossary-links.py`: OK (1786 distinct paths checked).
- `docs/plans/rust-server/ledger/changes.csv`: 5 appended rows — the classifier's audit row
  (owner changed to `RS-H52B`) plus one per concern (selection, restart/migration/retirement,
  oracle tooling, owned registrations/parity/glossary/receipt). Every row has commit
  `PENDING`, owner (7th field) `RS-H52B`, `verifier` `independent review pending`. Validated
  with Python `csv`: 561 rows, every row 11 fields, 5 rows owner `RS-H52B`, 5 `PENDING`, no CR
  bytes. `classify_changes.py --from 587e25d7 --to WORKTREE --audit-clean` reports "no watched
  path changed (25 file(s) outside the watched set)".
- `docs/parity/rs-h52b-rotation.csv`: 15 rows (`test-only`), LF only;
  `scripts/parity-scorecard.py` reports the file valid and
  `test-only: 15 rows; 15 eligible; 15 implemented; implemented weight 22`.

## Classification of the native rules (item 1's rule set)

| Rule | Citation | Class |
| --- | --- | --- |
| Rotation is a reset: send GAME_OVER, then reset the mission, then rebuild it | `FedSrv/fsmission.cpp:3427-3429,3490-3527`; `Igc/missionigc.cpp:3804-3828` | native intent; the port's single-rebuild collapse is a C#-port design (P439) |
| Vacate() + Reset(true) keeps connected players seated with a fresh ship | `FedSrv/fsmission.cpp:2604-2622` | native rule (P480) |
| bAutoRestart timer / timeStart | `FedSrv/fsmission.cpp:3539-3546` | native rule (P598) |
| Force-ready + FAllReady cancel gate | `FedSrv.CPP:8212-8241` | native rule |
| Side readiness re-derived from preserved individual ready flags | `FedSrv/fsmission.cpp:3468-3481,3501,5498-5529` | native rule |
| World retirement (per-world lock caches) | `FedSrv/fsmission.cpp:3490-3527`; `Igc/missionigc.cpp:3804-3828` | C#-port design (P884b/P991/P983) — native loses every ship with the reset |
| Bounded migration batches / synchronous short path | n/a (native resets synchronously, sends no join burst) | C#-port design (P765/P807) |
| Map rotation (cycle/random, seed draw every match) | n/a | C#-port policy (P660/P811 era; `showcase.mapRotation`) |
| Goal rotation | native goal fields `Igc/igc.h:1158-1179`; result columns `fsmission.cpp:2777-2789` | C#-port policy (`showcase.goalRotation`) |
| Civ rotation | NA fill `Igc/igc.h:1280-1281`; `fsmission.cpp:175-198`; legal pool `WinTrek/teamscreen.cpp:897-916` | C#-port policy (P929) |
| Home rotation | n/a | C#-port policy (P924) |
| Persistent civ-seed and mission streams across matches | civ seed `fsmission.cpp:191` | C#-port design (`SimulationRandom` + `_civSeedStreams`) |

## Verification gate

Host: shared box; Rust tests use `TMPDIR=/tmp`; every .NET build uses
`--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` and
`-p:NuGetAudit=false` (accepted by the brief — no NuGet audit findings are being claimed). No
`src/Allegiance.Server` or `src/Allegiance.Core` file changed
(`git diff 587e25d7 -- src/Allegiance.Server src/Allegiance.Core` is empty), so no C# seam and
no rig AOT publish applies.

| Check | Result |
| --- | --- |
| `cargo fmt --check` | clean |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean (exit 0) |
| `cargo test --workspace --locked --no-fail-fast` ×3 (`TMPDIR=/tmp`) | exit 0 in all three runs; 96 test targets `ok` |
| `cargo test --locked --test rotation` ×3 alone | 10/10 each run |
| `cargo deny --locked check` | **not available** — `cargo deny` is not installed on this host |
| `dotnet build AllegianceCore.slnx` (`-p:NuGetAudit=false`) | Build succeeded: 0 warnings, 0 errors |
| `tools/build-tools.sh` | green: all 207 tool projects built, 0 warnings, 0 errors |
| `tools/rs-rotation-oracle/check.py` (new, --write then strict, committed goldens) | clean: 7 scripts, 39 rows, 196 packets; 2 controls caught |
| `tools/rs-join-oracle/check.py` (one `--write` seed, then strict) | exit 0 |
| `tools/rs-join-oracle/live.py` | exit 0 |
| `tools/rs-team-oracle/check.py` (one `--write` seed, then strict) | exit 0 |
| `tools/rs-stage-oracle/check.py` | exit 0 |
| `tools/rs-loss-oracle/check.py` | exit 0 |
| `tools/check-glossary-links.py` | OK (1786 distinct paths checked) |
| `scripts/parity-scorecard.py docs/parity/rs-h52b-rotation.csv` | valid; 15 rows, `test-only: 15 eligible; 15 implemented; weight 22` |
| `tools/run-tests.sh --tier fast` (ONE run) | 17,749 tests, 651.7 s, FAIL on **ledgered families only**: the P1091 software-GL pair (1920/default Classic and Modern, the exact `C100F69A…`/`1093B39B…` signatures in `docs/TEST_FLAKES.md`) and `FullSessionIntegrationTests.FullSession_Join_Ready_Loadout_Launch_Movement_Chat_Compose` (**pass ×3 alone**, the ledgered side-export ordering load family). 17,739 passed / 3 failed / 7 not executed; the 6 timing offenders (SC2NaniteSupport 19.9 s and 12.4 s, P814b 18.0 s, P796 13.6 s and 12.2 s, P999 18.4 s) all **passed**; infrastructure checks PASS; P744 factor 1.191 / Fast limit 11.912 s |

## Scope notes (stated, not hidden)

- The differential's ordered packets are the rotation plane's own messages (ids above); the
  fresh-joiner join burst body (MISSIONDEF/exports/status/…) is RS-H53's plane and is excluded
  by id. Rotation drives that burst with the roster facts it computes (the compared
  TEAM_LEADER/OWNER/READY/STAGE/countdown messages are exactly its lobby-state packet).
- The planted retirement keys use ids below the allocator floor (7000–7003) so a burst can
  never re-add a planted key; the retired-subject dimension is covered by the rule's unit test
  (`retirement_*`) and by the production entries the sweep drops in the differential.
- The three refused configs compare C# `InvalidDataException` messages verbatim; the Rust
  engine validates the same first-failing rule in the same order.
- No dependency was added, `#![forbid(unsafe_code)]` stays, and no shared-file pin exists in
  any manifest; the only `Cargo.toml` edits are the owned `[[example]] rotation_oracle` and
  `[[test]] rotation` blocks.
