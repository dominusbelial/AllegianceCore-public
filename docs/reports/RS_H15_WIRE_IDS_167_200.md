# RS-H15 — Rust server port: wire messages IDs 167–200, both directions

Started: **2026-12-07T00:12:49Z** (`date`; this report file created immediately after the brief
read, and kept current). Finished: **2026-12-07T01:25:36Z** (`date -u`, after the final ledger/
glossary/changes verification; the gate re-runs after the last code edit are quoted below).
Base: master **0fc94701**. Oracle C# SHA: **85ec8623** (`tools/rs-oracle/manifest/manifest.json`).

Runs on **lane-mac** (pi, local Qwen4 model). Time cap 5 h (used ≈ 1.2 h). In parallel: codex
owns RS-H28 (`src/.../{net,transport}*`), hermes owns RS-H30 (`src/.../net/ws*`,
`tools/rs-ws-oracle/`) — neither lane's files were touched. Nothing committed, pushed or stashed —
every change is in the working tree of this worktree. Rust 1.95.0,
`CARGO_HOME=<worktree>/.scratch/cargo-home`, workspace tests with `TMPDIR=/tmp` (the
pre-existing `catalog_tables::plans-collation-directory` failure note in the brief; the test is
not edited — it is green with `TMPDIR=/tmp` here).

Sources read: `AGENTS.md`; `GLOSSARY.md` (Rust server port); `docs/plans/RUST_SERVER_PLAN.md`
§4–§6; `docs/plans/rust-server/hermes-task-sequence.md` §B intro and row RS-H15;
`docs/reports/RS_H08_PACKET_SCHEMA.md`, `RS_H09_COMPACT_PRIMITIVES.md`,
`RS_H10_WIRE_IDS_1_35.md`, `RS_H11_EXPORT_26.md`, `RS_H12_WIRE_IDS_36_69.md`,
`RS_H13_WIRE_IDS_70_112.md`, `RS_H14_WIRE_IDS_113_166.md` and their code (RS-H10/RS-H12 are the
template); `src/Allegiance.Core/Wire/{LightShipsUpdate,HeavyShipsUpdate,AsteroidsUpdate,
ViewClusterReply,BoardNack,BuildingEffectDestroyed,RequestMoney,ShipReset,RipcordRequest,
RipcordActivate,RipcordDenied,RipcordAborted,WarpBomb,Promote,CreateBuckets,RelaunchShip,
PingData,ReqPingData,ChangeAlliance,ChangeAlliances,AsteroidMined,HighlightCluster,ClusterInfo,
ServerShipUpdate,ExpandedPartData}.cs` and the helpers they call; `docs/plans/rust-server/ledger/
wire.csv` (the RS-H15 rows) and `wire-accounting.csv`; native `/srv/corpus/Allegiance/src/Inc/
Messages.h:886-1045` (read for every id, incl. the inactive 180/193 declarations).

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Declarations ids 167–200 (`wire/messages_167_200.rs`) | done | 26 `wire.csv` ids (175–200; 167–174 are not FedMessage ids): 24 `schema!`/`schema_record!` declarations + the hand-written yokes (LIGHT_SHIPS_UPDATE/ASTEROIDS_UPDATE blob pairs with the C# range-then-stride refusals, RELAUNCH_SHIP loadout-tail refusal reusing the RS-H10 `ExpandedPartData`, SHIP_RESET's 47 B record + cookie, CLUSTERINFO's `-1`-terminated arrays); 176 HEAVY_SHIPS_UPDATE is the RS-H09 `compact.rs` declaration, **reused not re-declared**; `wire_ids_167_200` sheet/catalog/layout tests and `wire_alloc_167_200` (0 heap allocations over 1,000 iterations of every family decode+encode); clippy `-D warnings` clean | 2026-12-07T00:20Z | 2026-12-07T00:55Z |
| 2. Per-ID oracle sheet | done | `tools/rs-oracle/schema/Ids167To200.cs` (extends the RS-H08 oracle; no new tool) → `corpus/schema-corpus.json` §`ids167_200`: **121 decode rows** over the 24 coded ids + the 2 shape-only inactive rows (37 accept, 83 `System.ArgumentException`, 1 `System.ArgumentOutOfRangeException`); `wire_ids_167_200::every_sheet_row_matches_the_csharp_outcome` compares outcome, class, message, decode values, re-encoded length/SHA-256 and the round-trip flag; `python3 tools/rs-oracle/schema/check.py` → `schema corpus clean: 4 file(s) match the shipped C# oracle` | 2026-12-07T00:35Z | 2026-12-07T01:10Z |
| 3. Real traffic replay | done | RS-H05b rotation recording (`v1/rotation.json`, seed 74004, 2,000 ticks, rotation 1) with the existing `runner record --capture-s2c --s2c-range 167-200` (no runner change needed — RS-H14 parameterised it); `extract_server_frames.py --lo 167 --hi 200` → `tests/Allegiance.Server.Rust.Tests/fixtures/wire-167-200-server-frames.json` (823,625 B, **3,618 distinct frames**, fmid 176/179/191/197/198/200, all s2c — the inbound tape carries no 167–200 fmid, reason per id in §3); `wire_ids_167_200::real_traffic_frames_decode_and_reencode_identically` decodes every frame and re-encodes to identical bytes | 2026-12-07T00:30Z | 2026-12-07T01:12Z |
| 4. Negative controls | done | `wire_ids_167_200::negative_controls_name_the_flipped_field_and_offset`: twenty-two flipped field bytes (ids 175–200 except the two header-only families — one per family) named by `schema::describe_difference` at the exact field and offset (the three blob-carrying families through the RS-H14 blob-overlay precedent), plus twenty-four truncated tails refusing with the sheet's C# class+message | 2026-12-07T00:58Z | 2026-12-07T01:11Z |
| 5. Accounting sheet | done | `docs/plans/rust-server/ledger/wire-accounting.csv`: 23 rows `pending H10+` → `schema-proved` with ids167_200 evidence + 176's RS-H09 evidence extended additively; 180/193 stay `frame-only` (declared shape, no C# codec, inactive kept marked); existing vocabulary only; LF only; 157 rows, 128 schema-proved / 8 frame-only / 21 pending | 2026-12-07T01:15Z | 2026-12-07T01:17Z |
| 6. Performance note | done | `cargo run --release --example ids_167_200_bench -- 1000000` and `schema-oracle --bench 200000` (Release): Rust 0 heap allocations (`wire_alloc_167_200`); the five most frequent ids of the recording (176:3593, 179:17, 198:4, 191:2, 197:1 — 200 ties 197 at 1 and is below the cut on id order) in §6 | 2026-12-07T01:18Z | 2026-12-07T01:22Z |
| 7. Ledger and glossary | done | `GLOSSARY.md` RS-H15 bullet (`python3 tools/check-glossary-links.py` OK, 1548 paths); 8 `changes.csv` rows with **`PENDING` in the commit column** (classifier audit row with task owner RS-H15 + 7 owner-RS-H15 contract rows); ledger `README.md` untouched (no new vocabulary) | 2026-12-07T01:19Z | 2026-12-07T01:24Z |

No C# production file changed (`src/Allegiance.Server/`, `src/Allegiance.Core/`, clients untouched
— only `tools/rs-oracle/schema` tooling and Rust/tests/docs), so no C# class tests or fast-tier run
were owed (the RS-H12/RS-H14 precedent); the light gate still ran (below).
`src/Allegiance.Server.Rust/src/{net,transport,data,world,tick}*`, `tools/rs-igc-oracle/`,
`tools/rs-ws-oracle/` and the other lanes' ownership were not touched. No new crate, no new
dependency (`Cargo.lock` unchanged). Shared files edited additively only: `wire.rs` (one module
line + doc sentence), `Cargo.toml` (two own `[[test]]` blocks), `tools/rs-oracle/schema/Program.cs`
(new section/sources/bench call), `tools/rs-oracle/schema/schema-oracle.csproj` (one `Compile`),
`wire-accounting.csv` (rows 175–200 only), `GLOSSARY.md` (new bullet), `changes.csv` (appended
rows). The runner and `extract_server_frames.py` were **not** changed — RS-H14's additive
`--s2c-range`/`--lo`/`--hi` flags cover this range as-is.

## What changed

New production module:

- `src/Allegiance.Server.Rust/src/wire/messages_167_200.rs` — every declaration of ids 167–200,
  the `CATALOG` row table (id / name / declared direction / inactive / size / C# and native
  citations, reusing RS-H10's `Direction`/`CatalogEntry`) and the hand-written yokes the plain
  engine cannot express (listed in §1). `#![forbid(unsafe_code)]` unchanged.

Tests, oracle, benchmark, tooling, docs:

- `tests/Allegiance.Server.Rust.Tests/wire_ids_167_200.rs` (4 tests: sheet/catalog/layout, every
  row, negative controls, real-traffic replay), `wire_alloc_167_200.rs` (1 test, own
  counting-allocator binary), `src/Allegiance.Server.Rust/Cargo.toml` (two `[[test]]` targets,
  only mine), `examples/ids_167_200_bench.rs` (offline benchmark; never starts a backend).
- `tests/Allegiance.Server.Rust.Tests/fixtures/wire-167-200-server-frames.json` (823,625 B, real
  server-outbound frames + tape/sidecar provenance; SHA-256
  `5d5866e2c15868eb9a2710da7a24f367ef7cd902f40f53909a10c55585e60928`).
- `tools/rs-oracle/schema/` — `Ids167To200.cs` (new, sheet + six-message bench), `Program.cs`
  (section wiring + 23 more hashed C# inputs), `schema-oracle.csproj` (one `Compile`), `corpus/`
  regenerated (schema-corpus.json SHA-256
  `0dab8654c3701904bd3448ff6136d5da63b0f9073f61bff6c0005c10d48f4541`).
- `docs/plans/rust-server/ledger/{wire-accounting.csv,changes.csv}`, `GLOSSARY.md`, this report.

## 1. Declarations

The frozen crosswalk carries 26 ids in 167–200 (`wire.csv` rows 175–200; ids 167–174 do not exist
in the native table — `Messages.h`, `FedMessageDumper.cs` — they are not FedMessage ids and carry
no row). 24 have C# codecs and are declared; 2 are inactive shape-only rows:

| id | message | declaration | shape / note |
| --- | --- | --- | --- |
| 175 | LIGHT_SHIPS_UPDATE | `LightShipsUpdate` + `LightShipUpdateRecord` | **hand-written**: 12 B fixed + two var blobs — the inactive-turret `ShipID` shorts (`CB_ITU_VARDATA`, `FedSrv.CPP:3984`) then `ServerLightShipUpdate` (`igc.h:2423-2429`, 8 B: id + `stateM` + four `char/127` axes) records. C# refusal order reproduced exactly (`LightShipsUpdate.cs:196-238`): envelope, then the inactive-turret blob (range, then the `sizeof(ShipID)=2` stride), then the light-ship blob (range, then the 8-byte stride). Mixed arrays (a negative ghost id between live ones) and both-empty/maximum rows are sheet rows; the decoded view borrows both blobs |
| 176 | HEAVY_SHIPS_UPDATE | `crate::wire::compact::HeavyShipsUpdate` (RS-H09) | **reused, not re-declared** — `HeavyShipUpdateRecord` (39 B) + `TurretUpdateRecord` (16 B) + the 36 B header with the viewer `timeReference`/`positionReference`. The oracle sheet re-proves it with an **arbitrary (non-origin) viewer** (`PositionReference = (1234.5, −678.25, 90.125)`), the empty message and both stride refusals |
| 177 | VIEW_CLUSTER | `ViewCluster` | 19 B (`Vector` position 4-aligned, `SectorID` short, 1-byte `Bool`); the C# refusal texts carry the `VIEW_CLUSTER_REPLY` envelope name |
| 178 | BOARD_NACK | `BoardNack` | 6 B (`sidRequestedParent`) |
| 179 | ASTEROIDS_UPDATE | `AsteroidsUpdate` + `AsteroidStateRecord` | **hand-written**: 8 B fixed + one var blob of `AsteroidState` records — the native `Messages.h:917-925` `#pragma pack(push, 1)` struct is **13 B** (the pack collapses the default-alignment 14; `appmsg.cpp:607-612` reads 13/element): id, `CompactOrientation` (raw qa/qx/qy/qz), raw `ore`, div-240 health `bpFraction` (the damage pool, not the ore fraction — `asteroidigc.h:172-174` vs `igc.h:4162`). Range-then-stride refusals per `AsteroidsUpdate.cs:227-259` |
| 180 | ASTEROID_DRAINED | `AsteroidDrained` | **inactive**: 8 B (`clusterID`, `asteroidID` — the live native declaration `Messages.h:930-933`); no C# codec, no production producer/consumer at the baseline |
| 181 | BUILDINGEFFECT_DESTROYED | `BuildingEffectDestroyed` | 6 B (`asteroidID`) |
| 182 | REQUEST_MONEY | `RequestMoney` | 12 B (`Money` i32 first, then `ShipID`/`HullID` shorts — default MSVC packing, no pads) |
| 183 | SHIP_RESET | `ShipReset` + `ServerShipUpdateRecord` | **hand-written**: the 47 B absolute `ServerShipUpdate` record (`ServerShipUpdate.cs:30-47`, `igc.h:2444-2460` — raw time/position instead of the viewer-relative deltas) at offset 4 with **no alignment pad**, then the `Cookie` byte (52 B). The record's own length check never fires because the envelope guarantees the 52 bytes |
| 184 | RIPCORD_REQUEST | `RipcordRequest` | 6 B (`sidRipcord`); the legacy **cancel** form (`NA` = -1, `RequestRipcord` `FedSrv.CPP:13319-13378`) is a sheet row |
| 185 | RIPCORD_ACTIVATE | `RipcordActivate` | 12 B (ship, anchor ObjectType/ObjectID, requested SectorID — four shorts) |
| 186 | RIPCORD_DENIED | `RipcordDenied` | 4 B, header only |
| 187 | RIPCORD_ABORTED | `RipcordAborted` | 6 B (`shipidRipcord`) |
| 188 | WARP_BOMB | `WarpBomb` | 12 B (`Time` uint, `WarpID`, `ExpendableTypeID`) |
| 189 | PROMOTE | `Promote` | 6 B (`shipidPromoted`) |
| 190 | PROMOTE (request) | `PromoteRequest` | 6 B (`Mount` char @4 + 1 alignment pad); the decoder sign-extends the byte so `NA` (-1) widens to -1 — the legacy NA form is a sheet row |
| 191 | CREATE_BUCKETS | `CreateBuckets` | 104 B = two `TechTreeBitMask` arrays (`TLargeBitMask<c_ttbMax>`, `c_ttbMax = 400` → 50 raw bytes each, `zlib/mask.h:351`) |
| 192 | RELAUNCH_SHIP | `RelaunchShip` | **hand-written**: 48 B fixed (the 4-aligned `sizeof(FMD_S_RELAUNCH_SHIP)`: var slot, ship/carrier ids, two Vectors, `CompactOrientation`, cookie, 3 pads) + the `loadout` blob = `ShipLoadout` (2 B hull) + `ExpandedPartData`×6 B (**reusing the RS-H10 record**, not re-declared). C# refusal order reproduced (`RelaunchShip.cs:135-180`): envelope, then the loadout stride (`loadout cb={cb} is not a ShipLoadout(2) + whole ExpandedPartData(6) tail`) **before** the fixed fields, then the blob span (the `Span.Slice` range refusal — the sheet's `ArgumentOutOfRangeException` row) |
| 193 | BANDWIDTH | `Bandwidth` | **inactive**: 4 B header framing — the native declaration is **commented out** (`Messages.h:999-1003`, "pkk May 6th: Disabled bandwidth patch", never compiled); per the brief only such ids are header-only. No C# codec |
| 194 | PINGDATA | `PingData` | 10 B (`ShipID`, `ping`, `loss`); the terminator marker (`shipID = -1`, `ping = 1`) is a sheet row |
| 195 | REQPINGDATA | `ReqPingData` | 4 B, header only |
| 196 | CHANGE_ALLIANCE | `ChangeAlliance` | 8 B (two `SideID` shorts); the `NA` clear form is a sheet row |
| 197 | CHANGE_ALLIANCES | `ChangeAlliances` | 10 B = `char Allies[c_cSidesMax]` (6 signed bytes, -1 = NA); `allies_signed()` is the C# `sbyte[]` view |
| 198 | ASTEROID_MINED | `AsteroidMined` | 9 B (`SectorID`, `AsteroidID`, div-240 `BytePercentage`) |
| 199 | HIGHLIGHT_CLUSTER | `HighlightCluster` | 7 B (`SectorID` short + 1-byte `bool` — the TELEPORT_ACK (102) sibling shape) |
| 200 | CLUSTERINFO | `ClusterInfo` | **hand-written**: 4204 B fixed — `SectorID[32]` clusterIDs (-1-terminated), `bool[32]` homeSectors (parallel by index, not terminated), `SectorID[1026]`×2 warp arrays (-1-terminated); `clusters()`/`warps()` walk **until** the terminator (the C# `break`), `from_lists` enforces the 31-cluster/1025-warp ceilings with the C# text |

Every fixed region is declared byte-explicitly (padding included) and `layout_covers` proves it in
the module unit test and the integration test; the allocation-free property is `wire_alloc_167_200`
(0 heap allocations over 1,000 iterations of every family's decode+encode, counter sensitised with
a plain `Vec` probe first). Arbitrary viewer origin is carried by 176's declared
`time_reference`/`position_reference` header (the sheet's typical row uses a non-origin viewer);
empty and mixed arrays are sheet rows for 175 (both-empty, mixed ids), 179 (empty), 192
(hull-only), 200 (empty vs max); the legacy ripcord form (184 `NA` cancel) and the compact wire
bytes (175/176/179's RS-H09 primitives — `ctrl`, `orient`, `vel`, `fractions`, `percent`) are
proved per row below.

Run output (item 1):

```
$ cargo build --locked                                   # after the declarations
    Finished `dev` profile [unoptimized + debuginfo] target(s) in 3.25s
$ cargo test --locked --lib messages_167_200             # the module's own layout/catalog tests
test wire::messages_167_200::tests::catalog_covers_the_wire_csv_rows_for_ids_167_to_200 ... ok
test wire::messages_167_200::tests::every_declared_fixed_region_covers_itself_exactly_once ... ok
test wire::messages_167_200::tests::record_strides_match_the_native_sizes ... ok
test result: ok. 3 passed; 0 failed
```

## 2. Per-ID oracle sheet

`schema-corpus.json` §`ids167_200` (generated only by the shipped C# codecs; corpus SHA-256
`0dab8654c3701904bd3448ff6136d5da63b0f9073f61bff6c0005c10d48f4541`):

- `catalog` — 26 rows (id, message, direction, inactive; 180/193 are the inactive rows).
- `messages` — 24 coded ids with the fixed/minimum size, the literal bytes and SHA-256; `shape` —
  ASTEROID_DRAINED (180, 8 B, the live native declaration) and BANDWIDTH (193, 4 B header
  framing), both `codec: null`.
- `decode` — **121 rows**: per id `typical`, `truncated`, `wrong-fmid`, `wrong-cbmsg` and (for the
  var-item ids 175/176/179/192) `bad-var` (`ib` patched to 0xFF00); family rows:
  `175-light-ships-update-empty` (both items `cb = 0`), `175-…-max` (**8190** light records —
  12 + 65520 = 65532, the largest under the ushort `cbmsg`),
  `175-…-bad-stride-inactive` (`cb = 3`), `175-…-bad-stride-light` (`cb = 9`),
  `175-…-bad-var-light` (the second slot), `176-heavy-ships-update-empty`,
  `176-…-bad-stride-turret` (`cb = 17`), `176-…-bad-stride-heavy` (`cb = 40`),
  `176-…-bad-var-heavy`, `179-asteroids-update-empty`, `179-…-max` (**5040** records —
  8 + 65520 = 65528), `179-…-bad-stride` (`cb = 14`), the legacy forms
  `184-ripcord-request-cancel-legacy` (`NA` = -1), `190-promote-request-na-legacy` (mount -1 →
  0xFF), `196-change-alliance-clear-legacy` (sideAlly NA), `192-relaunch-ship-no-parts`
  (`cb = 2`), `192-relaunch-ship-max` (**10914** parts — 48 + 2 + 65484 = 65534),
  `192-relaunch-ship-bad-stride` (`cb = 5`), `194-pingdata-terminator` (shipID -1, ping 1),
  `200-clusterinfo-empty` (terminators only) and `200-clusterinfo-max` (**31** clusters +
  **1025** warps — the array ceilings).
- Outcomes: **37 accept, 83 `System.ArgumentException`, 1 `System.ArgumentOutOfRangeException`**
  (the 192 `bad-var` row — the C# `Span.Slice` refusal) — every class+message the shipped decoder
  raises, compared literally by the Rust test.

Per-id row counts (all 121 compared): 175:10, 176:9, 177:4, 178:4, 179:8, 181:4, 182:4, 183:4,
184:5, 185:4, 186:4, 187:4, 188:4, 189:4, 190:5, 191:4, 192:8, 194:5, 195:4, 196:5, 197:4,
198:4, 199:4, 200:6.

"All-optional-absent"/empty applies to the ids that *have* a variable/optional part (175, 176,
179, 192, 200 — the empty/absent rows above); every other id has no optional member, so its
typical row *is* its all-absent row and the sheet does not duplicate it. "Maximum strings/arrays"
applies to the ids with a variable tail or array ceiling (175 max, 179 max, 192 max, 200 max);
the fixed cells (191's masks, 197's six allies, 200's arrays) are declared in full, so the typical
rows cover the field space. The max rows are compared by payload SHA-256 (not echoed back) plus
the re-encoded length/SHA-256; every other accepted row also compares the C# decode values key for
key (175's map carries the typed inactive ids and every light record's six wire bytes; 176's the
viewer scalars, counts and both blob hexes; 192's the hull, ids, both Vectors' bits, the compact
orientation hex and every part; 200's every cluster/warp entry) and the round-trip flag.

Run output (item 2):

```
$ python3 tools/rs-oracle/schema/check.py --write   # 01:10Z, after the sheet wiring
schema corpus: 3 messages, 14 decode rows, 11 packet rows, 103 EXPORT(26) rows, ...
wrote 4 file(s) to tools/rs-oracle/schema/corpus
$ python3 tools/rs-oracle/schema/check.py            # verify, after the last C# edit
schema corpus clean: 4 file(s) match the shipped C# oracle
$ cargo test --locked --test wire_ids_167_200
test every_sheet_row_matches_the_csharp_outcome ... ok   (121 rows: 37 accept + 84 refusals)
```

## 3. Real traffic replay

Provenance — the bytes are real, not synthesised. One RS-H05b config-boot record run, rotation row
(the same config/seed/script as RS-H12/RS-H14, with the RS-H14 `--s2c-range` flag; no runner or
extractor change was needed — the additive `--lo`/`--hi` flags already cover any range):

```
$ cd tools/rs-oracle/runner
$ ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork dotnet exec bin/Debug/net10.0/rs-oracle-runner.dll \
      record --config v1/rotation.json --seed 74004 --script rotation \
      --tape ../../../.scratch/tapes/rotation-167-200.alj --ticks 2000 \
      --capture-s2c --s2c-range 167-200
[rs-h05b] bots armed at tick 5
RECORDED 2000 9527090 {"ticks":2000,"tapeBytes":9527090,"arrivals":51,"joins":3,"leaves":3,
 "drainedReceives":45,...,"rotations":1}
```

The record side's `CaptureSendFrame` hook sits on the **existing P603 `_testSendCapture` seam**
(`Server.cs:364`, invoked from `PublishBytes` for every outbound packet; the runner already holds
the `Allegiance.Server` `InternalsVisibleTo` — no production code changed) and keeps the framed
`FedPacket.Pack` output whenever any message carries an fmid in the range: **6646 packets**,
distinct in-range messages {**176:3593, 179:17, 191:2, 197:1, 198:4, 200:1**}. The HEAVY_SHIPS_UPDATE
(176) frames are the periodic per-cluster ship-visibility sync the rotation run emits every tick
for the three seated peers; ASTEROIDS_UPDATE (179) is the per-side asteroid batch the cadence
re-raises; CREATE_BUCKETS (191) and CLUSTERINFO (200) are the join-sync tech-mask and map-graph
prefaces; CHANGE_ALLIANCES (197) is the alliance-normalisation broadcast; ASTEROID_MINED (198) is
the mining tick's ore report.

`extract_server_frames.py --lo 167 --hi 200 --fixture-schema rs-h15-server-frames/1` walks both
sources and keeps the distinct messages of ids 167–200 in either direction:

```
$ python3 tools/rs-oracle/schema/extract_server_frames.py .scratch/tapes/rotation-167-200.alj \
      tests/Allegiance.Server.Rust.Tests/fixtures/wire-167-200-server-frames.json \
      --lo 167 --hi 200 --fixture-schema rs-h15-server-frames/1
3618 distinct frames: [('s2c', 176), ('s2c', 179), ('s2c', 191), ('s2c', 197), ('s2c', 198),
 ('s2c', 200)]
```

The fixture carries provenance (journal format, oracle SHA `1.0.0+0fc947…`, config digest
`983c06dc…`, tape SHA-256 `be9c4e57…c7f7`, 45 inbound packets, 6646 s2c packets, seed/script,
range) — the 9.5 MB tape itself stays outside the repo (`.scratch/`, not committed). The test
decodes all 3,618 frames and re-encodes each to identical bytes, including the real
ship-visibility frames (every distinct HEAVY payload of the run), the asteroid batches, the
join-sync CREATE_BUCKETS/CLUSTERINFO prefaces, the alliance broadcast and the mining reports.

**Client→server direction**: the same run's inbound tape (45 `REC_PACKET` records) carries fmids
{1:3, 19:4, 23:35, 39:3} — **no fmid in 167–200**. The in-repo bots only send LOGONREQ(1),
VOTE(19), CHATMESSAGE(23) and POSITIONREQ(39); none of this range's input messages is scripted, so
the fixture is server→client only and the inbound direction is proved by the oracle sheet instead
(every refusal and decode outcome in §2). **Ids the recording cannot reach** (with the reason):

| id | reason |
| --- | --- |
| 167–174 | not FedMessage ids — no native `DEFINE_FEDMSG` exists for them (`Messages.h`, `FedMessageDumper.cs`); no row in `wire.csv` |
| 175 LIGHT_SHIPS_UPDATE (S) | the light tier was never populated in the run: the P659/P604 broadcast appends LIGHT into the coalesced frame only when the light tier is filled (stopped gunners / light-only entries, `Server.Broadcast.cs:3382`); this run's updates all travelled in HEAVY (176) |
| 177 VIEW_CLUSTER (S) | input-driven: the server answers a `VIEW_CLUSTER`(104) request (`Server.ShipCommands.cs:55`); the rotation script never sends one |
| 178 BOARD_NACK (S) | needs a refused `BoardShip` request (`Server.Docking.cs:2291`); no board attempt is scripted |
| 180 ASTEROID_DRAINED / 193 BANDWIDTH | inactive: dead in native — zero senders exist anywhere (180 no producer/consumer at the baseline; 193 commented out in native) |
| 181 BUILDINGEFFECT_DESTROYED (S) | needs an interrupted building effect (a builder dying mid-build, `Server.Docking.cs:1328`); no combat in the rotation row |
| 182 REQUEST_MONEY (C) | client-initiated; the bots never call `SendRequestMoney` |
| 183 SHIP_RESET (S) | needs a rejected client-claimed ship pose (`Server.Dispatch.cs:2723`); the bots' poses were accepted (no pose-flip in the rotation script) |
| 184–187 RIPCORD family | needs a `RIPCORD_REQUEST`(184); the rotation script never scripts a ripcord |
| 188 WARP_BOMB (S) | needs combat (a warp/aleph bombing, `Server.Combat.cs:949`); no combat in the rotation row |
| 189/190 PROMOTE pair | needs a turret-gunner promotion (`Server.ShipCommands.cs:350`); no turret children are scripted |
| 192 RELAUNCH_SHIP (S) | needs a ship relaunching off a carrier landing-bay (`Server.Docking.cs:1523`); no carrier landings occur |
| 194/195 REQPINGDATA/PINGDATA | client-initiated: the server answers a `REQPINGDATA`(195) with the PINGDATA roster (`Server.ShipCommands.cs:1049`); the bots never send one (the P200 feature test drives it separately) |
| 196 CHANGE_ALLIANCE (C) | client-initiated and owner-gated (`Server.Dispatch.cs:1849`); the rotation script never scripts an alliance edit — the server-side sibling 197 CHANGE_ALLIANCES fired on its own (the join side-normalisation broadcast) |
| 199 HIGHLIGHT_CLUSTER (C) | client-initiated pure relay (`Server.Dispatch.cs:853`); the bots never send one |

Run output (item 3):

```
$ cargo test --locked --test wire_ids_167_200 real_traffic
test real_traffic_frames_decode_and_reencode_identically ... ok   (3618 frames)
```

## 4. Negative controls

Twenty-two flipped field bytes, one per message family, each named by the production diagnostic
(`describe_difference` on the declared field table; the three blob-carrying families name their
record fields through the blob-address overlay — the RS-H14 RELOAD precedent):

```
id 175  LIGHT_SHIPS_UPDATE     ship_id             @18   bit0  (the first light record, blob overlay)
id 176  HEAVY_SHIPS_UPDATE     ship_id             @52   bit0  (the first heavy record, blob overlay)
id 177  VIEW_CLUSTER           cluster_id          @16   bit0
id 178  BOARD_NACK             sid_requested_parent @4   bit0
id 179  ASTEROIDS_UPDATE       asteroid_id         @8    bit0  (the first record, blob overlay)
id 181  BUILDINGEFFECT_DESTROYED asteroid_id       @4    bit0
id 182  REQUEST_MONEY          amount              @4    bit0
id 183  SHIP_RESET             ship_update         @4    bit0  (the record region)
id 184  RIPCORD_REQUEST        sid_ripcord         @4    bit0
id 185  RIPCORD_ACTIVATE       ot_ripcord          @6    bit0
id 187  RIPCORD_ABORTED        ship_id_ripcord     @4    bit0
id 188  WARP_BOMB              time_explosion      @4    bit0
id 189  PROMOTE                ship_id_promoted    @4    bit0
id 190  PROMOTE (request)      mount_id_promoted   @4    bit0
id 191  CREATE_BUCKETS         ttbm_developments   @4    bit0
id 192  RELAUNCH_SHIP          ship_id             @8    bit0
id 194  PINGDATA               ping                @6    bit0
id 196  CHANGE_ALLIANCE        side_ally           @6    bit0
id 197  CHANGE_ALLIANCES       allies              @4    bit0
id 198  ASTEROID_MINED         bp_ore_fraction     @8    bit0
id 199  HIGHLIGHT_CLUSTER      highlight           @6    bit0
id 200  CLUSTERINFO            cluster_ids         @4    bit0
```

(186 RIPCORD_DENIED and 195 REQPINGDATA are header-only — no field byte exists to flip; their
control is the sheet's `-truncated` row itself.) Each flip must still decode, differ at exactly
that (field, offset) by `describe_difference`, and the decode→encode of the altered bytes must name
the same field again. Twenty-four truncated tails (every coded id) must refuse with the sheet's
C# class+message. Run output (item 4):

```
$ cargo test --locked --test wire_ids_167_200 negative_controls
test negative_controls_name_the_flipped_field_and_offset ... ok
```

## 5. Accounting sheet

`docs/plans/rust-server/ledger/wire-accounting.csv` (157 rows, LF only):

```
$ python3 - <<'PY'
import csv, collections
rows = list(csv.DictReader(open("docs/plans/rust-server/ledger/wire-accounting.csv")))
print(len(rows), collections.Counter(r["rs_h08_status"] for r in rows))
print(collections.Counter(r["rs_h08_status"] for r in rows if r["owning_rs_h"]=="RS-H15"))
PY
157 Counter({'schema-proved': 128, 'pending H10+': 21, 'frame-only': 8})
Counter({'schema-proved': 24, 'frame-only': 2})
```

- ids 167–200's 23 newly-coded ids → `schema-proved` with the ids167_200 declaration + corpus-row
  evidence; 176's RS-H09 evidence gained the ids167_200 re-proof rows (additive); no new status
  vocabulary.
- 180 ASTEROID_DRAINED / 193 BANDWIDTH → stay `frame-only`: the declared shapes (180 the live
  native `Messages.h:930-933` declaration; 193 the minimal header framing because native comments
  it out) have no C# codec — dead in native — exactly RS-H14's rule for MUTE (117)/THREAT (131);
  the rows keep `baseline_status=inactive` and name the reason in the evidence column.
- Every other row outside 167–200 is untouched (RS-H10's closures, RS-H09's 78/176, RS-H11's 26,
  RS-H12's 36–69, RS-H13's 70–112, RS-H14's 113–166, the pending RS-H16+ rows). The 21 remaining
  `pending H10+` rows are the RS-H16 port extensions (204+).

## 6. Performance note

Rust: `cargo run --release --example ids_167_200_bench -- 1000000` (thin LTO, 1 CGU). C#:
`schema-oracle --bench 200000`, Release build. Same host, one run each. The five measured ids are
the five most frequent of this range in the §3 recording (HEAVY_SHIPS_UPDATE 3593 distinct frames,
ASTEROIDS_UPDATE 17, ASTEROID_MINED 4, CREATE_BUCKETS 2, CHANGE_ALLIANCES 1 — CLUSTERINFO ties
CHANGE_ALLIANCES at 1 and is below the cut on id order).

| message | size | Rust encode | Rust decode | Rust alloc | C# encode | C# decode | C# alloc (enc/dec) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| HEAVY_SHIPS_UPDATE (176) | 130 B | 11.6 ns | 9.1 ns | 0 | 845.0 ns | 337.5 ns | 928 / 600 B |
| ASTEROIDS_UPDATE (179) | 34 B | 2.3 ns | 9.9 ns | 0 | 93.7 ns | 113.5 ns | 144 / 192 B |
| ASTEROID_MINED (198) | 9 B | 0.7 ns | 5.5 ns | 0 | 20.0 ns | 34.3 ns | 64 / 24 B |
| CREATE_BUCKETS (191) | 104 B | 2.2 ns | 9.0 ns | 0 | 55.3 ns | 51.4 ns | 480 / 352 B |
| CHANGE_ALLIANCES (197) | 10 B | 0.6 ns | 1.8 ns | 0 | 104.0 ns | 92.7 ns | 200 / 88 B |

The Rust decode borrows the input (the blob-carrying messages are borrowed slices; CLUSTERINFO's
arrays are fixed-size copies into the struct) and the record/array views are iterators over the
stored wire bytes, so no path allocates; `wire_alloc_167_200` proves it with a sensitised counting
allocator over 1,000 iterations of every family. LIGHT_SHIPS_UPDATE (175, below the cut) shares
the same zero-allocation property. The C# encoders allocate their result and the C# decoders
allocate the message object graph (the record arrays), as the production paths do.

## 7. Ledger and glossary

- `GLOSSARY.md` — one RS-H15 bullet naming the module, the oracle sheet, the replay fixture and its
  extractor, the tests, the benchmark and this report;
  `python3 tools/check-glossary-links.py` → `GLOSSARY.md link check OK (1548 distinct paths
  checked)`.
- `docs/plans/rust-server/ledger/changes.csv` — 8 rows with **`PENDING` in the commit column**: the
  classifier audit row (task owner **RS-H15**, not `RS-H01 catch-up`, per the brief) plus seven
  owner-RS-H15 contract rows (declarations, the blob-carrying families, CLUSTERINFO, the oracle
  sheet, the replay fixture, the tests/measurement, the accounting close). Existing rows were not
  rewritten (append-only).

```
$ python3 tools/rs-oracle/classify_changes.py --from 0fc94701 --to WORKTREE --audit-clean
PENDING,no watched path changed (17 file(s) outside the watched set),none,n/a (the diff intersects no contract path),n/a,none,RS-H01 catch-up,next review (<=2 working days),,,outstanding
$ grep -c "^PENDING," docs/plans/rust-server/ledger/changes.csv      # 8
$ grep -c ",RS-H15,"   docs/plans/rust-server/ledger/changes.csv     # 8
$ python3 tools/rs-oracle/classify_changes.py --from 0fc94701 --to WORKTREE --audit-clean --check
outstanding=160 older-than=0 threshold_days=7
```

(The classifier's own audit row carries `RS-H01 catch-up` as its default owner; the brief assigns
this session's audit row to RS-H15, so the appended row's `task_owner` is RS-H15 — the raw
classifier output is quoted above for the record.)

## Verification

All Rust commands run in `src/Allegiance.Server.Rust` with `CARGO_HOME=<worktree>/.scratch/cargo-home`
and, for the workspace runs, `TMPDIR=/tmp`.

```
$ cargo fmt --check --all                              # exit 0 (clean after `cargo fmt --all`)
$ cargo clippy --workspace --all-targets --locked -- -D warnings
    Finished `dev` profile                                  # exit 0
$ TMPDIR=/tmp cargo test --workspace --locked --no-fail-fast   # 5 runs: 01:04:13 / 01:05:51 /
    # 01:07:27 / 01:12:32 / 01:14:10Z — every run: exit 0, every target `test result: ok`,
    # 165 passed / 0 failed over 37 targets (catalog_tables 8 passed green with TMPDIR=/tmp,
    # the pre-existing ext4-plancollation note in the brief; the test is not edited);
    # wire_ids_167_200 4 passed, wire_alloc_167_200 1 passed, wire_ids_113_166 4,
    # wire_ids_70_112, wire_ids_36_69 4, wire_ids_1_35 4, population 6 (the long target)
$ cargo test --locked --test wire_ids_167_200             # 3× alone: 4 passed each (01:14:18Z)
$ cargo test --locked --test wire_alloc_167_200           # 3× alone: 1 passed each (01:14:18Z)
$ cargo deny --locked check                             # cargo-deny not installed on this host
                                                       # ("error: no such command: `deny`")
```

C# / tools gate:

```
$ dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
Build succeeded.  0 Warning(s)  0 Error(s)                        # 1:01.22
$ MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 bash tools/build-tools.sh
build-tools: all 173 tool projects built                          # includes runner + schema-oracle
$ python3 tools/rs-oracle/bundles/check.py                        # RS-H06 bundle
bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match
$ python3 tools/rs-oracle/schema/check.py                         # RS-H08/H09/H10/H11/H12/H14/H15 corpus drift
schema corpus clean: 4 file(s) match the shipped C# oracle
$ python3 tools/check-glossary-links.py
GLOSSARY.md link check OK (1548 distinct paths checked).
```

No C# production file changed, so no C# class tests or fast-tier run were owed (the changed C#
files are oracle tooling). `docker compose config` was not run: no service, store, port, volume,
env var or healthcheck changed (this session adds no app and touches no `docker/` file).

Public-repo hygiene: no secrets, personal emails, absolute home paths (checked with a
`/home/...`-prefix grep plus email/private-IP patterns over every changed/added file — none),
private IPs or private game data; the fixture is 823,625 B (≤ 2 MB) and carries only in-repo
relative config paths and digests. The 9.5 MB tape and its sidecar stay outside the repo in
`.scratch/`.

## Remaining deltas / notes

- Ids 201+ are RS-H16; handlers/semantics/networking are later phases. The 21 remaining
  `pending H10+` accounting rows are all RS-H16 port extensions (204+).
- HEAVY_SHIPS_UPDATE (176) stays the RS-H09 `compact.rs` declaration — the brief's "reuse them, do
  not re-declare"; this session's sheet re-proves the same Rust code against the shipped C# codec
  (non-origin viewer, empty, both stride refusals).
- LIGHT_SHIPS_UPDATE (175) was recorded but never *emitted* by this run (the light tier was never
  populated — §3); its codec is proved by the sheet alone, like RS-H14's unreachable ids.
- The relaunch/asteroid blob paths reuse the RS-H10 `ExpandedPartData` record and the RS-H09
  compact primitives (`ctrl`/`orient`/`vel`/`fractions`/`percent`) — nothing was re-declared.
- CLUSTERINFO's `from_lists` ceilings (31 clusters / 1025 warps) carry the C# `InvalidOperationException`
  text but the port-only `SchemaError::Argument` class — the C# *encoder* refusal (C# allocates its
  own buffer there), not a decoder outcome; the sheet only tests decoder refusals.
- The runner and `extract_server_frames.py` were not touched: RS-H14's additive `--s2c-range` /
  `--lo` / `--hi` / `--fixture-schema` flags cover this range as-is; the bytes came from the P603
  `_testSendCapture` seam over the framed `FedPacket.Pack` output of a real C# server run (§3).
- No commits, pushes or stash; every change is in the working tree.