# RS-H14 — Rust server port: wire messages IDs 113–166, both directions

Started: **2026-12-06T20:48:42Z** (`date`; this report file created immediately after the brief
read, and kept current). Finished: **2026-12-06T22:11:50Z** (`date -u`, after the final ledger/
glossary/changes verification; the gate re-runs after the last code edit are quoted below).
Base: master **19ffd4a3**. Oracle C# SHA: **85ec8623** (`tools/rs-oracle/manifest/manifest.json`).

Runs on **lane-mac** (pi, local Qwen4 model). Time cap 5 h (used ≈ 3 h). In parallel: hermes owns
RS-H13 (`wire/messages_070_112*`, `Ids70To112*`) and codex owns RS-H27 (`src/.../{net,transport}*`)
— neither lane's files were touched. Nothing committed, pushed or stashed — every change is in the
working tree of this worktree. Rust 1.95.0, `CARGO_HOME=<worktree>/.scratch/cargo-home`,
workspace tests with `TMPDIR=/tmp` (the pre-existing `catalog_tables::plans-collation-directory`
failure note in the brief; the test is not edited — it is green with `TMPDIR=/tmp` here).

Sources read: `AGENTS.md`; `GLOSSARY.md` (Rust server port); `docs/plans/RUST_SERVER_PLAN.md`
§4–§6; `docs/plans/rust-server/hermes-task-sequence.md` §B intro and row RS-H14;
`docs/reports/RS_H08_PACKET_SCHEMA.md`, `RS_H09_COMPACT_PRIMITIVES.md`, `RS_H10_WIRE_IDS_1_35.md`,
`RS_H11_EXPORT_26.md`, `RS_H12_WIRE_IDS_36_69.md` and their code (RS-H10/RS-H12 are the template);
`src/Allegiance.Core/Wire/{MissionParamsMsg,Payday,SetMoney,AutoDonateUpdate,SetTeamLeader,
SetMissionOwner,QuitMission,QuitSide,QuitSideReason,JoinSide,EnterGame,Reload,GameState,GainFlag,
StartGame,AcquireTreasure,TreasureAck,AddPart,EnterLifepod,PartData,ZtsBlob,FedMessageHeader,
FedMessageDumper,NotSupportedFedMsgs,MissionDef}.cs`; `docs/plans/rust-server/ledger/wire.csv`
(the RS-H14 rows); `docs/LOBBY_SOCIAL_NA_FINDINGS_P129.md` and `docs/parity/p868-na-audit.csv`
(the inactive rows); native `Messages.h` line citations as quoted by those C# files (the native
tree is not vendored in this repository — see §1 for the 122/131 consequence; **merge review
  correction:** the native tree is mounted read-only at `/srv/corpus/Allegiance` on every lane, and
  it does carry 122's layout — see the §1 row).

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Declarations ids 113–166 (`wire/messages_113_166.rs`) | done | 21 `wire.csv` ids declared: 18 `schema!`/`schema_record!` declarations + the hand-written yokes (MISSIONPARAMS exact-length envelope / `WriteFixedString` / `decode_params`, RELOAD stride+span refusals, the three inactive shape rows); `wire_ids_113_166` sheet/catalog/layout tests and `wire_alloc_113_166` (0 heap allocations over 1,000 iterations of every family decode+encode); clippy `-D warnings` clean; MISSIONDEF embedded block round trip green | 2026-12-06T21:00Z | 2026-12-06T21:40Z |
| 2. Per-ID oracle sheet | done | `tools/rs-oracle/schema/Ids113To166.cs` (extends the RS-H08 oracle; no new tool) → `corpus/schema-corpus.json` §`ids113_166`: **83 decode rows** over 18 coded ids + the 3 shape-only inactive rows (25 accept, 56 `System.ArgumentException`, 2 `System.ArgumentOutOfRangeException`); `wire_ids_113_166::every_sheet_row_matches_the_csharp_outcome` compares outcome, class, message, decode values, re-encoded length/SHA-256 and the round-trip flag; `python3 tools/rs-oracle/schema/check.py` → `schema corpus clean: 4 file(s) match the shipped C# oracle` | 2026-12-06T21:15Z | 2026-12-06T22:00Z |
| 3. Real traffic replay | done | RS-H05b rotation recording (`v1/rotation.json`, seed 74004, 2,000 ticks, rotation 1) with the additive `runner record --capture-s2c --s2c-range 113-166`; `extract_server_frames.py --lo 113 --hi 166` → `tests/Allegiance.Server.Rust.Tests/fixtures/wire-113-166-server-frames.json` (2,735 B, **18 distinct frames**, fmid 114/115/121/123/125/128/155, all s2c — the inbound tape carries no 113–166 fmid, reason per id in §3); `wire_ids_113_166::real_traffic_frames_decode_and_reencode_identically` decodes every frame and re-encodes to identical bytes | 2026-12-06T21:35Z | 2026-12-06T21:56Z |
| 4. Negative controls | done | `wire_ids_113_166::negative_controls_name_the_flipped_field_and_offset`: sixteen flipped field bytes (ids 113, 114, 115, 116, 121, 123, 124, 125, 126, 129, 155, 156, 162, 163, 164, 166 — one per family) named by `schema::describe_difference` at the exact field and offset, plus eighteen truncated tails refusing with the sheet's C# class+message; the sheet also carries the C#-side `113-missionparams-flipped-bitfield` row | 2026-12-06T21:41Z | 2026-12-06T21:56Z |
| 5. Accounting sheet | done | `docs/plans/rust-server/ledger/wire-accounting.csv`: 18 rows `pending H10+` → `schema-proved` with ids113_166 evidence; 117/122/131 stay `frame-only` (declared shape, no C# codec, inactive kept marked); existing vocabulary only; LF only; 157 rows, 76 schema-proved / 8 frame-only / 73 pending | 2026-12-06T21:42Z | 2026-12-06T21:47Z |
| 6. Performance note | done | `cargo run --release --example ids_113_166_bench -- 1000000` and `schema-oracle --bench 200000` (Release): Rust 0 heap allocations (`wire_alloc_113_166`); the five most frequent ids of the recording (115:6, 121:4, 114:2, 123:2, 125:2 — 128:1 and 155:1 below the cut) in §6 | 2026-12-06T21:57Z | 2026-12-06T22:03Z |
| 7. Ledger and glossary | done | `GLOSSARY.md` RS-H14 bullet (`python3 tools/check-glossary-links.py` OK, 1528 paths); 8 `changes.csv` rows with **`PENDING` in the commit column** (classifier audit row with task owner RS-H14 + 7 owner-RS-H14 contract rows); ledger `README.md` accounting-vocabulary note | 2026-12-06T21:43Z | 2026-12-06T21:52Z |

No C# production file changed (`src/Allegiance.Server/`, `src/Allegiance.Core/`, clients untouched —
only `tools/rs-oracle/{schema,runner}` tooling and Rust/tests/docs), so no C# class tests or
fast-tier run were owed (the RS-H12 precedent); the light gate still ran (below).
`src/Allegiance.Server.Rust/src/{net,transport,data,world,tick}*`, `tools/rs-igc-oracle/` and the
other lanes' ownership (`wire/messages_070_112*`, `Ids70To112*`, `wire/export*`, `Export*`) were not
touched. No new crate, no new dependency (`Cargo.lock` unchanged). Shared files edited additively
only: `wire.rs` (one module line + doc sentence), `Cargo.toml` (two own `[[test]]` blocks),
`tools/rs-oracle/schema/Program.cs` (new section/sources/bench call),
`tools/rs-oracle/schema/schema-oracle.csproj` (one `Compile`),
`tools/rs-oracle/runner/{Program.cs,Scenario.cs}` (additive `--s2c-range`, default range unchanged),
`tools/rs-oracle/schema/extract_server_frames.py` (additive `--lo/--hi/--fixture-schema`, defaults
unchanged), `wire-accounting.csv` (rows 113–166 only), `GLOSSARY.md` (new bullet), `changes.csv`
(appended rows), ledger `README.md` (one sentence).

## What changed

New production module:

- `src/Allegiance.Server.Rust/src/wire/messages_113_166.rs` — every declaration of ids 113–166,
  the `CATALOG` row table (id / name / declared direction / inactive / size / C# and native
  citations, reusing RS-H10's `Direction`/`CatalogEntry`) and the hand-written yokes the plain
  engine cannot express (listed in §1). `#![forbid(unsafe_code)]` unchanged.

Tests, oracle, benchmark, tooling, docs:

- `tests/Allegiance.Server.Rust.Tests/wire_ids_113_166.rs` (5 tests: sheet/catalog/layout, every
  row, the MISSIONDEF embedded-block round trip, negative controls, real-traffic replay),
  `wire_alloc_113_166.rs` (1 test, own counting-allocator binary),
  `src/Allegiance.Server.Rust/Cargo.toml` (two `[[test]]` targets, only mine),
  `examples/ids_113_166_bench.rs` (offline benchmark; never starts a backend).
- `tests/Allegiance.Server.Rust.Tests/fixtures/wire-113-166-server-frames.json` (2,735 B, real
  server-outbound frames + tape/sidecar provenance; SHA-256
  `b674739935db95f2268cba85cf292e6570eb64399b5db72f32d1ec95d9a7ce5c`).
- `tools/rs-oracle/schema/` — `Ids113To166.cs` (new, sheet + five-message bench), `Program.cs`
  (section wiring + 19 more hashed C# inputs), `schema-oracle.csproj` (one `Compile`),
  `extract_server_frames.py` (additive `--lo/--hi/--fixture-schema`), `corpus/` regenerated.
- `tools/rs-oracle/runner/` — `Scenario.cs` (`ScenarioOptions.CaptureSendFrameRange`, default
  `(36, 69)`) and `Program.cs` (`--s2c-range LO-HI` flag; the sidecar gains an additive `range`
  key). The runner already holds the `Allegiance.Server` `InternalsVisibleTo`, so **no production
  seam was added**.
- `docs/plans/rust-server/ledger/{wire-accounting.csv,changes.csv,README.md}`, `GLOSSARY.md`, this
  report.

## 1. Declarations

The frozen crosswalk carries 21 ids in 113–166 (`wire.csv` rows; ids 118–120, 127, 130, 132–154,
158–161 and 165 are not FedMessage ids — `FedMessageDumper.cs:14-76`, `Messages.h`). 18 have C#
codecs and are declared; 3 are inactive shape-only rows:

| id | message | declaration | shape / note |
| --- | --- | --- | --- |
| 113 | MISSIONPARAMS | `MissionParams` + `MissionParamsBody` | **hand-written**: the C# decoder requires *exactly* 256 bytes and compares `cbmsg` against the fixed size (`MissionParamsMsg.cs:348-355`); the encoder rewrites the four `char` arrays through `WriteFixedString` (content capped at capacity−1, one NUL, zero fill). Every cell is declared: the 36 `bool:1` bit indices as named constants (`igc.h:1122-1157` order), the sentinel/`Reset` defaults and money values as constants (`MissionParamsMsg.cs:150-186`: `tsi* = 1`, `FStartingMoney = 1`, `iLives = 0x7fff` unlimited, rank bounds −1/1000, imbalance 1, the asteroid/treasure/mineable/special defaults, the per-team cells, `nTotalMaxPlayersPerGame = 0x7fff`, `MONEY_MULTIPLIER_MAX = 9`), `rgCivID[6]` and the six goal shorts. `MissionParams::decode_params` decodes the bare 252-byte block MISSIONDEF embeds at its offset 4 by synthesizing the header (the `MissionParamsMsg.DecodeParams` path) — **closing the RS-H12 deferral**: `wire_ids_113_166::missiondef_embedded_block_decodes_through_missionparams` decodes the RS-H12 MISSIONDEF(38) typical frame's embedded block through it, checks the declared cells and re-encodes it **byte-identically** (run output below) |
| 114 | PAYDAY | `Payday` | 8 B (`d_money`) |
| 115 | SET_MONEY | `SetMoney` | 12 B (money, ship id, 2 tail pad) |
| 116 | AUTODONATE | `AutoDonateUpdate` | 12 B; envelope name `AUTODONATE(S)` (both C# refusal texts carry the marker) |
| 117 | MUTE | `Mute` | **inactive**: 8 B (`ship_id`, `b_mute`, 1 tail pad) — the P129-verified `Messages.h:762-765` declaration (`docs/LOBBY_SOCIAL_NA_FINDINGS_P129.md`); dead in native, no C# codec |
| 121 | SET_TEAM_LEADER | `SetTeamLeader` | 8 B (side id, ship id) |
| 122 | SET_TEAM_INVESTOR | `SetTeamInvestor` | **inactive**: 8 B (side id, ship id). Declaration-only in native (`Messages.h:774-779`: `SideID sideID; ShipID shipID;`; `NotSupportedFedMsgs.cs`; p868 fedmsg::122); the accounting row stays `frame-only`. *Merge review correction: the lane declared a 4 B header-only shape believing the native tree unavailable; Claude set the native layout at merge.* |
| 123 | SET_MISSION_OWNER | `SetMissionOwner` | 8 B (side id, ship id) |
| 124 | QUIT_MISSION | `QuitMission` | 16 B + CB_ZTS blob (`zts` kind: the C# encoder *always* writes the blob, so an absent item (`cb = 0`) re-encodes as `cb = 1` — the engine reproduces exactly that) |
| 125 | JOIN_SIDE | `JoinSide` | 8 B (side id, ship id) |
| 126 | QUIT_SIDE | `QuitSide` | 16 B + CB_ZTS blob (the `QuitMission` shape) |
| 128 | ENTER_GAME | `EnterGame` | 4 B, header only |
| 129 | RELOAD | `Reload` + `ReloadBody` + `ReloadDataEntry` | **hand-written** refusals in C# order: stride first (`RELOAD cbReloads={cb} is not a whole number of ReloadData(4-byte) entries`), then span (`RELOAD entries [ib={ib}, cb={cb}] exceed buffer {n}`); the 4-byte `ReloadData` record (amount short, signed-char mount, align pad) is a `schema_record!`; the codec accepts any whole entry count — the handler's `[1, 5]` gate (`FedSrv.CPP:6523`) is not the layout's |
| 131 | THREAT | `Threat` | **inactive**: 4 B header framing — the native declaration is commented out (`Messages.h:847-852`, never compiled; p868 fedmsg::131) |
| 155 | GAME_STATE | `GameState` | 28 B (four `c_cSidesMax`(6) byte arrays) |
| 156 | GAIN_FLAG | `GainFlag` | 12 B (two shorts, bool, pad, part id; `NA = -1` constant) |
| 157 | START_GAME | `StartGame` | 4 B, header only |
| 162 | ACQUIRE_TREASURE | `AcquireTreasure` | 10 B (code, pad, id, amount) |
| 163 | TREASURE_ACK | `TreasureAck` | 6 B (mount, pad; `MOUNT_NA = 0xFA` constant) |
| 164 | ADD_PART | `AddPart` | 12 B (ship id + the 5 B observer `PartData` + pad; `mount_id` is the C# `byte`) |
| 166 | ENTER_LIFEPOD | `EnterLifepod` | 6 B (ship id) |

Every fixed region is declared byte-explicitly (padding included) and `layout_covers` proves it in
the module unit test and the integration test; the allocation-free property is `wire_alloc_113_166`
(0 heap allocations over 1,000 iterations of every family's decode+encode, counter sensitised with
a plain `Vec` probe first). MISSIONPARAMS carries the full 2-side/6-side split through its declared
per-side cells (`rgCivID[6]`, the goal shorts); the sheet's typical row fills all six civ ids and
the maximum-strings row caps every `char` array at capacity−1.

Run output (item 1):

```
$ cargo build --locked                                   # after the declarations
    Finished `dev` profile [unoptimized + debuginfo] target(s) in 8.24s
$ cargo test --locked --lib messages_113_166             # the module's own layout/catalog tests
test wire::messages_113_166::tests::catalog_covers_the_wire_csv_rows_for_ids_113_to_166 ... ok
test wire::messages_113_166::tests::every_declared_fixed_region_covers_itself_exactly_once ... ok
test result: ok. 2 passed; 0 failed
```

The embedded-block round trip (item 1's MISSIONDEF requirement):

```
$ cargo test --locked --test wire_ids_113_166 missiondef_embedded
test missiondef_embedded_block_decodes_through_missionparams ... ok
```

(The test slices the RS-H12 `38-missiondef-typical` frame's bytes `[4..256]`, decodes them through
`MissionParams::decode_params`, checks the declared cells — `PCore001`, `verIGCcore 990051329`,
`iLives 0x7fff`, `nTeams 2`, civ ids `[1,3,0,0,0,0]`, rank bounds −1/1000, total-max 0x7fff, the
money/game-length float bits — asserts the framed and bare-block decodes agree, and re-encodes the
typed view back to the identical 252 bytes. A 251-byte block refuses with the C# `DecodeParams`
text.)

## 2. Per-ID oracle sheet

`schema-corpus.json` §`ids113_166` (generated only by the shipped C# codecs; corpus SHA-256
`647927251c38bc92352b9bb08ac36fd4a25305ae14e04e7508231cb33ca756f6`):

- `catalog` — 21 rows (id, message, direction, inactive; 117/122/131 are the inactive rows).
- `messages` — 18 coded ids with the fixed/minimum size, the literal bytes and SHA-256; `shape` —
  MUTE (117, 8 B, the P129-verified declaration), SET_TEAM_INVESTOR (122, 4 B) and THREAT (131,
  4 B), all `codec: null`.
- `decode` — **83 rows**: per id `typical`, `truncated`, `wrong-fmid`, `wrong-cbmsg` and (for the
  var-item ids 124/126/129) `bad-var` (`ib` patched to 0xFF00); family rows:
  `113-missionparams-max-strings` (64/12/12/16-char strings — capacity−1 each),
  `113-missionparams-flipped-bitfield` (params bit 6 = `bAllowAlliedViz`, toggled off a set bit;
  a modelled bit that survives the round trip), `124-quit-mission-absent` (hand-crafted `cb = 0`;
  re-encodes as `cb = 1`, `round_trip_equal: false`), `124-quit-mission-max` (**65,518**-char
  reason → 65,535 B, the largest message the ushort `cbmsg` carries), `126-quit-side-absent`,
  `129-reload-empty` (`cb = 0`), `129-reload-max` (**16,381** records — the largest whole-entry
  count under the ushort `cbmsg`: 10 + 16381×4 = 65,534), `129-reload-bad-stride` (`cb = 7`).
- Outcomes: **25 accept, 56 `System.ArgumentException`, 2 `System.ArgumentOutOfRangeException`**
  (the two quit-message `bad-var` rows — the C# `Span.Slice` refusal) — every class+message the
  shipped decoder raises, compared literally by the Rust test.

Per-id row counts (all 83 compared): 113:6, 114:4, 115:4, 116:4, 121:4, 123:4, 124:7, 125:4,
126:6, 128:4, 129:8, 155:4, 156:4, 157:4, 162:4, 163:4, 164:4, 166:4.

"All-optional-absent" applies to the three ids that *have* an optional/variable part (124, 126,
129 — the absent/empty rows above); every other id has no optional member, so its typical row *is*
its all-absent row and the sheet does not duplicate it. "Maximum strings/arrays" applies to the ids
with a variable tail or fixed char arrays (113 max-strings, 124 max, 129 max); the MISSIONPARAMS
fixed cells are declared in full, so its typical row covers the field space. The max rows are
compared by payload SHA-256 (not echoed back) plus the re-encoded length/SHA-256; every other
accepted row also compares the C# decode values key for key (113's map carries all 57 decoded
cells including the 36-bit array) and the round-trip flag.

Run output (item 2):

```
$ python3 tools/rs-oracle/schema/check.py --write   # 21:23:53Z, after the sheet wiring
schema corpus: 3 messages, 14 decode rows, 11 packet rows, 103 EXPORT(26) rows, ...
wrote 4 file(s) to tools/rs-oracle/schema/corpus
$ python3 tools/rs-oracle/schema/check.py            # verify, after the last C# edit
schema corpus clean: 4 file(s) match the shipped C# oracle
$ cargo test --locked --test wire_ids_113_166
test every_sheet_row_matches_the_csharp_outcome ... ok   (83 rows: 25 accept + 58 refusals)
```

## 3. Real traffic replay

Provenance — the bytes are real, not synthesised. One RS-H05b config-boot record run, rotation row
(the same config/seed/script as RS-H12, with the additive range flag):

```
$ cd tools/rs-oracle/runner
$ ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork dotnet exec bin/Debug/net10.0/rs-oracle-runner.dll \
      record --config v1/rotation.json --seed 74004 --script rotation \
      --tape ../../../.scratch/tapes/rotation.alj --ticks 2000 \
      --capture-s2c --s2c-range 113-166
[join] ship 8098 -> side 0: JOIN_SIDE(125) whole-mission to 0 peer(s)
[lead] side 0 new team leader ship 8098: SET_TEAM_LEADER(121) whole-mission to 0 peer(s)
[own] side 0 new mission owner ship 8098: SET_MISSION_OWNER(123) whole-mission to 0 peer(s)
[setmoney] peer 1 'rs-h05b-0' -> SET_MONEY(115) money=0 shipID=8098
[payday] side 0 'Alpha' -> PAYDAY(114) delta=9200 balance=0
[entergame] mission start -> ENTER_GAME(128) whole-mission to 3 peer(s)
RECORDED 2000 9526784 {"ticks":2000,...,"rotations":1}
```

The record side's `CaptureSendFrame` hook sits on the **existing P603 `_testSendCapture` seam**
(`Server.cs:364`, invoked from `PublishBytes` for every outbound packet; the runner already holds
the `Allegiance.Server` `InternalsVisibleTo` — no production code changed) and keeps the framed
`FedPacket.Pack` output whenever any message carries an fmid in the (now parameterised) range:
**34 packets**, message fmids {**114:6, 115:6, 121:12, 123:6, 125:3, 128:6, 155:6**}. The GAME_STATE
(155) frame is the conquest/territory recompute the mission raises after its side recompute (the
same P191 seam RS-H12's range notes).

`extract_server_frames.py --lo 113 --hi 166 --fixture-schema rs-h14-server-frames/1` walks both
sources and keeps the distinct messages of ids 113–166 in either direction:

```
$ python3 tools/rs-oracle/schema/extract_server_frames.py .scratch/tapes/rotation.alj \
      tests/Allegiance.Server.Rust.Tests/fixtures/wire-113-166-server-frames.json \
      --lo 113 --hi 166 --fixture-schema rs-h14-server-frames/1
18 distinct frames: [('s2c', 114), ('s2c', 115), ('s2c', 121), ('s2c', 123), ('s2c', 125),
 ('s2c', 128), ('s2c', 155)]
```

The fixture carries provenance (journal format, oracle SHA, config digest `983c06dc…`, tape
SHA-256 `b6816bcf…0e1ac1`, 45 inbound packets, 34 s2c packets, seed/script, range) — the 9.5 MB
tape itself stays outside the repo (`.scratch/`, not committed). The test decodes all 18 frames and
re-encodes each to identical bytes, including the real SET_MONEY join-sync frames, the
SET_TEAM_LEADER/SET_MISSION_OWNER/JOIN_SIDE join broadcasts, the PAYDAY payroll frames, the
ENTER_GAME start frames and the GAME_STATE recompute frame.

**Client→server direction**: the same run's inbound tape (45 `REC_PACKET` records) carries fmids
{1:3, 19:4, 23:35, 39:3} — **no fmid in 113–166**. The in-repo bots only send LOGONREQ(1),
VOTE(19), CHATMESSAGE(23) and POSITIONREQ(39); none of this range's input messages is scripted, so
the fixture is server→client only and the inbound direction is proved by the oracle sheet instead
(every refusal and decode outcome in §2). **Ids the recording cannot reach** (with the reason):

| id | reason |
| --- | --- |
| 113 MISSIONPARAMS (C) | input; the rotation script never scripts a mission-owner game-settings edit (the server only accepts it from the owner while `STAGE_NOTSTARTED`, `FedSrv.CPP:7518-7597`) |
| 116 AUTODONATE (S) | no auto-donate relationship is set in the run: the bots never call `SetAutoDonate` (`fsship.cpp:1343-1352`) and no donation occurs |
| 117 MUTE / 122 SET_TEAM_INVESTOR / 131 THREAT | inactive: dead in native — zero senders exist anywhere (`NotSupportedFedMsgs.cs`, P129, p868 audit) |
| 124 QUIT_MISSION | the three peers were torn down by abrupt EOF at recorder disposal (`[conn-drop] ... reason=ReadErrorOrEof`); no voluntary quit or link-dead broadcast fired inside the recorded window, so no QUIT_MISSION packet was emitted |
| 126 QUIT_SIDE | no side switch occurred (the rotation script keeps every peer on its chosen side) |
| 129 RELOAD | no cargo reload occurred: the bots never reload (the server's sector-wide echo requires a client reload frame first) |
| 156 GAIN_FLAG | no flag capture or secure occurred (no combat, no flag goals in the rotation row) |
| 157 START_GAME | input; the rotation script uses the ready-up auto-start, never the manual owner trigger (`FedSrv.CPP:7597-7621`) |
| 162 ACQUIRE_TREASURE / 163 TREASURE_ACK / 164 ADD_PART | no treasure pickup occurred: TREASURE_SETS(89) is advertised but nothing is picked up, so no part-treasure offer, ack or sector-wide ADD_PART exists |
| 166 ENTER_LIFEPOD | no ship death occurred (no combat in the rotation row) |

Run output (item 3):

```
$ cargo test --locked --test wire_ids_113_166 real_traffic
test real_traffic_frames_decode_and_reencode_identically ... ok
```

## 4. Negative controls

Sixteen flipped field bytes, one per message family, each named by the production diagnostic
(`describe_difference` on the declared field table):

```
id 113  MISSIONPARAMS      bool_bitfields      @112  bit6   (bAllowAlliedViz, toggled off)
id 114  PAYDAY             d_money             @4    bit0
id 115  SET_MONEY          money               @4    bit0
id 116  AUTODONATE         sid_donate_by       @4    bit0
id 121  SET_TEAM_LEADER    side_id             @4    bit0
id 123  SET_MISSION_OWNER  ship_id             @6    bit0
id 124  QUIT_MISSION       ship_id             @8    bit0
id 125  JOIN_SIDE          side_id             @4    bit0
id 126  QUIT_SIDE          reason              @12   bit0
id 129  RELOAD             ship_id             @8    bit0   (the record fields also name the
                                                              blob bytes — mount @12 checked)
id 155  GAME_STATE         conquest            @4    bit0
id 156  GAIN_FLAG          sideid_flag         @4    bit0
id 162  ACQUIRE_TREASURE   treasure_code       @4    bit0
id 163  TREASURE_ACK       mount_id            @4    bit0
id 164  ADD_PART           mount_id            @10   bit0
id 166  ENTER_LIFEPOD      ship_id             @4    bit0
```

Each must still decode, differ at exactly that (field, offset) by `describe_difference`, and the
decode→encode of the altered bytes must name the same field again. Eighteen truncated tails (the
coded ids, including the header-only ENTER_GAME/START_GAME whose control is the `cbmsg` refusal)
must refuse with the sheet's C# class+message. The C#-side control `113-missionparams-flipped-
bitfield` is a row of the same sheet. Run output (item 4):

```
$ cargo test --locked --test wire_ids_113_166 negative_controls
test negative_controls_name_the_flipped_field_and_offset ... ok
```

## 5. Accounting sheet

`docs/plans/rust-server/ledger/wire-accounting.csv` (157 rows, LF only):

```
$ python3 - <<'PY'
import csv, collections
rows = list(csv.DictReader(open("docs/plans/rust-server/ledger/wire-accounting.csv")))
print(len(rows), collections.Counter(r["rs_h08_status"] for r in rows))
PY
157 Counter({'schema-proved': 76, 'pending H10+': 73, 'frame-only': 8})
```

- ids 113–166's 18 coded ids → `schema-proved` with the ids113_166 declaration + corpus-row
  evidence; no new status vocabulary.
- 117 MUTE / 122 SET_TEAM_INVESTOR / 131 THREAT → stay `frame-only`: the declared shapes (117 the
  P129-verified 8-byte declaration; 122/131 the minimal header framing, field layout not
  recoverable from the in-repo sources) have no C# codec — dead in native — exactly RS-H10's rule
  for POSTER (27) and RS-H12's rule for URLROOT (36); the rows keep `baseline_status=inactive`
  and name the reason in the evidence column.
- Every other row outside 113–166 is untouched (RS-H10's closures, RS-H09's 78/176, RS-H11's 26,
  RS-H12's 36–69, the pending RS-H13+ rows). The ledger `README.md` vocabulary note gained the
  RS-H14 sentence.

## 6. Performance note

Rust: `cargo run --release --example ids_113_166_bench -- 1000000` (thin LTO, 1 CGU). C#:
`schema-oracle --bench 200000`, Release build. Same host, one run each. The five measured ids are
the five most frequent of this range in the §3 recording (SET_MONEY 6, SET_TEAM_LEADER 4, PAYDAY
2, SET_MISSION_OWNER 2, JOIN_SIDE 2; ENTER_GAME 1 and GAME_STATE 1 are below the cut).

| message | size | Rust encode | Rust decode | Rust alloc | C# encode | C# decode | C# alloc (enc/dec) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| SET_MONEY (115) | 12 B | 0.7 ns | 3.6 ns | 0 | 20.5 ns | 27.6 ns | 64 / 24 B |
| SET_TEAM_LEADER (121) | 8 B | 0.6 ns | 5.3 ns | 0 | 18.2 ns | 26.0 ns | 56 / 24 B |
| PAYDAY (114) | 8 B | 0.5 ns | 3.2 ns | 0 | 15.8 ns | 19.6 ns | 56 / 24 B |
| SET_MISSION_OWNER (123) | 8 B | 0.6 ns | 5.4 ns | 0 | 18.2 ns | 25.2 ns | 56 / 24 B |
| JOIN_SIDE (125) | 8 B | 0.6 ns | 5.7 ns | 0 | 17.3 ns | 25.4 ns | 56 / 24 B |

The Rust decode borrows the input (the quit-message blobs are `Cow::Borrowed`) and the record/array
views are iterators over the stored wire bytes, so no path allocates; `wire_alloc_113_166` proves
it with a sensitised counting allocator over 1,000 iterations of every family. MISSIONPARAMS (113,
not in the top five of this recording) decodes/encodes through 57 declared Copy cells with the same
zero-allocation property. The C# encoders allocate their result and the C# decoders allocate the
message object, as the production paths do.

## 7. Ledger and glossary

- `GLOSSARY.md` — one RS-H14 bullet naming the module, the oracle sheet, the replay fixture and its
  extractor, the tests, the benchmark and this report;
  `python3 tools/check-glossary-links.py` → `GLOSSARY.md link check OK (1528 distinct paths checked)`.
- `docs/plans/rust-server/ledger/changes.csv` — 8 rows with **`PENDING` in the commit column**: the
  classifier audit row (task owner **RS-H14**, not `RS-H01 catch-up`, per the brief) plus seven
  owner-RS-H14 contract rows (declarations, MISSIONPARAMS typed view/embedded block, the
  quit/reload contracts, the oracle sheet + extractor, the runner `--s2c-range` seam, the
  tests/measurement, the accounting close).

```
$ python3 tools/rs-oracle/classify_changes.py --from 19ffd4a3 --to WORKTREE --audit-clean
PENDING,no watched path changed (20 file(s) outside the watched set),none,n/a (the diff intersects no contract path),n/a,none,RS-H01 catch-up,next review (<=2 working days),,,outstanding
$ grep -c "^PENDING," docs/plans/rust-server/ledger/changes.csv      # 8
$ grep -c ",RS-H14,"   docs/plans/rust-server/ledger/changes.csv     # 8
$ python3 tools/rs-oracle/classify_changes.py --from 19ffd4a3 --to WORKTREE --audit-clean --check
outstanding=143 older-than=0 threshold_days=7
```

(The classifier's own audit row carries `RS-H01 catch-up` as its default owner; the brief assigns
this session's audit row to RS-H14, so the appended row's `task_owner` is RS-H14 — the raw
classifier output is quoted above for the record.)

## Verification

All Rust commands run in `src/Allegiance.Server.Rust` with `CARGO_HOME=<worktree>/.scratch/cargo-home`
and, for the workspace runs, `TMPDIR=/tmp`.

```
$ cargo fmt --check --all                              # exit 0 (clean after `cargo fmt --all`)
$ cargo clippy --workspace --all-targets --locked -- -D warnings
    Finished `dev` profile                                  # exit 0
$ TMPDIR=/tmp cargo test --workspace --locked --no-fail-fast   # 3 runs, 21:56:51 / 21:58:29 /
    # 22:01:25Z — every run: every target `test result: ok`, 0 failed (catalog_tables 8 passed
    # green with TMPDIR=/tmp, the pre-existing ext4-plancollation note in the brief; the test is
    # not edited); wire_ids_113_166 4 passed, wire_alloc_113_166 1 passed, wire_ids_36_69 4,
    # wire_ids_1_35 4, population 6 (the long target); exit 0
$ cargo test --locked --test wire_ids_113_166             # 3× alone: 4 passed each (22:04:25Z)
$ cargo test --locked --test wire_alloc_113_166           # 3× alone: 1 passed each (22:04:25Z)
$ cargo deny --locked check                             # cargo-deny not installed on this host
                                                       # ("error: no such command: `deny`")
```

C# / tools gate:

```
$ dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
Build succeeded.  0 Warning(s)  0 Error(s)                        # 56.45s
$ MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 bash tools/build-tools.sh
build-tools: all 172 tool projects built                          # includes runner + schema-oracle
$ python3 tools/rs-oracle/bundles/check.py                        # RS-H06 bundle
bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match
$ python3 tools/rs-oracle/schema/check.py                         # RS-H08/H09/H10/H11/H12/H14 corpus drift
schema corpus clean: 4 file(s) match the shipped C# oracle
$ python3 tools/check-glossary-links.py
GLOSSARY.md link check OK (1528 distinct paths checked).
```

No C# production file changed, so no C# class tests or fast-tier run were owed (the changed C#
files are oracle/runner tooling). `docker compose config` was not run: no service, store, port,
volume, env var or healthcheck changed (this session adds no app and touches no `docker/` file).

Public-repo hygiene: no secrets, personal emails, absolute home paths (checked with a
`/home/...`-prefix grep plus email/private-IP patterns over every changed/added file — none),
private IPs or private game data; the fixture is 2,735 B (≤ 2 MB) and carries only in-repo relative
config paths and digests. The 9.5 MB tape and its stderr log stay outside the repo in `.scratch/`.

## Remaining deltas / notes

- Ids 70–112 are RS-H13; ids 167+ are RS-H15+; handlers/semantics/networking are later phases.
- MISSIONDEF's embedded `MissionParams` block is now carried by the RS-H14 `MISSIONPARAMS` typed
  view: for a codec-faithful block (terminated strings, no unmodelled bits) the C# stamp is
  byte-identical to the carried region — proved on the shipped RS-H12 MISSIONDEF sample
  (§1). A future row with an unmodelled bitfield bit would need the declaration to match
  byte-for-byte; all 36 bits are modelled here, so none can be unmodelled.
- 122 SET_TEAM_INVESTOR carries its native 8-byte shape (set at merge review from
  `/srv/corpus/Allegiance/src/Inc/Messages.h:774-779`); 131 THREAT keeps the minimal header
  framing because its native declaration is commented out (`Messages.h:847-852`).
- The runner's `--s2c-range` is additive: without the flag the capture keeps RS-H12's 36..69
  range and the sidecar shape is unchanged (the new `range` key is additive metadata).
- QUIT_MISSION/QUIT_SIDE's absent-item re-encode (`cb = 0` → `cb = 1`) is the `ZtsBlob.BlobSize`
  rule and is proved as separate sheet rows (`124-quit-mission-absent`, `126-quit-side-absent`).
- No commits, pushes or stash; every change is in the working tree.