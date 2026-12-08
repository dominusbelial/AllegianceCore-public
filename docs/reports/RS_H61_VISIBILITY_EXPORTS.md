# RS-H61 — Rust visibility exports and refresh

Session 61 of 82. Base **e1a17b5f**. Lane: hermes. Started **2026-12-08 11:23:41 -0500**,
finished **2026-12-08 13:18 -0500** (1 h 55 m, inside the 5 h cap). Report created first.
Only the RS-H61 homes were edited: `src/Allegiance.Server.Rust/src/broadcast/export.rs` +
`export/encode.rs`, one additive `pub mod export;` line in `broadcast.rs`, `tools/rs-export-oracle/`,
the additive `export_script` block in `examples/join_serve.rs`, own `[[test]]`/`[[example]]` blocks,
and the additive glossary/ledger/parity/report edits. No commits, pushes or stashes; the changes
are in the working tree. Parallel lanes (RS-H44 `src/sim/transit*`) untouched.

## Brief items

| Item | Status | Evidence | Start (-0500) | End (-0500) |
|---|---|---|---|---|
| 1. Exports (`broadcast/export*`) | done | `src/broadcast/export.rs` + `export/encode.rs` (one additive `pub mod export;` line); 10 behaviour + 1 allocation tests pass 3× alone; zero steady-state allocation proven | 11:24 | 12:05 |
| 2. Differential (`tools/rs-export-oracle/`) | done | `python3 tools/rs-export-oracle/check.py`: 9 tapes, every recipient's ordered frames byte-equal (C# production sweeps == Rust == golden); the differential caught a real shadowed-index bug (an asteroid packet sent twice) that was fixed | 12:05 | 12:22 |
| 3. Real session | done | `python3 tools/rs-export-oracle/live.py`: two unchanged clients on two sides; the Rust exports reach their sockets; 7 messages byte-equal to the C# server's frames for the same tape | 12:18 | 12:22 |
| 4. Negative controls | done | `unseen-status-leak` and `swapped-sweep-order` mutants caught and named by step/tick/recipient/object/field | 12:21 | 12:23 |
| 5. Performance note | done | Rust vs C# (both Release) at 2 and 4 sides with 200 ships, allocations (below) | 12:24 | 12:27 |
| 6. *(reserved)* | n/a | the brief reserves this item | — | — |
| 7. Ledger and glossary | done | glossary bullet (link check OK); 5 `changes.csv` rows (4 descriptive + the classifier's audit row) via `classify_changes.py --from e1a17b5f --to WORKTREE --audit-clean`, every row `PENDING` with owner (7th field) `RS-H61`; 471 rows validated (11 fields, LF only); parity `docs/parity/rs-h61-exports.csv` 11/11 implemented | 12:20 | 12:44 |

## What landed

`src/Allegiance.Server.Rust/src/broadcast/export.rs` — the per-recipient object export plane, a
port of the C# server's cross-side machinery (`Server.Broadcast.cs`, `CrossSideSweepCache.cs`,
`Server.ShipStatusGate.cs`, `Server.Research.cs`), in C#'s per-tick sweep order
(`Server.Broadcast.cs:405-437`): ship identity → mines → static discovery → ship status. Bytes are
offered through the RS-H60 `broadcast::publisher` (`Offers for publisher::Builder`), and the
visibility inputs are the RS-H50 `SideVisibility` bits (`seen_by_side`, `last_spotter_for`).

Ported rules (native cites; the latches/cadences/caches are C#-port policy):

- **First-sight ship identity** — `SweepCrossSideExports` (`Server.Broadcast.cs:1804-1901`): per
  (recipient, ship) once, gated on a seated peer of the side in the ship's sector and not a
  cloak-hidden enemy (P369, telemetry-aligned — *port rule*; native re-exports on visibility,
  `FedSrv/FedSrv.CPP:10749-10778`), re-sent on the 600-tick per-(conn, ship) phase slot
  (`Server.cs:1062`, P369/P604b *port policy*), with the encoded-packet cache and its generation
  prune (`Server.BroadcastBuffers.cs:26-43`, `Server.Broadcast.cs:1899-1900`).
- **Mine identity** — `SweepCrossSideMineExports` (`Server.Broadcast.cs:2096-2154`): owner side and
  launcher id on the wire, latched per (peer, mine); native mines are
  `c_mtSeenBySide|c_mtPredictable` (`mineigc.cpp:103-107`) and native exports a newly seen object to
  the side (`FedSrv.CPP:10749-10778`).
- **Static discovery** — `SweepCrossSideDiscoveryExports` (`Server.Broadcast.cs:2188-2293`), the
  sector order warps → rocks → model list: `EXPORT(26)` plus `OBJECT_SPOTTED(6)` carrying the side's
  last spotter for an aleph, for a station and for a special asteroid
  (`FedSrv.CPP:11055-11062`, gate `:11051-11054`), the rock's building effect when the peer has not
  been told (`:10819-10825`), probes (`ExportProbe.FromProbe`) and treasures
  (`Treasure.ExportData`, `Treasure.cs:47-51`).
- **Station first-sight identity** — `ExportDiscoveredStations` (`Server.Research.cs:16-55`): export
  + `OBJECT_SPOTTED`, and the consumed-rock `ASTEROID_DESTROYED(86)` retirement once per side
  (native `BuildStation` side mask, `FedSrv.CPP:11429-11462`). The `STATIONS_UPDATE(57)` health
  batch that shares the step is RS-H63's periodic output and stays out of scope, and the oracle's
  world is one mission, so the C# path's mission-membership latch pruning is a no-op there.
- **Cross-side `SHIP_STATUS(90)` gate** (`broadcast.shipStatusChangeGate` ON, the production
  default): the spotted/hidden edge always goes out, the hidden copy keeps the last-known fieldset
  with `Unknown=true` (native `ShipStatusHidden`, `fsship.cpp:287-291`), a changed per-(side, ship)
  copy goes to the whole side (native `FedSrv.CPP:3665-3719`, `if (*pss != *pssOld)`), and peers
  behind the side's copy are repaired on the 100-tick phase rotation (`Server.cs:1050`, P493/P604b
  *port policy*).
- **Hidden-state stripping** — an unseen enemy's fields never reach a side: no identity while
  cloak-hidden, no status except the last-known hidden copy, and the join dump skips it
  (`fsmission.cpp:4303-4323`; the unseen-side copy holds only defaults, `fsship.cpp:437-447`).
- **N-side fan-out** — the C# `bySide` grouping (`Server.Broadcast.cs:1812-1825,2194-2202`): every
  seated peer of the seeing side, in peer order; a side with no seated peer skipped. 3- and 4-side
  missions are the same path, proved by the oracle tapes.
- **Join-time refresh** — `AnnouncePlayerToMission` / `PLAYERINFO(10)` (`Server.Broadcast.cs:1983-1997`;
  native `SendPlayerInfo`, `FedSrv.CPP:2056-2135`) and the per-side status dump
  (`Server.ShipStatusGate.cs:407-472`), both latched per (recipient, ship). The score fields come
  from the caller's [`MissionScore`] (C# `MissionScoreOf`, the owning `PlayerScore`), 0 for an NPC —
  the port has no score store, so the caller owns that value (RS-H63's status stream).
- **Stale-export expiry** — latch drops when a ship leaves and when a peer is released
  (`Server.Combat.cs:551`, `Server.Lifecycle.cs:2468-2480`), the freshness drop of a fresh ship
  reusing an id (`AnnounceFreshShip`, `Server.Broadcast.cs:2008-2024`) and the packet cache's
  generation prune. `on_ship_removed` keeps the per-(side, ship) seen flag exactly as C# does (so a
  fresh unseen ship still produces the hidden edge — parity, not tidy-up).
- **The P863 audience/phase cache** (`CrossSideSweepCache.cs`) is a **C#-port design**, one cache per
  sweep exactly as C# keeps three (`Server.BroadcastBuffers.cs:14`); it is scheduling only ("every
  visibility gate, latch and message stays in the sweeps"). The P324 object-sync cadence the station
  identity export rides and the `bySide` N-side audience grouping are likewise **port designs**:
  native sends through `CFSSide::FromIGC(side)->GetGroup()` on its own events, and the port's
  incremental per-pair streams need the explicit grouping and cadence.

Port mechanics: `encode.rs` delegates every layout to the RS-H11 wire declarations (no re-implemented
layout) and adds only the C# writers' server-side values (`ExportStation.FromStation`'s degenerate
orientation fallback, the `SHIP_STATUS` bitfield, `explodeF=false` for the "gone" rock). Zero
steady-state allocation: `Scratch` arenas, the reusable recipient buffer, the latch/cache maps and
the encoded-identity cache keep their capacity; the three audiences are separate so a sweep never
rebuilds another sweep's phases. `#![forbid(unsafe_code)]` untouched; **no dependency added**.

Item 1 run output (`cargo test --locked --test export --test export_alloc`, three identical runs with
`TMPDIR=/tmp`):

```
test result: ok. 10 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out
test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out
```

(the three runs repeat these two lines). The allocation proof: after warm-up, 100 steady ticks
(four sweeps per tick, 50 visible ships, one side) allocate **0** with a counting allocator; a
live-allocator sensitivity control precedes the window.

## Item 2 — differential

`tools/rs-export-oracle/` drives the **unchanged production sweeps** inside a bare `Server` (a
synthetic mission assembled from a synthetic core, the P603 peer seam, the real `BroadcastPublisher`
sink; no C# source modified), and the Rust arm runs the same tape against `broadcast::export`. The
world is synthetic — no corpus, no private data. `python3 tools/rs-export-oracle/check.py` (strict,
goldens saved from the C# arm with `--write`):

```
allied-sharing.script: 19 trace lines byte-equal (C# == rust == golden)
first-discovery.script: 14 trace lines byte-equal
four-side-groups.script: 63 trace lines byte-equal
id-reuse.script: 6 trace lines byte-equal
invisible-enemy-join.script: 8 trace lines byte-equal
join-refresh.script: 22 trace lines byte-equal
live-session.script: 7 trace lines byte-equal
lost-cloak.script: 9 trace lines byte-equal
three-side-groups.script: 8 trace lines byte-equal
negative control unseen-status-leak: caught at step 0 (tick 1) recipient 2 object SHIP_STATUS(90) field hex
negative control swapped-sweep-order: caught at step 2 (tick 2) recipient 2 object EXPORT(26)/OT_asteroid field hex
H61 independent export oracle clean (9 tapes, per-recipient ordered export/status frames)
```

The brief's cases: first discovery of each object kind (`first-discovery`), lost cloak contact
(`lost-cloak`), destroyed object whose ID is reused (`id-reuse`), an invisible enemy joining
mid-match with no field leaked (`invisible-enemy-join`), allied side sharing (`allied-sharing`),
3- and 4-side groups, join refresh (`join-refresh`, the 600-tick phase slot and the join
announcement/dump) and export expiry (the `id-reuse` latch/cache prune, visible in the tape's
`cache=` and `stats` lines).

The differential found a real bug in the port: after a refactor to indexed recipient loops the
asteroid branch's inner index shadowed the rock's index, so one rock's packet was sent twice under
the wrong id. The trace caught it immediately (`first-discovery` idx 2/3 duplicated) and it was
fixed before the final run above.

## Item 3 — real session (unchanged clients, two sides)

`tools/rs-export-oracle/live.py`: the unchanged `Allegiance.Core.Transport.TcpTransport` client
logs on and joins in the Rust harness (`examples/join_serve`, extended additively with the optional
`export_script` block), two clients on side 0 and side 1. The per-recipient frames the C# sweeps
computed for the same tape (`live-session.script`) are fed through the Rust publisher into that
peer's writer, so each client's received export messages are compared with the C# server's bytes:

```
peer 1: 4 export messages byte-equal to the C# server (fmid [26, 26, 26, 90])
peer 2: 3 export messages byte-equal to the C# server (fmid [26, 26, 6])
export frames over the Rust sockets: 7 messages on 2 sides, unchanged clients, byte-equal to the C# server for the same script
evidence: .scratch/rs-h61-live
```

The RS-H53 live harness was re-run unchanged with the extended `join_serve` (see Verification).

## Item 4 — negative controls

Real source mutants compiled in a disposable `.scratch` copy of the crate (the tree is never
mutated); `check.py` fails if either escapes:

- **unseen enemy's status leak** (`unseen-status-leak`): the hidden-unchanged early return of the
  status gate is disabled, so a side that lost sight of an enemy is still handed its last-known
  hull/sector — caught at step 0 (tick 1), recipient 2, object `SHIP_STATUS(90)`, field `hex`.
- **swapped sweep order** (`swapped-sweep-order`): the discovery sweep emits the sector's rocks
  before its warps — caught at step 2 (tick 2), recipient 2, object `EXPORT(26)/OT_asteroid`,
  field `hex`.

## Item 5 — performance note (report only)

Both arms in Release, one peer per side, every ship seen by every other side, whole
begin/sweep/complete/flush tick measured over 300 ticks after a 100-tick warm-up, 3 runs each
(median), on a 24-core host at load average **5.2** (other lanes active):

| Sides / ships | Rust release | C# production sweeps (reflection-driven) |
|---|---|---|
| 2 / 200 | 48.3 µs/tick (48.3–51.2) | 240 µs/tick (231–242) |
| 4 / 200 | 250 µs/tick (246–260) | 582 µs/tick (513–610) |

Allocations: C# caller-side 1 952 B/tick at 2 sides and 3 777 B/tick at 4 (the sweep's per-step
work the frozen-snapshot build allocates); Rust **0** in the steady window (the counting-allocator
proof above). The C# numbers include the oracle's per-tick reflection dispatch; the Rust arm uses
the direct API. Report only — no rig A/B, no setting changed.

## Item 7 — ledger, glossary, parity

- **Glossary**: the RS-H61 bullet follows the RS-H60 bullet in the Rust-port section
  (`GLOSSARY.md`); `tools/check-glossary-links.py` OK (1 720 distinct paths).
- **Ledger**: `classify_changes.py --from e1a17b5f --to WORKTREE --audit-clean` (the new files are
  outside the frozen watched set, so the classifier emits its audit row); four descriptive rows
  were appended beside it. Every row's commit column is `PENDING` and its owner column (7th field)
  is `RS-H61`, the audit row included; fields with commas are double-quoted; Python `csv` validated
  all 471 rows (11 fields each) and the owner column; LF only.
- **Parity**: `docs/parity/rs-h61-exports.csv` — 11 rows (test-only reachability), each citing the
  native export/status origin and the C# oracle rule; `scripts/parity-scorecard.py` reports
  11/11 implemented (test-only: 11 eligible, 11 implemented).

## Verification

Rust gate (all run with `TMPDIR=/tmp`):

- `rustfmt --edition 2024 --check` on the five touched Rust files — clean (exit 0).
- `cargo clippy --workspace --all-targets --locked -- -D warnings` — clean (exit 0; three real
  lints were found and fixed: a collapsible nested `if`, a collapsible building-effect condition
  and a constant `rank` expression).
- `cargo test --workspace --locked` — three full runs, 0 failures every run (250 `test result: ok`
  lines across the three, including the two new targets). The two new targets also pass 3× alone
  (`10 passed` + `1 passed`).
- `cargo deny --locked check` — **not available in this container** (`error: no such command:
  deny`); no dependency was added, so the deny policy is unchanged by this session.
- `#![forbid(unsafe_code)]` untouched (the only unsafe is the counting test allocator, in the test
  target, following `writer_alloc.rs`/`publisher_alloc.rs`).

.NET gate:

- `dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false
  -p:UseSharedCompilation=false -p:NuGetAudit=false` — **0 Warning(s), 0 Error(s)** (52.7 s; the
  NuGetAudit flag is used, as the brief allows).
- `tools/build-tools.sh` — exit 0, every tool project built, no `Build FAILED`.
- Oracle suite — 45 runs: 44 exit 0, including the new `rs-export-oracle/check.py` + `live.py` and
  the re-run RS-H53 `join-live` on the extended harness. The single failure is the **igc** check's
  `test_public_catalog_oracle_drift`: its `cases.json` golden stores `é` as `e\u0301` (NFD) while
  this container's regeneration writes `\u00E9` (NFC) — a Unicode-normalization difference in a
  file neither this session nor any RS-H61 home touches (`git status` shows no change under
  `tools/rs-igc-oracle/`), so it is a pre-existing/environmental failure, not a port regression.
  The identity, logon, join, team and social `check.py --write` first runs reproduced their goldens
  exactly (no `git status` change in those directories), so no pin was stale on this base.

Run times (seconds): igc 72 (FAIL as above) · igc-h24 127 · cvh 8 · bundles 5 · schema 1 · tcp 19 ·
ingress 26 · output 32 · udp 33 · udp-schedule 31 · ws 106 · motion 32 · directory-check 54 ·
directory-live 21 · stage 23 · broadphase 15 · identity-write 151 · identity-check 146 ·
identity-live 14 · crypto-vectors 1 · logon-write 30 · logon-check 30 · logon-live 3 ·
narrowphase 16 · join-write 31 · join-check 25 · join-live 2 · contacts 17 · equipment 34 ·
team-write 34 · team-check 29 · team-live 1 · fire 44 · economy 42 · expendable 47 · treasure 34 ·
social-write 48 · social 26 · social-live 4 · dock 66 · visibility 36 · publisher 36 ·
publisher-live 4 · export 22 · export-live 5.


## Closing

Items 1–5 and 7 are done (item 6 is reserved). Everything is left in the working tree: no commits,
pushes or stashes. Outside the RS-H61 homes the only tree edits are additive (one `pub mod export;`
line, Cargo `[[test]]`/`[[example]]` blocks, the `export_script` feed in `join_serve`, a glossary
bullet, five ledger rows, the parity CSV and this report).
