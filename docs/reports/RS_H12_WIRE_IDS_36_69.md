# RS-H12 — Rust server port: wire message IDs 36–69, both directions

Started: **2026-12-06T18:40:39Z** (`date -u`; this report file created immediately after, kept current).
Finished: **2026-12-06T19:58:48Z** (`date -u`, after the final ledger/glossary/changes verification;
the gate re-runs after the last code edit are quoted below). Base: master **9f6134f9**. Oracle C#
SHA: **85ec8623** (`tools/rs-oracle/manifest/manifest.json`).

Runs on **lane-mac** (pi, local Qwen4 model). Nothing committed, pushed or stashed — every change is
in the working tree of this worktree. Rust 1.95.0, `CARGO_HOME=<worktree>/.scratch/cargo-home`,
workspace tests with `TMPDIR=/tmp` (the pre-existing `catalog_tables::plans-collation-directory`
failure note in the brief; the test is not edited).

Sources read: `AGENTS.md`; `GLOSSARY.md` (Rust server port); `docs/plans/RUST_SERVER_PLAN.md` §4–§6;
`docs/plans/rust-server/hermes-task-sequence.md` §B intro and row RS-H12;
`docs/reports/RS_H08_PACKET_SCHEMA.md`, `RS_H09_COMPACT_PRIMITIVES.md`, `RS_H10_WIRE_IDS_1_35.md`
and their code (RS-H10 is the template);
`src/Allegiance.Core/Wire/{MissionStage,MissionDef,MissionParamsMsg,PositionReq,PositionReqBroadcast,
PositionAck,DelPositionReq,DelPositionReqReason,LockLobby,LockSides,PlayerReady,TeamReady,
ForceTeamReady,Docked,ChangeTeamCiv,AutoAccept,StationsUpdate,StationCapture,StationDestroyed,
MoneyChange,DockedNotify,GameOver,GameOverPlayers,BucketDonate,BucketStatus,PlayerDonate,
SideInactive,FedMessageHeader,FedMessageDumper,NotSupportedFedMsgs}.cs`,
`src/Allegiance.Core/Model/MissionGoals.cs`; native `src/Inc/Messages.h:286-536` (the read-only
`Allegiance/` tree at the frozen oracle SHA).

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Declarations ids 36–69 (`wire/messages_036_069.rs`) | done | 26 `wire.csv` ids declared: 25 `schema!`/`schema_record!` declarations + the hand-written yokes (MISSIONDEF envelope/rewrite, POSITIONREQ(39)/(40) texts, STATIONS_UPDATE/GAME_OVER/GAME_OVER_PLAYERS blob contracts, GAME_OVER records); `wire_ids_36_69` sheet/catalog/layout tests and `wire_alloc_36_69` (0 heap allocations over 1,000 iterations of every family decode+encode); clippy `-D warnings` clean | 2026-12-06T18:58Z | 2026-12-06T19:41Z |
| 2. Per-ID oracle sheet | done | `tools/rs-oracle/schema/Ids36To69.cs` (extends the RS-H08 oracle; no new tool) → `corpus/schema-corpus.json` §`ids36_69`: **123 decode rows** over 25 coded ids + the URLROOT shape row (37 accept, 86 `System.ArgumentException`); `wire_ids_36_69::every_sheet_row_matches_the_csharp_outcome` compares outcome, class, message, decode values, re-encoded length/SHA-256 and the round-trip flag; `python3 tools/rs-oracle/schema/check.py` → `schema corpus clean: 4 file(s) match the shipped C# oracle` | 2026-12-06T19:22Z | 2026-12-06T19:40Z |
| 3. Real traffic replay, both directions | done | RS-H05b rotation recording (`v1/rotation.json`, seed 74004, 2,000 ticks, **rotations 1** — reaches GAME_OVER + mission rotation + MISSIONDEF/MISSION_STAGE): inbound frames from the tape, outbound frames through the existing P603 `_testSendCapture` seam via the new `runner record --capture-s2c`; `extract_server_frames.py` → `tests/Allegiance.Server.Rust.Tests/fixtures/wire-36-69-server-frames.json` (87,697 B, **645 distinct frames**, fmid 37/38/39/46/57/61/62/63/65, directions c2s+s2c); `wire_ids_36_69::real_traffic_frames_decode_and_reencode_identically` decodes every frame and re-encodes to identical bytes; unreachable ids listed with reasons in §3 | 2026-12-06T19:05Z | 2026-12-06T19:39Z |
| 4. Negative controls | done | `wire_ids_36_69::negative_controls_name_the_flipped_field_and_offset`: twelve flipped field bytes (ids 37, 39, 43, 46, 51, 52, 57, 58, 60, 61, 62, 68 — one per family) named by `schema::describe_difference` at the exact field and offset, plus twelve truncated tails refusing with the sheet's C# class+message; the sheet also carries the C#-side `38-missiondef-flipped-bitfield` and `57-stations-update-flipped-fraction` rows | 2026-12-06T19:30Z | 2026-12-06T19:40Z |
| 5. Accounting sheet | done | `docs/plans/rust-server/ledger/wire-accounting.csv`: 25 rows `pending H10+` → `schema-proved` with ids36_69 evidence; 36 URLROOT stays `frame-only` (declared shape, no C# codec, inactive kept marked); existing vocabulary only; LF only; 157 rows, 57 schema-proved / 8 frame-only / 92 pending | 2026-12-06T19:41Z | 2026-12-06T19:47Z |
| 6. Performance note | done | `cargo run --release --example ids_36_69_bench -- 1000000` and `schema-oracle --bench 200000` (Release): Rust 0 heap allocations (`wire_alloc_36_69`); the five most frequent ids of the recording (65:1892, 57:606, 37:18, 38:12, 46:6 — tied with 61:6, TEAM_READY taken) in §6 | 2026-12-06T19:42Z | 2026-12-06T19:45Z |
| 7. Ledger and glossary | done | `GLOSSARY.md` RS-H12 bullet (`python3 tools/check-glossary-links.py` OK, 1509 paths); 8 `changes.csv` rows with **`PENDING` in the commit column** (classifier audit row + 7 owner-RS-H12 contract rows); ledger `README.md` accounting-vocabulary note | 2026-12-06T19:45Z | 2026-12-06T19:56Z |

No C# production file changed (`src/Allegiance.Server/`, `src/Allegiance.Core/`, clients untouched —
only `tools/rs-oracle/{schema,runner}` tooling and Rust/tests/docs), so no C# class tests or fast-tier
run were owed; the light gate still ran (below). `src/Allegiance.Server.Rust/src/{net,transport,data,
world,tick}*`, `tools/rs-igc-oracle/` and the other lanes' ownership (`wire/export*`, `Export*`) were
not touched. No new crate, no new dependency. Shared files edited additively only: `wire.rs` (one
module line + doc sentence), `tools/rs-oracle/schema/Program.cs` (new section/sources/bench call),
`wire-accounting.csv` (rows 36–68 only), `GLOSSARY.md` (new bullet), `changes.csv` (appended rows).

## What changed

New production module:

- `src/Allegiance.Server.Rust/src/wire/messages_036_069.rs` — every declaration of ids 36–69, the
  `CATALOG` row table (id / name / declared direction / inactive / size / C# and native citations,
  reusing RS-H10's `Direction`/`CatalogEntry`) and the hand-written yokes the plain engine cannot
  express (listed in §1). `#![forbid(unsafe_code)]` unchanged.

Tests, oracle, benchmark, tooling, docs:

- `tests/Allegiance.Server.Rust.Tests/wire_ids_36_69.rs` (4 tests: sheet/catalog/layout, every row,
  negative controls, both-direction replay), `wire_alloc_36_69.rs` (1 test, own counting-allocator
  binary), `src/Allegiance.Server.Rust/Cargo.toml` (two `[[test]]` targets, only mine),
  `examples/ids_36_69_bench.rs` (offline benchmark; never starts a backend).
- `tests/Allegiance.Server.Rust.Tests/fixtures/wire-36-69-server-frames.json` (87,697 B, real
  both-direction frames + tape/sidecar provenance; SHA-256
  `33c282f8c7d66a92a7ef87dbf62ac1c6bba1c2ed14a7ebfb8105a42dea056f9d`).
- `tools/rs-oracle/schema/` — `Ids36To69.cs` (new, sheet + five-message bench), `Program.cs`
  (section wiring + 30 more hashed C# inputs), `schema-oracle.csproj` (one `Compile`),
  `extract_server_frames.py` (tape + s2c sidecar → fixture), `corpus/` regenerated.
- `tools/rs-oracle/runner/` — `Scenario.cs` (`ScenarioOptions.CaptureSendFrames`, the
  `CaptureSendFrame` hook on the existing P603 seam) and `Program.cs` (`--capture-s2c` flag, the
  `<tape>.s2c.json` sidecar written after the flush). The runner already holds the
  `Allegiance.Server` `InternalsVisibleTo`, so **no production seam was added**.
- `docs/plans/rust-server/ledger/{wire-accounting.csv,changes.csv,README.md}`, `GLOSSARY.md`, this
  report.

## 1. Declarations

The frozen crosswalk carries 26 ids in 36–69 (`wire.csv` rows; ids 49, 50, 53–56 and 66 are not
FedMessage ids — `FedMessageDumper.cs:14-56`, `Messages.h`). 15 are plain `schema!` declarations
(MISSION_STAGE 37, POSITIONACK 41, DELPOSITIONREQ 42, LOCK_LOBBY 43, LOCK_SIDES 44, PLAYER_READY 45,
TEAM_READY 46, FORCE_TEAM_READY 47, DOCKED 48, CHANGE_TEAM_CIV 51, AUTO_ACCEPT 52, STATION_CAPTURE
58, STATION_DESTROYED 59, MONEY_CHANGE 60, DOCKED 61, BUCKET_DONATE 64, BUCKET_STATUS 65,
PLAYER_DONATE 67, SIDE_INACTIVE 68 — note DOCKED 61's declaration is named `DOCKED(61)` because both
of its C# refusal texts carry the marker). The rest carry a shape the engine cannot express:

| id | message | declaration | why hand-written |
| --- | --- | --- | --- |
| 36 | URLROOT | `UrlRoot` (8 B + raw var slot) | **inactive**: dead in native (`NotSupportedFedMsgs.cs`: client handler, zero senders), no C# codec — historical framing shape only, marked inactive in the catalog and the accounting sheet |
| 38 | MISSIONDEF | `MissionDefBody` (864 B, every cell declared incl. the 252 B `MissionParams` block, rosters, leaders, bitfields) + `MissionDef` wrapper | C# requires *exactly* 864 bytes and compares `cbmsg` against the fixed size; the encoder rewrites `szIGCStaticFile` through `WriteFixedString` (chomp, cap 12, NUL, pad) and always zeroes `szDescription`; the embedded params block rides verbatim — its typed view is the RS-H14 `MISSIONPARAMS` (113) declaration, and for a codec-faithful block the C# stamp is byte-identical (proved by the sheet's round-trip rows) |
| 39/40 | POSITIONREQ | `PositionReqBody`/`PositionReqBroadcastBody` + wrappers | the C# length refusal carries `(39)`/`(40)` while the `fmid` refusal does not — two texts, one codec |
| 57 | STATIONS_UPDATE | `StationsUpdateBody` (raw blob) + `StationsUpdate` wrapper + `StationState` record (4 B) | span and stride refusals in C# order (`blob [ib,end) out of range`, `not a multiple of 4`) |
| 62 | GAME_OVER | `SideEndgameInfo` record (60 B) + hand-written message | the reason item chomps *every* trailing NUL on decode and writes exactly one NUL on encode (an absent item re-encodes as `cb = 1`); side names go through `WriteFixedName`; the fixed region's 78 `FieldDesc`s are built by a const fn so the six records stay in lock-step |
| 63 | GAME_OVER_PLAYERS | `GameOverPlayersBody` + wrapper + `GameOverPlayerEntry` record (60 B) | span and stride refusals (`not a multiple of 60`) |

The two GAME_OVER samples in the sheet are the required boundary vectors: a **two-side** message
(two real `SideEndgameInfo` records + four `<bug>` placeholders with `civID = NA` and the neutral
gray color — `GameOver.ForMission`'s absent-side fill, `fsmission.cpp:3066-3077`) and a **six-side**
message (all six records filled). MISSIONDEF carries the same 2-side/6-side split (typical +
`-alt1` six-side vector with every per-side array filled). Every fixed region is declared
byte-explicitly (padding included) and `layout_covers` proves it in the test; the allocation-free
property is `wire_alloc_36_69` (0 heap allocations over 1,000 iterations of every family's
decode+encode, counter sensitised with a plain `Vec` probe first).

## 2. Per-ID oracle sheet

`schema-corpus.json` §`ids36_69` (generated only by the shipped C# codecs; corpus SHA-256
`552507a30024bd47e40d4efee0dcecae55d78fd5f8d08fd81860d9c899fcff11`):

- `catalog` — 26 rows (id, message, direction, inactive; 36 is the only inactive row).
- `messages` — 25 coded ids with the fixed/minimum size, the literal bytes and SHA-256; `shape` —
  URLROOT (id 36, 8 B, `codec: null`).
- `decode` — **123 rows**: per id `typical`, `truncated`, `wrong-fmid`, `wrong-cbmsg` and (for the
  var-item ids 57/62/63) `bad-var` (`ib` patched to 0xFF00); family rows: `57-stations-update-empty`
  (`cb = 0`), `-max` (**16,381** records — the largest count whose whole message still fits the
  ushort `cbmsg`: 8 + 16381×4 = 65532; 16,383 wrapped `cbmsg` to 4 and was refused, which is itself
  now a proved C# behaviour), `62-game-over-empty`/`-max` (65,161-char reason → 65,534 B)/`-absent`
  (hand-crafted `cb = 0`), `63-game-over-players-empty`/`-max` (1,092 records → 65,528 B)/`-absent`
  (hand-crafted `cb = 0`)/`-bad-stride` (`cb = 61`), the MISSIONDEF `-alt1` six-side sample, and
  the controls `38-missiondef-flipped-bitfield` (params bit 6) and
  `57-stations-update-flipped-fraction`.
- Outcomes: **37 accept, 86 `System.ArgumentException`, 0 `ArgumentOutOfRangeException`** — every
  class+message the shipped decoder raises, compared literally by the Rust test. The absent-item
  rows prove the two different re-encode behaviours: GAME_OVER's absent item re-encodes as
  `cb = 1` (398 → 373 B, `round_trip_equal: false`), GAME_OVER_PLAYERS'/STATIONS_UPDATE's as
  `cb = 0` (128 → 8 B, equal for STATIONS_UPDATE).

Per-id row counts (all 123 compared): 37:4, 38:9, 39:4, 40:4, 41:4, 42:4, 43:4, 44:4, 45:4, 46:4,
47:4, 48:4, 51:4, 52:4, 57:8, 58:4, 59:4, 60:4, 61:4, 62:13, 63:9, 64:4, 65:4, 67:4, 68:4.

"All-optional-absent" applies to the three ids that *have* an optional/variable part (57, 62, 63 —
the empty/absent rows above); every other id has no optional member, so its typical row *is* its
all-absent row and the sheet does not duplicate it. "Maximum strings/arrays" applies to the ids
with a variable tail (57, 62, 63); MISSIONDEF is fixed-size, so its maximum is its typical row.
The max rows are compared by payload SHA-256 (not echoed back) plus the re-encoded length/SHA-256;
every other accepted row also compares the C# decode values key for key and the round-trip flag.

## 3. Real traffic replay (both directions)

Provenance — the bytes are real, not synthesised. One RS-H05b config-boot record run, rotation row:

```
$ cd tools/rs-oracle/runner
$ ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork dotnet exec bin/Debug/net10.0/rs-oracle-runner.dll \
      record --config v1/rotation.json --seed 74004 --script rotation \
      --tape ../../../.scratch/tapes/rotation.alj --ticks 2000 --capture-s2c
[gameover] mission #0 -> Stage Over, iSideWinner=NA(draw), 3 peer(s), result packet 593 bytes; ...
[boot] game 'RS-H05b rotation' generating map: ... seed=74004 ...   (P439 rotation, rotations=1)
RECORDED 2000 9527090 {"ticks":2000,"tapeBytes":9527090,"arrivals":51,"joins":3,"leaves":3,
 "drainedReceives":45,"tieDrains":4,"tieFramePairs":8,"refusedFrames":0,"carriedSegments":0,
 "maxDeferred":0,"sectorTransfers":0,"rotations":1}
```

The rotation row reaches GameOver and the P439 mission rebuild, so the run carries **both
directions** of this range:

* **client→server** — the tape's `InboundJournal` packet records (the bots' LOGONREQ/POSITIONREQ/
  VOTE/chat frames): 45 packets, fmid {1:3, 19:4, 23:35, **39:3**}.
* **server→client** — the new `--capture-s2c` sidecar (`rotation.alj.s2c.json`): the record side's
  `CaptureSendFrame` hook sits on the **existing P603 `_testSendCapture` seam** (`Server.cs:364`,
  invoked from `PublishBytes` for every outbound packet; the runner already holds the
  `Allegiance.Server` `InternalsVisibleTo` — no production code changed) and keeps the framed
  `FedPacket.Pack` output whenever any message carries an fmid in 36..69: 2,543 packets,
  fmid {**37:18, 38:12, 46:6, 57:606, 61:6, 62:3, 63:3, 65:1892**, 95:6 (out of range)}.

`extract_server_frames.py` walks both sources, splits every framed packet and keeps the distinct
messages of ids 36–69 in either direction:

```
$ python3 tools/rs-oracle/schema/extract_server_frames.py .scratch/tapes/rotation.alj \
      tests/Allegiance.Server.Rust.Tests/fixtures/wire-36-69-server-frames.json
645 distinct frames: [('c2s', 39), ('s2c', 37), ('s2c', 38), ('s2c', 46), ('s2c', 57),
 ('s2c', 61), ('s2c', 62), ('s2c', 63), ('s2c', 65)]
```

The fixture carries provenance (journal format, oracle SHA, config digest, tape SHA-256
`0c3f60d6…9653`, 45 packets, 2,543 s2c packets, seed/script) — the 9.5 MB tape itself stays outside
the repo (`.scratch/`, not committed). The test decodes all 645 frames and re-encodes each to
identical bytes, including the real GAME_OVER (593-byte result packet), GAME_OVER_PLAYERS,
MISSIONDEF, MISSION_STAGE, TEAM_READY, STATIONS_UPDATE, DOCKED and BUCKET_STATUS frames and the
bots' inbound POSITIONREQ(39) frames.

**Ids the recording cannot reach** (with the reason):

| id | reason |
| --- | --- |
| 36 URLROOT | dead in native: zero senders exist; no producer at the baseline |
| 40 POSITIONREQ (S) | no leader-approval side-join occurred: all three bots were seated by the direct side-select drain before any pending-request broadcast could fire |
| 41 POSITIONACK | client-input message; the in-repo bots never send a leader accept/reject (no pending request existed — see 40) |
| 42 DELPOSITIONREQ | no request was cancelled/rejected/dropped in this run |
| 43 LOCK_LOBBY / 44 LOCK_SIDES / 47 FORCE_TEAM_READY / 68 SIDE_INACTIVE | client-input lobby-control messages; the rotation script performs no lobby moderation |
| 45 PLAYER_READY | client-input; the bots do not mark ready (the server relays only, and the aggregate auto-ready path emits TEAM_READY 46, which is captured) |
| 48 DOCKED (C) | client-input undock announce; the bots never dock/undock (the server's DOCKED 61 notify to NPCs is captured) |
| 51 CHANGE_TEAM_CIV / 52 AUTO_ACCEPT | client-input team-leader toggles; not scripted |
| 58 STATION_CAPTURE / 59 STATION_DESTROYED | no station changed hands or was destroyed (no combat in the rotation row) |
| 60 MONEY_CHANGE | no money movement occurred (side money stays 0; the economy rows emit PAYDAY 114/SET_MONEY 115, outside this range) |
| 64 BUCKET_DONATE / 67 PLAYER_DONATE | client-input donation messages; the bots do not donate (the server's BUCKET_STATUS 65 join-sync rows are captured) |

## 4. Negative controls

Twelve flipped field bytes, one per message family, each named by the production diagnostic:

```
id 37  MISSION_STAGE    stage              @4    bit0
id 39  POSITIONREQ      side_id            @4    bit0
id 43  LOCK_LOBBY       f_lock             @4    bit0
id 46  TEAM_READY       side_id            @4    bit0
id 51  CHANGE_TEAM_CIV  civ_id             @6    bit0
id 52  AUTO_ACCEPT      f_auto_accept      @6    bit0
id 57  STATIONS_UPDATE  bp_hull_fraction   @10   bit0   (inside the var blob; named via the
                                                          record fields laid over the blob address)
id 58  STATION_CAPTURE  sid_old            @6    bit0
id 60  MONEY_CHANGE     d_money            @4    bit0
id 61  DOCKED           station_id         @4    bit0
id 62  GAME_OVER        side_winner        @368  bit0
id 68  SIDE_INACTIVE    side_id            @4    bit0
```

Each must still decode, differ at exactly that (field, offset) by `describe_difference`, and the
decode→encode of the altered bytes must name the same field again. Twelve truncated tails (the same
ids) must refuse with the sheet's C# class+message. The C#-side controls
`38-missiondef-flipped-bitfield` (params bit 6 = `bAllowAlliedViz`, a modelled bit that survives
the round-trip) and `57-stations-update-flipped-fraction` are rows of the same sheet.

## 5. Accounting sheet

`docs/plans/rust-server/ledger/wire-accounting.csv` (157 rows, LF only):

```
$ python3 - <<'PY'
import csv, collections
rows = list(csv.DictReader(open("docs/plans/rust-server/ledger/wire-accounting.csv")))
print(len(rows), collections.Counter(r["rs_h08_status"] for r in rows))
PY
157 Counter({'pending H10+': 92, 'schema-proved': 57, 'frame-only': 8})
```

- ids 37–68 (the 25 coded ids) → `schema-proved` with the ids36_69 declaration + corpus-row
  evidence; no new status vocabulary.
- 36 URLROOT → stays `frame-only`: the declared `UrlRoot` shape (header + one raw var slot) has no
  C# codec — dead in native — exactly RS-H10's rule for POSTER (27); the row keeps
  `baseline_status=inactive` and names the reason in the evidence column.
- Every other row outside 36–69 is untouched (RS-H10's closures, RS-H09's 78/176, the pending
  RS-H13+ rows). The ledger `README.md` vocabulary note gained the RS-H12 sentence.

## 6. Performance note

Rust: `cargo run --release --example ids_36_69_bench -- 1000000` (thin LTO, 1 CGU). C#:
`schema-oracle --bench 200000`, Release build. Same host, one run each. The five measured ids are
the five most frequent of this range in the §3 recording (BUCKET_STATUS 1892, STATIONS_UPDATE 606,
MISSION_STAGE 18, MISSIONDEF 12, TEAM_READY 6 — tied with DOCKED 6, TEAM_READY taken).

| message | size | Rust encode | Rust decode | Rust alloc | C# encode | C# decode | C# alloc (enc/dec) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| BUCKET_STATUS (65) | 20 B | 1.1 ns | 6.1 ns | 0 | 71.5 ns | 41.9 ns | 80 / 32 B |
| STATIONS_UPDATE (57) | 16 B + blob | 2.3 ns | 9.4 ns | 0 | 108.8 ns | 88.2 ns | 96 / 128 B |
| MISSION_STAGE (37) | 8 B | 0.5 ns | 5.2 ns | 0 | 34.4 ns | 29.9 ns | 56 / 24 B |
| MISSIONDEF (38) | 864 B | 18.5 ns | 26.0 ns | 0 | 723.5 ns | 352.9 ns | 1456 / 1552 B |
| TEAM_READY (46) | 8 B | 0.6 ns | 1.5 ns | 0 | 27.7 ns | 35.8 ns | 56 / 24 B |

The Rust decode borrows the input (`Cow::Borrowed` for the blob items) and the record/array views
are iterators over the stored wire bytes, so no path allocates; `wire_alloc_36_69` proves it with a
sensitised counting allocator over 1,000 iterations of every family. MISSIONDEF's encode copies the
864-byte region and re-applies the C# encoder's two rewrites (`szDescription` zeroing,
`WriteFixedString`), hence its ~19 ns. The C# encoders allocate their result and the C# decoders
allocate the object graph (a `List`/arrays per record blob), as the production paths do.

## 7. Ledger and glossary

- `GLOSSARY.md` — one RS-H12 bullet naming the module, the oracle sheet, the both-direction replay
  fixture and its extractor, the tests, the benchmark and this report;
  `python3 tools/check-glossary-links.py` → `GLOSSARY.md link check OK (1509 distinct paths checked)`.
- `docs/plans/rust-server/ledger/changes.csv` — 8 rows with **`PENDING` in the commit column**: one
  classifier audit row plus seven owner-RS-H12 contract rows (declarations, MISSIONDEF embedded
  params/rosters, GAME_OVER/GAME_OVER_PLAYERS/STATIONS_UPDATE contracts, the oracle sheet +
  extractor, the runner `--capture-s2c` seam, the tests/measurement, the accounting close).

```
$ python3 tools/rs-oracle/classify_changes.py --from 9f6134f9 --to WORKTREE --audit-clean
PENDING,no watched path changed (21 file(s) outside the watched set),none,n/a (the diff intersects no contract path),n/a,none,RS-H01 catch-up,next review (<=2 working days),,,outstanding
$ grep -c "^PENDING," docs/plans/rust-server/ledger/changes.csv      # 8
$ grep -c "RS-H12"   docs/plans/rust-server/ledger/changes.csv      # 7
$ python3 tools/rs-oracle/classify_changes.py --from 9f6134f9 --to WORKTREE --audit-clean --check
outstanding=117 older-than=0 threshold_days=7
```

## Verification

All Rust commands run in `src/Allegiance.Server.Rust` with `CARGO_HOME=<worktree>/.scratch/cargo-home`
and, for the workspace runs, `TMPDIR=/tmp`.

```
$ cargo fmt --check --all                              # 19:49Z, exit 0 (clean after `cargo fmt --all`)
$ cargo clippy --workspace --all-targets --locked -- -D warnings
    Finished `dev` profile                                  # exit 0
$ TMPDIR=/tmp cargo test --workspace --locked --no-fail-fast   # 4 runs, 19:42:50 / 19:44:18 /
    # 19:45:44 / 19:47Z — every run: 26 `test result: ok` lines (24 targets + 2 doc-test suites),
    # 0 failed; wire_ids_36_69 4 passed, wire_alloc_36_69 1 passed, wire_ids_1_35 4 passed,
    # catalog_tables 8 passed (green with TMPDIR=/tmp), population 6 (the long target); exit 0
$ cargo test --locked --test wire_ids_36_69             # 3× alone: 4 passed each (19:48:54Z)
$ cargo test --locked --test wire_alloc_36_69           # 3× alone: 1 passed each (19:48:54Z)
$ cargo deny --locked check                             # cargo-deny not installed on this host
                                                       # ("error: no such command: `deny`")
```

C# / tools gate:

```
$ dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
Build succeeded.  0 Warning(s)  0 Error(s)                        # 1m 01.62s
$ MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 bash tools/build-tools.sh
build-tools: all 171 tool projects built                          # includes runner + schema-oracle
$ python3 tools/rs-oracle/bundles/check.py                        # RS-H06 bundle
bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match
$ python3 tools/rs-oracle/schema/check.py                         # RS-H08/H09/H10/H12 corpus drift
schema corpus clean: 4 file(s) match the shipped C# oracle
$ python3 tools/check-glossary-links.py
GLOSSARY.md link check OK (1509 distinct paths checked).
```

`docker compose config` was not run: no service, store, port, volume, env var or healthcheck changed
(this session adds no app and touches no `docker/` file). No C# production file changed, so no C#
class tests or fast-tier run were owed (the changed C# files are oracle/runner tooling).

Public-repo hygiene: no secrets, personal emails, absolute home paths (checked with `grep -rn
"/home/lane"` over every changed/added file — none), private IPs or private game data; the fixture
is 87,697 B (≤ 2 MB) and carries only in-repo relative config paths and digests. The 9.5 MB tape
and its stderr log stay outside the repo in `.scratch/`.

## Remaining deltas / notes

- ID 26 EXPORT is RS-H11; ids 70+ are RS-H13+; handlers/semantics/networking are later phases.
- MISSIONDEF's embedded `MissionParams` block is carried verbatim by the RS-H12 declaration; its
  typed field view is the RS-H14 `MISSIONPARAMS` (113) declaration. For a codec-faithful block
  (terminated strings, no unmodelled bits) the C# P853b stamp is byte-identical to the carried
  region — the sheet's MISSIONDEF round-trip rows prove it on the shipped samples; a future row
  with an unmodelled bitfield bit would need the RS-H14 declaration to match byte-for-byte.
- The runner's `--capture-s2c` keeps whole framed packets whose messages intersect 36..69 (the
  extractor filters per message); packets that also carry out-of-range fmids (e.g. JOINED_MISSION 95
  beside GAME_OVER) are kept intact so the replay proves the real framing.
- GAME_OVER's absent-item re-encode (`cb = 0` → `cb = 1`) and GAME_OVER_PLAYERS'/STATIONS_UPDATE's
  (`cb = 0` stays `0`) are different C# behaviours and are proved as separate sheet rows.
- No commits, pushes or stash; every change is in the working tree.