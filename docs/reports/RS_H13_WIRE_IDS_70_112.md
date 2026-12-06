# RS-H13 — Rust server port: wire message IDs 70–112, both directions

Started: **2026-12-06T20:55:41Z** (`date -u`; this report file created immediately after, kept current).
Finished: **2026-12-06T21:49Z** (`date -u`, after the final ledger/glossary/redaction checks and the gate
re-runs below; the gate outputs quoted are from runs after the last code edit).

Base: master **19ffd4a3**. Oracle C# SHA: **85ec8623**
(`tools/rs-oracle/manifest/manifest.json`).

Runs on the **hermes lane**. Nothing committed, pushed or stashed — every change is in the working
tree of this worktree. Rust 1.95.0, `CARGO_HOME=<worktree>/.scratch/cargo-home`, workspace tests
with `TMPDIR=/tmp` (the pre-existing `catalog_tables::plans-collation-directory` note in the brief;
that test is not edited).

Sources read: `AGENTS.md`; `GLOSSARY.md` (Rust server port); `docs/plans/RUST_SERVER_PLAN.md`
§4–§6; `docs/plans/rust-server/hermes-task-sequence.md` §B intro and row RS-H13;
`docs/reports/RS_H08_PACKET_SCHEMA.md`, `RS_H09_COMPACT_PRIMITIVES.md`, `RS_H10_WIRE_IDS_1_35.md`,
`RS_H11_EXPORT_26.md`, `RS_H12_WIRE_IDS_36_69.md` and their code (RS-H10/RS-H12 are the template);
31 `src/Allegiance.Core/Wire/` codec files plus `MissileLaunchData`, `ChatData`, `PassengerData`,
`ExpandedPartData`, `DataBuoyIGC`; native `src/Inc/Messages.h:539-741` and the `igc.h` structs those
files cite (the read-only `Allegiance/` tree at the frozen oracle SHA).

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Declarations ids 70–112 (`wire/messages_070_112.rs`) | done | 32 `wire.csv` ids declared: 20 plain `schema!` declarations (the inactive 107 shape among them), 5 exact/length-text yokes (EJECT 77, JOINED_MISSION 95, FIRE_EXPENDABLE 82 and 87, AUTODONATE 112), 5 hand-written array families (FIRE_MISSILE 70, TREASURE_SETS 89, PROBES_UPDATE 92, LOADOUT_CHANGE 96, CHATBUOY 108) and the stride/index records (`MissileLaunchData` 40 B, `TreasureSetRecord` 32 B, `ProbeState` 3 B packed, `ExpandedPartData` 6 B, `PassengerData` 4 B); `76`/`78` reuse the RS-H08/RS-H09 declarations already in `wire/messages.rs`; `107` is the inactive shape; `wire_ids_70_112::sheet_catalog_and_declarations_agree` (layout_covers over all 32 fixed regions + the 47-byte SET_CLUSTER↔78 packed-record proof) and `wire_alloc_70_112` (0 heap allocations over 1,000 iterations of every family decode+encode); clippy `-D warnings` clean | 2026-12-06T20:56Z | 2026-12-06T21:16Z |
| 2. Per-ID oracle sheet | done | `tools/rs-oracle/schema/Ids70To112.cs` (extends the RS-H08 oracle; no new tool) → `corpus/schema-corpus.json` §`ids70_112`: **145 decode rows** over 31 coded ids + the ICQ_CHAT_ACK (107) shape row (43 accept, 100 `System.ArgumentException`, 2 `System.ArgumentOutOfRangeException`); `wire_ids_70_112::every_sheet_row_matches_the_csharp_outcome` compares outcome, class, message, decode values, re-encoded length/SHA-256 and the round-trip flag; `python3 tools/rs-oracle/schema/check.py` → `schema corpus clean: 4 file(s) match the shipped C# oracle` | 2026-12-06T21:02Z | 2026-12-06T21:20Z |
| 3. Real traffic replay | done | RS-H05b config-boot recordings (`v1/rotation.json` seed 74004, 2,000 ticks, rotations 1; `v1/tie.json` seed 74004, 2,000 ticks) with `record --capture-s2c`; `extract_server_frames.py --lo 70 --hi 112 --also tie.alj` → `tests/Allegiance.Server.Rust.Tests/fixtures/wire-70-112-server-frames.json` (5,253 B, **26 distinct frames**, fmid 78/89/90/93/95, all s2c); every frame decodes and re-encodes to identical bytes; **all 27 unreached ids and the missing client→server direction are listed with the reason in §3** (the bots' inbound journals carry only fmids 1/19/23/24/35/39 in all three runs) | 2026-12-06T21:13Z | 2026-12-06T21:16Z |
| 4. Negative controls | done | `wire_ids_70_112::negative_controls_name_the_flipped_field_and_offset`: **nineteen** flipped field bytes, one per message family (ids 70, 75, 77, 83, 84, 89, 90, 93, 95, 96, 99, 102, 104, 105, 106, 108, 109, 110, 112), each named by `schema::describe_difference` at the exact field and offset (the two in-blob flips extend the declared slots with the record fields), plus nineteen truncated tails refusing with the sheet's C# class+message; the sheet also carries the C#-side `83-missile-destroyed-flipped-position` and `105-kill-ship-flipped-flag` rows | 2026-12-06T21:15Z | 2026-12-06T21:20Z |
| 5. Accounting sheet | done | `docs/plans/rust-server/ledger/wire-accounting.csv`: **29** rows `pending H10+` → `schema-proved` with ids70_112 evidence (76/78 were already closed, untouched); 107 ICQ_CHAT_ACK stays `frame-only` and marked inactive; existing vocabulary only; LF only; 157 rows, 87 schema-proved / 8 frame-only / 62 pending | 2026-12-06T21:17Z | 2026-12-06T21:18Z |
| 6. Performance note | done | `cargo run --release --example ids_70_112_bench -- 1000000` and `schema-oracle --bench 200000` (Release): Rust **0 heap allocations** (`wire_alloc_70_112`); the five ids the recordings reach (90:12, 78:6, 95:6, 89:1, 93:1) measured in §6 | 2026-12-06T21:18Z | 2026-12-06T21:25Z |
| 7. Ledger and glossary | done | `GLOSSARY.md` RS-H13 bullet (`python3 tools/check-glossary-links.py` OK, 1528 paths); **9** `changes.csv` rows with **`PENDING` in the commit column** (classifier audit row with owner RS-H13 + 8 owner-RS-H13 contract rows) | 2026-12-06T21:18Z | 2026-12-06T21:45Z |

No C# production file changed (`src/Allegiance.Server/`, `src/Allegiance.Core/` production code and
clients untouched — only `tools/rs-oracle/{schema,runner}` tooling, the Rust crate, tests and docs),
so no C# class tests or fast-tier run were owed; the light gate still ran (below).
`src/Allegiance.Server.Rust/src/{net,transport,data,world,tick}*`, `tools/rs-igc-oracle/` and the
other lanes' ownership (`wire/export*`, `Export*`, `wire/messages_113_166*`) were not touched. No new
crate, no new dependency. Shared files edited additively only: `wire.rs` (one module line),
`tools/rs-oracle/schema/Program.cs` (new section/sources/bench call), `wire-accounting.csv` (the 29
RS-H13 rows only), `GLOSSARY.md` (new bullet), `changes.csv` (appended rows).

## What changed

New production module:

- `src/Allegiance.Server.Rust/src/wire/messages_070_112.rs` — every declaration of ids 70–112, the
  `CATALOG` row table (id / name / declared direction / inactive / size / C# and native citations,
  reusing RS-H10's `Direction`/`CatalogEntry`) and the hand-written yokes the plain engine cannot
  express (listed in §1). `#![forbid(unsafe_code)]` unchanged.

Tests, oracle, benchmark, tooling, docs:

- `tests/Allegiance.Server.Rust.Tests/wire_ids_70_112.rs` (4 tests: sheet/catalog/layout + packed
  record, every row, negative controls, real-frame replay), `wire_alloc_70_112.rs` (1 test, own
  counting-allocator binary), `src/Allegiance.Server.Rust/Cargo.toml` (two `[[test]]` targets, only
  mine), `examples/ids_70_112_bench.rs` (offline benchmark; never starts a backend).
- `tests/Allegiance.Server.Rust.Tests/fixtures/wire-70-112-server-frames.json` (5,253 B, real frames
  + tape/sidecar provenance; SHA-256
  `35964424a27415929a74036e2faa6d4ccaa94a36230ef9a996c1f898525c3b02`).
- `tools/rs-oracle/schema/` — `Ids70To112.cs` (new, sheet + five-message bench), `Program.cs`
  (section wiring + 34 more hashed C# inputs), `schema-oracle.csproj` (one `Compile`),
  `extract_server_frames.py` (`--lo`/`--hi`/`--also`, merged-tape provenance), `corpus/` regenerated.
- `tools/rs-oracle/runner/Scenario.cs` — the `--capture-s2c` filter widened from 36..69 to 36..112
  on the existing P603 seam (merge note: on master this became RS-H14's `--s2c-range LO-HI`
  parameter; record with `--s2c-range 70-112` for the same extracted frames) (no production seam added; the runner already holds the
  `Allegiance.Server` `InternalsVisibleTo`).
- `docs/plans/rust-server/ledger/{wire-accounting.csv,changes.csv}`, `GLOSSARY.md`, this report.

## 1. Declarations

The frozen crosswalk carries 32 ids in 70–112 (`wire.csv` rows; ids 71–74, 79, 81, 88, 91, 97, 98
and 101 are not FedMessage ids — `FedMessageDumper.cs:14-56`, `Messages.h`). 20 are plain `schema!`
declarations and 10 are hand-written wrappers around a declared body; `76` SIDE_ATTRIBUTE_CHANGE and
`78` SINGLE_SHIP_UPDATE reuse the RS-H08/RS-H09 declarations in `wire/messages.rs` (the sheet
re-proves both ids through those codecs). The hand-written ones are:

| id | message | declaration | why hand-written |
| --- | --- | --- | --- |
| 70 | FIRE_MISSILE | `FireMissileBody` (32 B) + `MissileLaunchData` record (40 B) + `FireMissile` wrapper | C# checks the blob stride first (`missileLaunchData cb={x} is not a whole multiple of MissileLaunchData(40)`) then the span with `ib`/`cb` in the text; the blob starts at the padded struct size 32 |
| 77 | EJECT | `EjectBody` (48 B) + wrapper | C# requires *exactly* 48 bytes (`EJECT needs exactly 48 bytes, got {n}`) and `cbmsg != fixed 48` — two texts `check_envelope` cannot produce |
| 82/87 | FIRE_EXPENDABLE | `FireExpendableRequestBody` (6 B) / `FireExpendableBody` (8 B) + wrappers | only the length refusal carries the `(82)`/`(87)` marker; the `fmid`/`cbmsg` refusals name the message plainly |
| 89 | TREASURE_SETS | `TreasureSetsBody` (10 B: var slot + `cTreasureSets`) + `TreasureSetRecord` (32 B) + wrapper | count field beside the array with three refusals (span, count-past-blob, count-beside-absent-item) |
| 92 | PROBES_UPDATE | `ProbesUpdateBody` (8 B) + `ProbeState` (3 B, `#pragma pack(1)`) + wrapper | span check precedes the packed stride; both texts quote the numbers |
| 95 | JOINED_MISSION | `JoinedMissionBody` (20 B) + wrapper | *exactly* 20 bytes, `cbmsg != fixed 20` |
| 96 | LOADOUT_CHANGE | `LoadoutChangeBody` (14 B, two var slots) + `ExpandedPartData` (6 B) + `PassengerData` (4 B) + wrapper | two ordered var items with per-item stride checks before the slices (an out-of-range address reaches the C# `Span.Slice` refusal) |
| 107 | ICQ_CHAT_ACK | `IcqChatAck` (12 B + `zts` slot) | **inactive**: dead in native (external ICQ link only, zero producers), no C# codec — historical framing shape only, marked inactive in the catalog and the accounting sheet |
| 108 | CHATBUOY | `ChatBuoyBody` (44 B: `ChatData`16 + `DataBuoyIGC`20) + wrapper | the `CB_ZTS` tail is absent-kept-absent (`(44, 0)`), not the always-written `zts` |
| 112 | AUTODONATE | `AutoDonateBody` (12 B) + wrapper | only the length refusal carries the `(C)` marker |

**Both byte forms.** `ServerSingleShipUpdate` is packed both inside `SET_CLUSTER` (7, RS-H10's
sheet) and inside `SINGLE_SHIP_UPDATE` (78, this sheet): the test takes the 47-byte record straight
out of the `07-set-cluster-typical` frame, packs it into a 56-byte 78 frame, decodes and re-encodes
it with the 78 declaration and requires the region to come back byte-identical. The 6-byte
`ExpandedPartData` (packed in BUY_LOADOUT 4/5 and in LOADOUT_CHANGE 96) and the 16-byte `ChatData`
(packed in CHATMESSAGE 23 and CHATBUOY 108) reuse the same declared offsets; the C# side encodes
both with the same types (`ExpandedPartData.cs`, `ChatData.cs`), and the sheet's 96/108 rows
re-encode those blocks byte-for-byte.

The sheet's boundary vectors are the required ones: FIRE_MISSILE **empty** (`cb = 0`, 32 B) and
**1637 entries** (65,512 B); TREASURE_SETS **empty** (10 B) and **2047 sets** (65,514 B);
PROBES_UPDATE **empty** (8 B) and **21,842 packed records** (65,534 B); LOADOUT_CHANGE
**empty tails** (16 B) and **10,000 parts + 1,379 passengers** (65,532 B); CHATBUOY **absent item**
(44 B) and **65,490-char message** (65,535 B). Every fixed region is declared byte-explicitly
(padding included) and `layout_covers` proves it in the test; the allocation-free property is
`wire_alloc_70_112` (0 heap allocations over 1,000 iterations of every family's decode+encode,
counter sensitised with a plain `Vec` probe first).

## 2. Per-ID oracle sheet

`schema-corpus.json` §`ids70_112` (generated only by the shipped C# codecs; corpus SHA-256
`67ff29ef82707bfb7efc35b1b0355d5f9ec53b8c2f6335bd029c6370f2c74be0`):

- `catalog` — 32 rows (id, message, direction, inactive; 107 is the only inactive row).
- `messages` — 31 coded ids with the fixed/minimum size, the literal bytes and SHA-256; `shape` —
  ICQ_CHAT_ACK (id 107, 12 B, `codec: null`).
- `decode` — **145 rows**: per coded id `typical`, `truncated`, `wrong-fmid`, `wrong-cbmsg` and (for
  the five var-item ids 70/89/92/96/108) `bad-var` (`ib` patched to 0xFF00); family rows:
  `70-…-empty`/`-max`/`-bad-stride`, `89-…-empty`/`-max`/`-bad-count`, `92-…-empty`/`-max`/
  `-bad-stride`, `96-…-empty`/`-max`/`-bad-stride`, `108-…-absent`/`-max`, and the controls
  `83-…-flipped-position` / `105-…-flipped-flag`.
- Outcomes: **43 accept, 100 `System.ArgumentException`, 2 `System.ArgumentOutOfRangeException`** —
  every class+message the shipped decoder raises, compared literally by the Rust test. The two
  `ArgumentOutOfRange` rows are LOADOUT_CHANGE's shifted loadout address and CHATBUOY's shifted
  message address (both the C# `Span.Slice` refusal, `Specified argument was out of the range of
  valid values.`).
- The absent/empty rows prove the re-encode behaviours: CHATBUOY's absent item stays absent
  (`cb = 0`, 44 → 44 B, `round_trip_equal: true`), TREASURE_SETS' empty catalog stays `cb = 0`
  (10 → 10 B), PROBES_UPDATE's empty batch stays `cb = 0` (8 → 8 B), FIRE_MISSILE's empty salvo keeps
  `ib = 32, cb = 0` (32 → 32 B) and LOADOUT_CHANGE re-encodes its hull-only loadout as `cb = 2`.

"All-optional-absent" applies to the five ids that *have* an optional/variable part (70, 89, 92, 96,
108 — the empty/absent rows above); every other id has no optional member, so its typical row *is*
its all-absent row and the sheet does not duplicate it. "Maximum strings/arrays" applies to the ids
with a variable tail (the five above). The max rows are compared by payload SHA-256 (not echoed
back) plus the re-encoded length/SHA-256; every other accepted row also compares the C# decode
values key for key and the round-trip flag.

## 3. Real traffic replay

Provenance — the bytes are real, not synthesised. Three RS-H05b config-boot record runs on `v1/`
configs:

```
$ cd tools/rs-oracle/runner
$ ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork dotnet exec bin/Debug/net10.0/rs-oracle-runner.dll \
      record --config v1/rotation.json --seed 74004 --script rotation \
      --tape ../../../.scratch/tapes/rotation-rsh13.alj --ticks 2000 --capture-s2c --s2c-range 70-112
[shutdown] clean: 2000 ticks, 0 overruns
[rs-h05b] bots armed at tick 6
RECORDED 2000 9526937 {"ticks":2000,"tapeBytes":9526937,"arrivals":51,"joins":3,"leaves":3,
 "drainedReceives":45,"tieDrains":4,"tieFramePairs":8,"refusedFrames":0,"carriedSegments":0,
 "maxDeferred":0,"sectorTransfers":0,"rotations":1}
$ ... record --config v1/tie.json --seed 74004 --script tie --ticks 2000 --capture-s2c --s2c-range 70-112
RECORDED 2000 12146001 {...,"arrivals":5997,"tieDrains":1997,"tieFramePairs":5993,...,"rotations":0}
$ ... record --config v1/warp.json --seed 74004 --script warp --ticks 2000 --capture-s2c --s2c-range 70-112
RECORDED 2000 12441654 {...,"arrivals":8083,"tieFramePairs":12456,"sectorTransfers":49,...}
```

The commands' `.scratch/` paths were their run-time locations; the tapes are copied to
`~/allegiance-evidence/RS-H13/` (`.scratch/` is deleted at the end).

`extract_server_frames.py` walks the tapes' inbound packet records (client→server) and each run's
`--capture-s2c` sidecar (server→client, through the **existing** P603 `_testSendCapture` seam —
`Server.cs:364`, kept only when a message carries an fmid in the `--s2c-range`; no production code changed):

```
$ python3 tools/rs-oracle/schema/extract_server_frames.py .scratch/tapes/rotation-rsh13.alj \
      tests/Allegiance.Server.Rust.Tests/fixtures/wire-70-112-server-frames.json \
      --lo 70 --hi 112 --schema rs-h13-server-frames/1 --also .scratch/tapes/tie-rsh13.alj
26 distinct frames: [('s2c', 78), ('s2c', 89), ('s2c', 90), ('s2c', 93), ('s2c', 95)]
```

The fixture carries provenance for both tapes (format version, oracle SHA, config digest, byte count
and SHA-256 — rotation `4f1f5483…`, tie `9acc5645…`), 6,036 packet records and 4,165 captured s2c
packets. The five ids and their frame counts: SHIP_STATUS 90 (12), SINGLE_SHIP_UPDATE 78 (6),
JOINED_MISSION 95 (6), TREASURE_SETS 89 (1), ORDER_CHANGE 93 (1). The 9.5 MB / 12.1 MB / 12.4 MB tapes and their sidecars stay outside the repo — copied to
`~/allegiance-evidence/RS-H13/` (`rotation-rsh13.alj`, `tie-rsh13.alj`, `warp-rsh13.alj` with their
`.s2c.json` sidecars; not committed). The test decodes all 26 frames and re-encodes each to
identical bytes.

**The directions and ids the recordings cannot reach** (with the reason):

| ids | reason |
| --- | --- |
| **client→server for every id 70–112** | the in-repo bots' inbound journals carry only fmids **{1:3, 19:4, 23:35, 39:3}** (rotation), **{1, 35, 39}** (tie) and **{1, 23, 24, 35, 39}** (warp) — the bots logon, vote, chat, update and request a side, and never emit any 70–112 client message |
| 70 FIRE_MISSILE, 82 FIRE_EXPENDABLE, 87 FIRE_EXPENDABLE | no weapon/dispenser was fired: the scripted bots fly a ring, no combat |
| 75 SIDE_TECH_CHANGE, 76 SIDE_ATTRIBUTE_CHANGE | no development completed and no global attribute changed (no research in the run) |
| 77 EJECT | nobody ejected (no combat death) |
| 94 LEAVE_SHIP | no ship detached from a parent — nobody boarded, so the detach broadcast never fired |
| 80 SUICIDE, 103 BOARD_SHIP, 104 VIEW_CLUSTER, 99/100 ACTIVE/INACTIVE_TURRET_UPDATE | client-input messages; the bots send none and never board/turret |
| 83 MISSILE_DESTROYED, 84/85/86 MINE/PROBE/ASTEROID_DESTROYED, 105 KILL_SHIP, 109 CREATE_CHAFF, 110 MISSILE_SPOOFED, 111 END_SPOOFING | no combat, mine, probe or asteroid destruction, and no chaff deployment |
| 92 PROBES_UPDATE, 96 LOADOUT_CHANGE | no probe exists at boot and no ship changed its loadout in these scripts |
| 102 TELEPORT_ACK | no teleport dock request (the bots never send DOCKED 48's non-NA half) |
| 106 SET_WINGID, 108 CHATBUOY, 93's client half, 112 AUTODONATE | client-input wing/chat/donate actions; the bots perform none (the server-side relay of 93 was captured from the tie run) |
| 107 ICQ_CHAT_ACK | dead in native (external ICQ link), zero producers |
| 89 TREASURE_SETS, 90 SHIP_STATUS, 95 JOINED_MISSION, 78 SINGLE_SHIP_UPDATE | reached (the join-sync + per-ship status stream) |

## 4. Negative controls

Nineteen flipped field bytes, one per message family, each named by the production diagnostic:

```
id 70  FIRE_MISSILE         lock              @8    bit0
id 75  SIDE_TECH_CHANGE     side_id           @4    bit0
id 77  EJECT                ship_id           @4    bit0
id 83  MISSILE_DESTROYED    position          @4    bit0
id 84  MINE_DESTROYED       mine_id           @6    bit0
id 89  TREASURE_SETS        treasure_set_id   @35   bit0   (inside the var blob; named via the
                                                           record fields laid over the blob address)
id 90  SHIP_STATUS          hull_id           @8    bit0
id 93  ORDER_CHANGE         command_id        @10   bit0
id 95  JOINED_MISSION       cookie            @12   bit0
id 96  LOADOUT_CHANGE       part_id           @16   bit0   (inside the loadout blob)
id 99  ACTIVE_TURRET_UPDATE yaw               @12   bit0
id 102 TELEPORT_ACK         station_id        @4    bit0
id 104 VIEW_CLUSTER         ot_target         @6    bit0
id 105 KILL_SHIP            b_kill_credit     @12   bit0
id 106 SET_WINGID           wing_id           @6    bit0
id 108 CHATBUOY             cd                @12   bit0   (inside the ChatData block)
id 109 CREATE_CHAFF         time0             @28   bit0
id 110 MISSILE_SPOOFED      missile_id        @4    bit0
id 112 AUTODONATE           amount            @8    bit0
```

Each must still decode, differ at exactly that (field, offset) by `describe_difference`, and the
decode→encode of the altered bytes must name the same field again. Nineteen truncated tails (the same
ids) must refuse with the sheet's C# class+message. The C#-side controls
`83-missile-destroyed-flipped-position` and `105-kill-ship-flipped-flag` are rows of the same sheet.

## 5. Accounting sheet

`docs/plans/rust-server/ledger/wire-accounting.csv` (157 rows, LF only):

```
$ python3 - <<'PY'
import csv, collections
rows = list(csv.DictReader(open("docs/plans/rust-server/ledger/wire-accounting.csv")))
print(len(rows), collections.Counter(r["rs_h08_status"] for r in rows))
PY
157 Counter({'schema-proved': 87, 'pending H10+': 62, 'frame-only': 8})
```

- The 29 pending rows of ids 70–112 → `schema-proved` with the ids70_112 declaration + corpus-row
  evidence; no new status vocabulary.
- 76/78 were already `schema-proved` (RS-H08/RS-H09) and are untouched; 107 ICQ_CHAT_ACK stays
  `frame-only` with `baseline_status=inactive` (declared shape, no C# codec — dead in native),
  exactly RS-H10's rule for POSTER (27) and RS-H12's for URLROOT (36).
- Every other row outside 70–112 is untouched (RS-H10/RS-H11/RS-H12's closures, the pending RS-H14+
  rows).

## 6. Performance note

Rust: `cargo run --release --example ids_70_112_bench -- 1000000` (thin LTO, 1 CGU). C#:
`schema-oracle --bench 200000`, Release build. Same host, one run each. The five measured ids are the
five this range reaches in the §3 recordings (SHIP_STATUS 12 frames, SINGLE_SHIP_UPDATE 6,
JOINED_MISSION 6, TREASURE_SETS 1, ORDER_CHANGE 1).

| message | size | Rust encode | Rust decode | Rust alloc | C# encode | C# decode | C# alloc (enc/dec) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| SHIP_STATUS (90) | 24 B | 1.0 ns | 6.4 ns | 0 | 37.8 ns | 31.8 ns | 88 / 40 B |
| SINGLE_SHIP_UPDATE (78) | 56 B | 2.4 ns | 7.8 ns | 0 | 361.8 ns | 40.5 ns | 392 / 144 B |
| JOINED_MISSION (95) | 20 B | 1.1 ns | 3.8 ns | 0 | 30.1 ns | 17.7 ns | 80 / 32 B |
| TREASURE_SETS (89) | 74 B | 2.4 ns | 14.1 ns | 0 | 449.0 ns | 242.7 ns | 248 / 408 B |
| ORDER_CHANGE (93) | 12 B | 0.5 ns | 5.4 ns | 0 | 22.7 ns | 23.8 ns | 72 / 32 B |

The Rust decode borrows the input (`Cow::Borrowed` for every var item) and the record/array views are
iterators over the stored wire bytes, so no path allocates; `wire_alloc_70_112` proves it with a
sensitised counting allocator over 1,000 iterations of every family. The C# encoders allocate their
result and the C# decoders allocate the object graph (a `List`/arrays per record blob), as the
production paths do; SINGLE_SHIP_UPDATE's 392-byte encode is the 47-byte `ServerShipUpdate`
materialisation (`EncodeBody`).

## 7. Ledger and glossary

- `GLOSSARY.md` — one RS-H13 bullet naming the module, the oracle sheet, the replay fixture and its
  extractor, the tests, the benchmark and this report;
  `python3 tools/check-glossary-links.py` → `GLOSSARY.md link check OK (1528 distinct paths checked)`.
- `docs/plans/rust-server/ledger/changes.csv` — 9 rows with **`PENDING` in the commit column**: one
  classifier audit row (owner rewritten from `RS-H01 catch-up` to **RS-H13**) plus eight owner-RS-H13
  contract rows (declarations, FIRE_MISSILE array, the strided/count-beside-array families, the
  control/warning records, the oracle sheet + extractor, the runner capture range, the
  tests/measurement, the accounting close).

```
$ python3 tools/rs-oracle/classify_changes.py --from 19ffd4a3 --to WORKTREE --audit-clean
PENDING,no watched path changed (17 file(s) outside the watched set),none,n/a (the diff intersects no contract path),n/a,none,RS-H01 catch-up,next review (<=2 working days),,,outstanding
$ grep -c "^PENDING," docs/plans/rust-server/ledger/changes.csv      # 9
$ grep -c "RS-H13"   docs/plans/rust-server/ledger/changes.csv       # 9
$ python3 tools/rs-oracle/classify_changes.py --from 19ffd4a3 --to WORKTREE --audit-clean --check
warning: cannot date commit 'PENDING'; skipping   (×9, the PENDING rows)
outstanding=144 older-than=0 threshold_days=7
```

(the classifier's audit row is appended with owner RS-H13; `--check` exits 0.)

## Verification

All Rust commands run in `src/Allegiance.Server.Rust` with `CARGO_HOME=<worktree>/.scratch/cargo-home`
and, for the workspace runs, `TMPDIR=/tmp`.

```
$ cargo fmt --all --check                              # exit 0
$ cargo clippy --workspace --all-targets --locked -- -D warnings
    Finished `dev` profile                                  # exit 0
$ TMPDIR=/tmp cargo test --workspace --locked --no-fail-fast   # 3 runs, exit 0 each:
    # every run 31 `test result: ok` lines, 0 failed (wire_ids_70_112 4 passed,
    # wire_alloc_70_112 1 passed, wire_ids_36_69 4 passed, catalog_tables 8 passed —
    # green with TMPDIR=/tmp, population 6 the long target)
$ cargo test --locked --test wire_ids_70_112           # 3× alone: 4 passed each
$ cargo test --locked --test wire_alloc_70_112         # 3× alone: 1 passed each
$ cargo deny --locked check                            # cargo-deny not installed ("no such command: deny")
```

C# / tools gate:

```
$ dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
Build succeeded.  0 Warning(s)  0 Error(s)                        # 00:00:47.10
$ MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 bash tools/build-tools.sh
build-tools: all 172 tool projects built                          # includes runner + schema-oracle
$ python3 tools/rs-oracle/bundles/check.py
bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match
$ python3 tools/rs-oracle/schema/check.py
schema corpus clean: 4 file(s) match the shipped C# oracle
$ python3 tools/check-glossary-links.py
GLOSSARY.md link check OK (1528 distinct paths checked).
```

`docker compose config` was not run: no service, store, port, volume, env var or healthcheck changed.

Public-repo hygiene: no secrets, personal emails, absolute home paths, private IPs or private game
data in any changed/added file (checked with `grep -rn` over the changed set — none); the fixture is
5,253 B (≤ 2 MB) and carries only in-repo relative config paths and digests. The tapes, the three workspace-test logs and the
oracle-bench JSON stay outside the repo in `~/allegiance-evidence/RS-H13/`.

## Remaining deltas / notes

- EXPORT 26 is RS-H11; ids 113+ are RS-H14; ids 1–69 are RS-H10/RS-H12. Handlers/semantics/networking
  are later phases.
- `SINGLE_SHIP_UPDATE` (78) and `SIDE_ATTRIBUTE_CHANGE` (76) are re-proved here through the
  RS-H09/RS-H08 declarations rather than re-declared.
- The only documented byte divergence is CHATBUOY's absent `CB_ZTS` item: it stays `(44, 0)` on
  re-encode, where `SET_BRIEFING_TEXT`'s `zts` always writes one NUL; the sheet proves both.
- No commits, pushes or stash; every change is in the working tree.
