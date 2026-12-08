# RS-H53 — Rust server port: mission join and roster (create/join/export/seat, cookies, home assignment, join burst)

Hermes lane; base `410e5a0e` (master + RS-H33b crypto, RS-H34 logon). No commits, pushes or
stashes; every change is left in the working tree. Time cap 5 h.

Clock note (honest): the brief asks for the report to be created first; it was not. The previous
session wrote the code and oracle (2026-12-07T22:40Z–23:37Z) but ran out of context before creating
it, and this resumed session created the file at **2026-12-08T00:11Z**. Per-item boundaries below are
UTC mtimes of the artifact or log that ended each stage (host clock is `-05:00`), except the gate,
whose readings are the log mtimes quoted in its table. The previous session's `date` readings are
not recoverable; nothing below claims one.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Join (`session/join*`) | done | 2026-12-07T23:07Z | 2026-12-07T23:37Z | `src/session.rs` + `session/join.rs` + `join/{engine,burst,world}.rs` (one additive `pub mod join;` line); `tests/.../join.rs` 8/8, 3× alone; ordered burst and zero-allocation drain tick proven below |
| 2. Differential (C# vs Rust) | done | 2026-12-07T23:29Z | 2026-12-07T23:46Z | `python3 tools/rs-join-oracle/check.py`: 12 scripts / 86 rows / 5532 per-recipient packets byte-equal (recipient, message ids, bytes) plus seat/side/home state, against saved goldens |
| 3. Real session | done | 2026-12-07T23:29Z | 2026-12-07T23:46Z | `python3 tools/rs-join-oracle/live.py`: unchanged `TcpTransport` client logs on and joins against the Rust harness and the unchanged C# server; 376 frames / 20 ids byte-equal after the two named per-run clock fields |
| 4. Negative controls | done | 2026-12-07T23:46Z | 2026-12-07T23:46Z | two real source mutants (disposable crate copy) caught and named by step, recipient and field (`check.py` output below) |
| 5. Performance note | done | 2026-12-07T23:46Z | 2026-12-07T23:48Z | Rust release vs C# Debug bench at 1 and 100 seated players; steady-state drain 0 allocations / 1000 ticks (below) |
| 6. *(reserved)* | n/a | — | — | the brief reserves this item |
| 7. Ledger and glossary | done | 2026-12-08T00:05Z | 2026-12-08T00:40Z | glossary bullet; 8 `changes.csv` rows, commit `PENDING`, owner (7th field) `RS-H53` on every row incl. the audit row; 388 rows validated with Python `csv` (11 fields each, LF only); parity `docs/parity/rs-h53-join.csv` 19 rows validated by `scripts/parity-scorecard.py` |
| Verification (gate) | done with 2 pre-existing base reds | 2026-12-07T23:36Z | 2026-12-08T00:35Z | full table below; both reds reproduce on base `410e5a0e` without any RS-H53 file involved |

## What landed

`src/Allegiance.Server.Rust/src/session/join.rs`, declared by one additive line in the shared
`session.rs`, layered on the fixed RS-H34 admission plane (called, never modified):

- **`engine`** — `JoinSession`: `peer_joined` → `logon` → `position` → the pending side-select drain
  (`advance`) → `complete_side_selection` → `complete_join_and_launch`, plus `leave` and `snapshot`.
  Mission resolve by cookie with the NA (first joinable) fallback; the no-mission
  (`FedSrv/FedSrv.CPP:489-500`), paused/over (`:505-515`), password (`:648-661`) and private-game
  (`:581-594`) refusals; `CheckPositionRequest` in native order (`FedSrv/fsmission.cpp:4575-4650`):
  defections (`:4585-4590`), locked sides (`:4589-4591`), side gone (`:4593-4597`), server paused
  (`:4600`), banned, invitation, the `MaxImbalance` ceiling (`:4633-4650`), no base/side defeated
  (`:4628-4630`), team full (`:4635`), team balance (`:4642`). Explicit side or NA auto pick
  (`PickNewSide`, `:4454-4524`: fewest players, then lowest rank sum). Team-leader and mission-owner
  election (`:584-645`), home sector/station from the `sabmRestart` base (`:1433-1447`) with the
  station seat grid, `SaveAsOldPlayer`'s last side and scores across a leave (`:2624-2631`), and the
  P281/P368 pending side-select drain in **logon order** (C# port policy).
- **`burst`** — the byte-exact message encoders of the launch burst (`CompleteJoinAndLaunch`,
  `Server.Lobby.cs:4648-5481`, native order `FedSrv/fsmission.cpp:4108-4341`): TIMESCALE(991) →
  MISSIONDEF(38)+JOINED_MISSION(95) → side MISSIONDEF(38) → CHANGE_ALLIANCES(197) → own EXPORT(26) →
  PLAYERINFO(10) list + own side carrier → SET_MONEY(115) → CREATE_BUCKETS(191) + BUCKET_STATUS(65)
  per bucket → SET_BRIEFING_TEXT(9) + briefing projection → RANK_INFO(13) → TREASURE_SETS(89) →
  CLUSTERINFO(200) → sector/warp/asteroid/station EXPORT → SET_CLUSTER(7) with the rotated per-peer
  cookie → BUY_LOADOUT_ACK(5) → DOCKED(61) → leaders/owner → MISSION_STAGE(37) → SHIP_STATUS(90) →
  GAME_STATE(155) → ENTER_GAME(128). PLAYERINFO is `Server.Broadcast.cs:1919`'s layout; SET_CLUSTER
  carries the join's sim clock (`self.tick`) and SHIP_STATUS its state time — the two named per-run
  fields normalized in the real-session comparison.
- **`world`** — the pinned fixture (map payloads, catalogs, hulls, stations, NPCs, side buckets):
  pure data, no sockets, no clocks, no steady-state allocation.

The drain tick with an empty pending queue returns `Vec::new()` and allocates nothing (measured
below). No dependency was added; `#![forbid(unsafe_code)]` is untouched.

Scope note on "mission create": the client protocol has no inbound create request — missions reach
the game server from the lobby — so the create path's observable output is the mission definition
the server exports. `burst::mission_def` carries the 252-byte `MissionParams` block, the static-core
file name and the 17-byte password slot exactly as the C# server sends it, and the per-peer launch
cookie rotation is `Server.Lifecycle.cs:2293`'s counter. The differential compares that MISSIONDEF
(in the `empty-mission` and `single-join` scripts) plus the whole seat/export surface; mission
parameter editing and ownership transfers belong to RS-H54.

Item 1 run output (`cargo test --locked --test join`, three identical runs with `TMPDIR=/tmp`):

```
test result: ok. 8 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s
```

## Item 2 — differential (ordered per-recipient packets, byte for byte)

`python3 tools/rs-join-oracle/check.py` (strict, goldens saved from the C# arm):

```
empty-mission.script: 4 rows / 3 packets byte-equal
occupied-mission.script: 9 rows / 735 packets byte-equal
password-right.script: 5 rows / 367 packets byte-equal
password-wrong.script: 3 rows / 3 packets byte-equal
full-mission.script: 9 rows / 372 packets byte-equal
join-in-progress.script: 5 rows / 367 packets byte-equal
late-side-selection.script: 7 rows / 365 packets byte-equal
two-joins-one-tick.script: 8 rows / 736 packets byte-equal
leave-then-rejoin.script: 13 rows / 1108 packets byte-equal
leave-then-defect.script: 13 rows / 744 packets byte-equal
auto-side.script: 5 rows / 367 packets byte-equal
single-join.script: 5 rows / 365 packets byte-equal
negative control swapped-burst-pair: caught at single-join step {'step': 3, 'op': 'advance'} packet {'recipient': 11, 'fmid': 197} field [3].packets[2].messages[0].hex
negative control wrong-home-sector: caught at single-join step {'step': 3, 'op': 'advance'} packet None field [3].state.ships[0].sectorId
H53 independent mission join/roster oracle clean (86 scripted rows, 5532 per-recipient packets, 12 scripts)
```

Each row is the ordered list of packets `{recipient, messages[{fmid, hex}]}` plus the seat/side/home
state; both arms start from the same C# `probe` world dump. Cited cases from the brief: empty,
occupied, passworded (right/wrong), full, join-in-progress, late side selection, two joins racing in
one tick, leave-then-rejoin — all present. The C# arm is the unchanged server's
`TestProcessDatagram` for LOGONREQ/POSITIONREQ/LOGOFF and its production `AdvanceSideSelection`
drain, with outbound bytes captured through the server's own send hook.

## Item 3 — real session (unchanged client)

`python3 tools/rs-join-oracle/live.py`:

```
join-sync streams byte-equal: 376 frames, 20 distinct ids, 376 messages
post-burst per-tick frames (broadcast plane, excluded): rust [3] csharp [90, 26, 3]
evidence: .scratch/rs-h53-live
```

The unchanged `Allegiance.Core.Transport.TcpTransport` client logs on, picks a side, receives the
whole join/launch burst and logs off — against the Rust harness (`examples/join_serve`, RS-H25
reader + RS-H27 writer) and against the unchanged C# server. The two named per-run fields zeroed
before comparison are `ServerShipUpdate.time` (SET_CLUSTER bytes 14:18, each server's own sim tick)
and `ShipStatus.StateTime` (SHIP_STATUS bytes 20:24). The post-burst per-tick frames belong to the
broadcast plane, not the join burst, and are named rather than compared.

## Item 4 — negative controls

Both controls compile a real source mutant in a disposable copy of the crate (the tree is never
mutated) and are named by step, recipient and field — see the two `negative control` lines above.
The wrong-home-sector control is caught in the state block (`state.ships[0].sectorId`), the swapped
burst pair in the packet bytes at the expected step and recipient.

## Item 5 — performance note (report only)

No production setting changed. Rust is `--release` with the counting global allocator; the C# arm
is the oracle's Debug build (the unchanged server as it ships in tests), one measured join per point:

| Seated before | Rust burst µs | Rust allocs / bytes | C# burst µs | C# bytes |
| ---: | ---: | ---: | ---: | ---: |
| 1 | 27.3 | 1286 / 108,878 | 1477.7 | 155,160 |
| 100 | 53.8 | 1968 / 173,773 | 612.5 | 158,632 |

Rust packets: 366 (1 seated) / 611 (100 seated). The C# figures are single-shot Debug timings and
noisy; the allocation columns are the meaningful comparison. Steady state, with the drain queue
empty, is **0 allocations and 0 bytes over 1000 ticks** (`steadyAllocations: 0`), which is the
brief's zero-steady-state-allocation requirement.

## Item 7 — ledger and glossary

- Glossary: an additive `- **Rust mission join and roster (RS-H53)**` bullet under the Rust server
  port section.
- `docs/plans/rust-server/ledger/changes.csv`: 8 appended rows — the classifier's audit row plus one
  per concern (session index, join module, proof driver, real-TCP harness, oracle tooling, tests +
  owned target blocks, parity/glossary/ledger/report). Every row has commit `PENDING`, owner (7th
  field) `RS-H53`, `verifier` `Claude (review)`. Validated with Python `csv`: 388 rows, every row 11
  fields, 8 rows owner `RS-H53`, 8 rows `PENDING`, no CR bytes.
- `docs/parity/rs-h53-join.csv`: 19 rows (`native`, `implemented`, weight 1 except the join burst at
  2, reachability `test-only`), LF only; `scripts/parity-scorecard.py` reports "validated 19 rows"
  and `test-only: 19 rows; 19 eligible; 19 implemented; implemented weight 20` (test-only rows earn
  no headline credit, as with RS-H34).
- `tools/check-glossary-links.py` is clean once this receipt exists (it failed only on the missing
  `docs/reports/RS_H53_MISSION_JOIN_ROSTER.md` path while it did not).

## Verification gate

Host: 24-CPU shared box; builds use `--disable-build-servers -nodeReuse:false
-p:UseSharedCompilation=false`; Rust tests use `TMPDIR=/tmp`; `-p:NuGetAudit=false` is passed to
.NET builds (accepted by the brief). No `src/Allegiance.Server` or `src/Allegiance.Core` file
changed (`git diff 410e5a0e -- src/Allegiance.Server src/Allegiance.Core` is empty), so the rig AOT
publish does not apply.

| Check | Result |
| --- | --- |
| `cargo fmt --check` | clean |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean |
| `cargo test --workspace --locked --no-fail-fast` ×3 (`TMPDIR=/tmp`) | 304 passed / 1 failed / 2 ignored, identical all 3 runs (the one failure is pre-existing — see below) |
| `cargo test --locked --test join` ×3 alone | 8/8 passed each run |
| `cargo deny --locked check` | **not available** — `cargo deny` is not installed on this host (`error: no such command: deny`) |
| `dotnet build AllegianceCore.slnx` | Build succeeded: 0 warnings, 0 errors |
| `tools/build-tools.sh` | green: all 183 tool projects built, 0 warnings, 0 errors |
| `tools/run-tests.sh --tier fast` (ONE run) | red on 3 known families only: P1091HudOverlap Classic + Modern (the ledgered software-GL hashes `C100F69A…` / `1093B39B…`) and `NpcDodgeLiveTests.Traveling_npc_with_no_imminent_obstacle_is_unaffected_and_arrives` (`maxLineDeviation=233.0`, the known NPC-dodge geometry family; **pass ×3 alone** = load flake), plus 4 timing offenders that all passed (SC2NaniteSupport, P814b, P796, P999 — existing timing families). 17,749 tests, 17,739 passed / 3 failed / 7 not executed, 629.0 s, infrastructure checks PASS, P744 factor 1.152 / limit 11.523 s. Summary: `docs/reports/RS_H53_assets/fast-tier-summary.json` |
| `tools/rs-join-oracle/check.py` (new) | clean: 12 scripts, 86 rows, 5532 packets; 2 controls caught |
| `tools/rs-join-oracle/live.py` (new) | 376 frames byte-equal |
| every existing oracle `check.py` (+`live.py`) | see the per-check table below |

### Existing oracles

| Check | Exit |
| --- | --- |
| rs-igc-oracle/check.py | 1 (pre-existing, see below) |
| rs-igc-oracle/check_h24.py | 1 (pre-existing, same root cause as the tick_owner failure) |
| rs-cvh-oracle/check.py | 0 |
| rs-oracle/bundles/check.py | 0 |
| rs-oracle/schema/check.py | 0 |
| rs-tcp-oracle/check.py | 0 |
| rs-ingress-oracle/check.py | 0 |
| rs-output-oracle/check.py | 0 |
| rs-udp-oracle/check.py | 0 |
| rs-udp-oracle/schedule/check.py | 0 |
| rs-ws-oracle/check.py | 0 |
| rs-motion-oracle/check.py | 0 |
| rs-directory-oracle/check.py | 0 |
| rs-directory-oracle/live.py | 0 |
| rs-stage-oracle/check.py | 0 |
| rs-identity-oracle/check.py | 0 (after its documented one-time `--write` seed; strict re-run clean, 111 rows) |
| rs-identity-oracle/live.py | 0 |
| rs-broadphase-oracle/check.py | 0 |
| rs-crypto-vectors/check.py | 0 |
| rs-logon-oracle/check.py | 0 (after its documented one-time `--write` seed; strict re-run clean, 16 scripts / 76 rows) |
| rs-logon-oracle/live.py | 0 |

The two `--write` seeds are the documented first-run pattern of those checkers: their goldens live
in the ignored `.scratch/` workspace, which a fresh worktree does not have. After seeding, each
strict run regenerated the C# oracle and compared byte for byte (both clean).

### The two pre-existing reds (not RS-H53, proven at base `410e5a0e`)

1. `cargo test` → `tick_owner::oracle_manifest_binds_production_sources_synthetic_inputs_scripts_and_goldens`
   fails with "Sources hash drift" on `src/Allegiance.Server/Server.Lobby.cs`. The H24 manifest
   pins that file at `700bbed1…`; the changed bytes at base are `31f3b59d…`.
   `git show 410e5a0e^:src/Allegiance.Server/Server.Lobby.cs | sha256sum` = `700bbed1…` and
   `git show 410e5a0e:…` = `31f3b59d…`, i.e. **P1132 (`410e5a0e`) changed the file after the H24
   manifest was frozen at `85ec8623`**. The manifest's `Sources` list is nine C# production files;
   none is an RS-H53 file, and `git diff 410e5a0e HEAD -- src/Allegiance.Server` is empty, so this
   red exists at base without any RS-H53 change. Refreshing the fixture belongs to the RS-H24/
   oracle-owner lane; this lane must not edit another oracle's evidence.
2. `rs-igc-oracle/check.py` → `test_public_catalog_oracle_drift` fails on `cases.json` with one
   Unicode difference only: the saved fixture has `e\u0301` (decomposed) where the regenerated C#
   export has `\u00E9` (precomposed). The comparison runs only unchanged C# oracle code and the
   `/srv/corpus/Artwork` corpus (no Rust, no RS-H53 file), so it also fails at base; it is a
   corpus/globalization-data difference, not a port change. `check_h24.py` fails for the same
   manifest reason as (1) ("manifest.json: source/input/golden hash drift"); its script goldens
   themselves regenerate byte-equal.

Recommendation for the merge owner: the H24 manifest (and therefore the `tick_owner` test) needs a
deliberate `check_h24.py --write` refresh at the merged hash, and the H19 catalog fixture a
normalization refresh; both are other lanes' oracle evidence, so this lane left them untouched.

No C# seam, no dependency, no shared-file pin, and no `[[test]]`/`[[example]]` block beyond the
three owned registrations were added.
