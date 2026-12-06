# RS-H10 — Rust server port: wire message IDs 1–35 (excluding 26), both directions

Started: **2026-12-06T16:03:57Z** (`date -u`, before the first edit; this report file was created at
16:04:51Z). Finished: **2026-12-06T17:04:52Z** (`date -u`, end of the final test re-run after the last
edit; the edits after the 17:03:33 gate are documentation only). Re-verified after the context
hand-off: **2026-12-06T17:32Z** (gate re-run on the unchanged tree, no production edit; see
"Continuation re-verification").

Base: master **3d430618**. Oracle C# SHA: **85ec8623**
(`tools/rs-oracle/manifest/manifest.json`).

Runs on the **hermes lane**; nothing committed, pushed or stashed — every change is in the working
tree of this worktree. Rust 1.95.0 from `~/.cargo/bin`, `CARGO_HOME=<worktree>/.scratch/cargo-home`,
workspace tests with `TMPDIR=/tmp` (see the pre-existing failure note).

Sources read: `AGENTS.md`; `GLOSSARY.md` (Rust server port); `docs/plans/RUST_SERVER_PLAN.md` §4
(wire, byte/refusal goldens), §5 (allocation), §6 (repository/CI);
`docs/plans/rust-server/hermes-task-sequence.md` §B intro and row RS-H10;
`docs/reports/RS_H08_PACKET_SCHEMA.md`, `RS_H09_COMPACT_PRIMITIVES.md` and their code;
`src/Allegiance.Core/Wire/{LogonRequest,LogonAck,Logoff,BuyLoadoutRequest,BuyLoadoutAck,
ExpandedPartData,ObjectSpotted,SetCluster,DevCompleted,SetBriefingText,PlayerInfo,StaticMapInfo,
ProjectileInstance,RankInfo,SetStartTime,SetTeamInfo,PlayerRescued,Ballot,CancelBallot,Vote,
ShipDelete,RandomizeTeams,ChatMessage,ChatData,ShipUpdate,ClientShipUpdate,TreasureSpawn,
DestroyTreasure,NewShipInstance,DropPart,SwapPart,Ping,ServerShipUpdate,ZtsBlob,WireWire,
FedMessageHeader}.cs`; native `src/Inc/Messages.h:30-284`.

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Declarations ids 1–35 except 26 (`wire/messages_001_035`), both directions, optional logon tails, player/ship records, chat `cb=0`, maximum strings, inactive framing, allocation-free | done | `src/Allegiance.Server.Rust/src/wire/messages_001_035.rs` (30 `schema!`/`schema_record!` declarations: 29 coded ids + the POSTER shape; `LogonRequest`'s P883/P894 tails; the nullable `zts0` chat tail; the embedded 47/39/52/44-byte records; raw loadout/persist/rank/map/ship blobs) + the var-kind extension in `src/Allegiance.Server.Rust/src/wire/schema.rs`; `wire_ids_1_35` 4/4 and `wire_alloc` 1/1 (0 heap allocations over 1,000 iterations of every family decode+encode); clippy `-D warnings` clean | 2026-12-06T16:04:51Z | 2026-12-06T16:44:32Z |
| 2. Per-ID oracle sheet (C# literal encode bytes, decode values, refusal class+message per id) | done | `tools/rs-oracle/schema/Ids1To35.cs` (extended the RS-H08 oracle; no new tool) → `corpus/schema-corpus.json` §`ids1_35`: 155 decode rows over 29 coded ids + a shape row for 27 (46 accept, 100 `ArgumentException`, 9 `ArgumentOutOfRangeException`); `wire_ids_1_35::every_sheet_row_matches_the_csharp_outcome` compares outcome, class, message, decode values, re-encoded length/SHA-256 and the round-trip flag; `python3 tools/rs-oracle/schema/check.py` → `schema corpus clean: 4 file(s) match the shipped C# oracle` | 2026-12-06T16:20:00Z | 2026-12-06T16:44:32Z |
| 3. Unchanged C# client input replay | done | Real 600-tick RS-H05b recording of the in-repo headless client (`tools/rs-oracle/runner record --config v1/warp.json --seed 74002 --script warp --tape .scratch/tapes/warp.alj`, journal switch `ALLEGIANCE_INBOUND_JOURNAL`) → 2,376 inbound packets; `tools/rs-oracle/schema/extract_client_frames.py` wrote `tests/Allegiance.Server.Rust.Tests/fixtures/wire-1-35-client-frames.json`: **1,174 distinct client→server frames** for LOGONREQ (1), CHATMESSAGE (23), SHIP_UPDATE (24) and PING (35); `wire_ids_1_35::unchanged_client_frames_decode_and_reencode_identically` decodes every frame and re-encodes it to the identical bytes | 2026-12-06T16:30:00Z | 2026-12-06T16:44:32Z |
| 4. Negative controls (one flipped field byte + one truncated tail per family, named by ID/field/offset) | done | `wire_ids_1_35::negative_controls_name_the_flipped_field_and_offset`: ten flipped field bytes (ids 2, 4, 7, 10, 15, 20, 23, 28, 33, 35) named by `schema::describe_difference` at the exact field and offset, plus eight truncated tails (1, 4, 7, 10, 15, 23, 28, 35) refusing with the sheet's C# class+message; the sheet also carries the C#-side `07-set-cluster-flipped-pad` and `09-briefing-bad-offset` rows | 2026-12-06T16:44:32Z | 2026-12-06T16:44:32Z |
| 5. Accounting sheet closes ids 1–35 except 26, inactive rows marked | done | `docs/plans/rust-server/ledger/wire-accounting.csv`: 32 `schema-proved` = 29 rows for ids 1–35 (27 newly proved this session + 9/35 re-evidenced from the RS-H08 proofs) + 76/78/176 proved earlier; 8 `frame-only` (27 POSTER keeps it: declared shape, no C# codec), inactive rows 18/27/31 keep `baseline_status=inactive` and name the reason; LF only | 2026-12-06T16:45:00Z | 2026-12-06T16:47:20Z |
| 6. Performance note: ns and allocations for the 5 most frequent ids | done | `cargo run --release --example ids_bench -- 1000000` and `schema-oracle --bench 200000` (Release): Rust 0 heap allocations (`wire_alloc`), table below | 2026-12-06T16:41:00Z | 2026-12-06T16:42:30Z |
| 7. Ledger and glossary | done | `GLOSSARY.md` RS-H10 bullet (`python3 tools/check-glossary-links.py` OK, 1496 paths); 8 `changes.csv` rows with `commit=PENDING` (classifier audit row + 7 owner-RS-H10 contract rows); ledger `README.md` accounting-vocabulary note | 2026-12-06T16:46:00Z | 2026-12-06T17:03:33Z |

No C# production file changed (`src/Allegiance.Server/`, `src/Allegiance.Core/`, clients untouched),
so no C# class tests or AOT publish were owed; the light gate still ran (below).
`src/Allegiance.Server.Rust/src/{net,transport,data,world,tick}*`, `tools/rs-igc-oracle/` (RS-H25 /
RS-H23) were not touched. No new crate, no new dependency.

## What changed

New production module:

- `src/Allegiance.Server.Rust/src/wire/messages_001_035.rs` — every declaration of ids 1–35
  except 26, the `CATALOG` row table (id / name / declared direction / inactive / size / C# and
  native citations) and the hand-written codecs the plain engine cannot express
  (`LogonRequest` with its optional tails, the loadout pair with its C#-ordered checks,
  `PlayerInfo`, `StaticMapInfo`, `RankInfo`, `ProjectileInstance`, `ObjectSpotted`,
  `NewShipInstance`).
- `src/Allegiance.Server.Rust/src/wire/schema.rs` — five var-item kinds (`zts` unchanged,
  plus `ztsn`, `zts0`, `blob`, `blobn`) and `read_blob`/`write_blob`/`blob_len`, so a nullable
  `CB_ZTS`, an absent-at-fixed-boundary `CB_ZTS` and a raw length-supplied blob are declarative
  (`var { … }`) instead of hand-coded. `#![forbid(unsafe_code)]` unchanged.
- `src/Allegiance.Server.Rust/src/wire.rs` — module docs/registration.

Tests, oracle, benchmark, docs:

- `tests/Allegiance.Server.Rust.Tests/wire_ids_1_35.rs` (4 tests: sheet/catalog/layout, every row,
  negative controls, unchanged-client replay), `wire_alloc.rs` (extended to the six shape families),
  `src/Allegiance.Server.Rust/Cargo.toml` (one `[[test]]` target, only mine),
  `examples/ids_bench.rs` (offline benchmark; never starts a backend).
- `tests/Allegiance.Server.Rust.Tests/fixtures/wire-1-35-client-frames.json` (203,425 B, real
  client frames + tape provenance).
- `tools/rs-oracle/schema/` — `Ids1To35.cs` (new, sheet + five-message bench),
  `Program.cs` (section wiring, 33 more hashed C# inputs), `schema-oracle.csproj` (one `Compile`),
  `extract_client_frames.py` (journal → fixture), `README.md`, `corpus/` regenerated.
- `docs/plans/rust-server/ledger/{wire-accounting.csv,changes.csv,README.md}`, `GLOSSARY.md`,
  this report.

## 1. Declarations and the engine extension

Ids 1–35 except 26 = 30 defined ids (the frozen crosswalk carries no row for 22, 25, 29 or 32 —
they are not FedMessage ids, `src/Allegiance.Core/Wire/FedMessageDumper.cs:14-23`). 22 are plain
`schema!` declarations; the other eight have a shape the
engine could not express and are hand-written around a `schema!`/`schema_record!` body, reusing the
engine's checked helpers so the envelope refusals are the same code path:

| id | message | declaration | why hand-written |
| --- | --- | --- | --- |
| 1 | LOGONREQ | `LogonRequestBody` (1128 B) + wrapper | four var items (three `ztsn`, one `blobn`) and the port's optional `P883`/`P894` tagged tails after the native blobs |
| 4 | BUY_LOADOUT | `BuyLoadoutRequestBody` (9 B, `blob` @4) + wrapper | raw `ShipLoadout`/`ExpandedPartData[]` blob; C# checks the var shape and the `c_cbLoadout` bound before reading; envelope is named “BUY_LOADOUT request” |
| 5 | BUY_LOADOUT_ACK | `BuyLoadoutAckBody` (9 B, `blob` @4) + wrapper | same blob, two packed flags; the ACK keeps C#'s laxer decode (no bound/span check) |
| 6 | OBJECT_SPOTTED | `ObjectSpottedBody` (12 B) + wrapper | C# requires **exactly** 12 bytes (`needs exactly …`), not `>=` |
| 10 | PLAYERINFO | `PlayerInfoBody` (68 B, `blob` @4) + wrapper | `rgPersistPlayerScores` (12 B × 0..20) must fill the buffer exactly; “needs at least” wording |
| 11 | STATIC_MAP_INFO | `StaticMapInfo` (8 B) + `StaticMapRecord` record | offset/count u16 pair, whole-44-byte-record flooring, `Invalid STATIC_MAP_INFO header/array` texts |
| 12 | PROJECTILE_INSTANCE | `ProjectileInstanceBody` (54 B) + wrapper | optional 2-byte launcher-type trailer (probe rounds: 56 B) |
| 13 | RANK_INFO | `RankInfo` (10 B) + `RankInfoEntry` record | `cRanks` vs blob consistency (`declares N ranks but blob is only …`) |
| 31 | NEW_SHIP_INSTANCE | `NewShipInstanceBody` (8 B, `blob` @4) + `DataShipIgc` record | the var item *is* the 52-byte ship body; inactive legacy codec |

The other 21 use `schema!` directly: LOGOFF (3), DEV_COMPLETED (8), SET_CLUSTER (7, the embedded
47-byte `ServerSingleShipUpdate` inline with the compact kinds), SET_START_TIME (14), SET_TEAM_INFO
(15), PLAYER_RESCUED (16), BALLOT (17), CANCEL_BALLOT (18), VOTE (19), SHIP_DELETE (20),
RANDOMIZE_TEAMS (21), CHATMESSAGE (23, nullable `zts0`), SHIP_UPDATE (24, the 39-byte
`ClientShipUpdate` inline), POSTER (27, inactive shape), TREASURE (28), DESTROY_TREASURE (30),
DROP_PART (33), SWAP_PART (34), plus PING (35) and SET_BRIEFING_TEXT (9) declared by RS-H08 in
`wire/messages.rs`.

`CATALOG` carries the `wire.csv` declared direction per id (`C`/`S`/`CS`) and the three inactive
rows (18 CANCEL_BALLOT — codec-only at the baseline; 27 POSTER — no codec; 31 NEW_SHIP_INSTANCE —
legacy codec). Every fixed region is declared byte-explicitly (padding included) and
`layout_covers` proves it in the test.

## 2. Per-ID oracle sheet

`schema-corpus.json` §`ids1_35` (generated only by the shipped C# codecs):

- `catalog` — 30 rows (id, message, direction, inactive).
- `messages` — 29 coded ids with the fixed/minimum size, the literal bytes and SHA-256; `shape` —
  POSTER (id 27, 36 B, `codec: null`).
- `decode` — **155 rows**. Per id: `typical`, `truncated`, `wrong-fmid`, `wrong-cbmsg` and (for a
  var item) `bad-var`; family rows: `01-logonreq-absent` (four null items → 1128 B), `-max`
  (64,000-char name → 65,129 B), `02-logonack-absent/-max` (65,514 chars → 65,535 B),
  `04/05-buy-loadout(-ack)-max` (20 parts), `10-playerinfo-max` (20 persist entries),
  `11-static-map-info-max` (1,489 records → 65,524 B), `13-rank-info-max` (1,819 records →
  65,494 B), `17-ballot-max` (65,510 chars → 65,535 B), `23-chatmessage-absent/-max`
  (65,506 chars → 65,535 B), a second `LOGONREQ` sample with the P883/P894 tails, a second
  `PROJECTILE_INSTANCE` (probe trailer, 56 B), a second `CHATMESSAGE` (null text), and the
  controls `07-set-cluster-flipped-pad`, `09-briefing-bad-offset`.
- Outcomes: 46 accept, 100 `System.ArgumentException`, 9 `System.ArgumentOutOfRangeException` —
  every class+message the shipped decoder raises, compared literally by the Rust test.

Per-id row counts (all 155 compared): 1:12, 2:7, 3:4, 4:6, 5:6, 6:4, 7:5, 8:4, 9:6, 10:6, 11:6,
12:8, 13:6, 14:4, 15:4, 16:4, 17:6, 18:4, 19:4, 20:4, 21:4, 23:12, 24:4, 28:4, 30:4, 31:5, 33:4,
34:4, 35:4.

The “all-optional-absent” case applies to the three ids that *have* an optional part — 1 (four
nullable items, both port tails omitted), 2 (null failure reason) and 23 (native null text, `cb = 0`);
every other id has no optional member, so its typical row *is* its all-absent row and the sheet does
not duplicate it. “Maximum strings/arrays” applies to the ids with a variable tail (1, 2, 4, 5, 10,
11, 13, 17, 23 — the 65,535-byte and native-cap rows above); a fixed-shape message has no larger
form, so its maximum is its typical row. Both facts are stated in the sheet's own
`values_omitted`/README notes rather than papered over with invented rows.

The max rows are compared by payload SHA-256 (not echoed back) plus the re-encoded length/SHA-256;
every other accepted row also compares the C# decode values key for key and the round-trip flag.

## 3. Unchanged client input replay

Provenance (the bytes are real, not synthesised):

```
$ cd tools/rs-oracle/runner
$ ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork dotnet exec bin/Debug/net10.0/rs-oracle-runner.dll \
      record --config v1/warp.json --seed 74002 --script warp --tape ../../../.scratch/tapes/warp.alj --ticks 600
[sample] ... sectorTransfers=14 ...
RECORDED 600 3907658 {"ticks":600,"tapeBytes":3907658,"arrivals":2382,"joins":3,"leaves":3,
 "drainedReceives":2375,"tieDrains":598,"tieFramePairs":3602,"refusedFrames":0,"carriedSegments":0,
 "maxDeferred":0,"sectorTransfers":14,"rotations":0}
```

The recorder is the RS-H05b config-boot path: real `Server.Boot(config)`, three in-repo headless
clients (`src/Allegiance.Bot`) on the real TCP transport, every admitted frame written as an
`InboundJournal` packet record (`RecPacket` 0x0004, journal v3, switch `ALLEGIANCE_INBOUND_JOURNAL`).
`extract_client_frames.py` walks the tape, splits each framed packet and keeps every distinct
message of ids 1–35 except 26:

```
$ python3 tools/rs-oracle/schema/extract_client_frames.py .scratch/tapes/warp.alj \
      tests/Allegiance.Server.Rust.Tests/fixtures/wire-1-35-client-frames.json \
      --config tools/rs-oracle/runner/v1/warp.json --seed 74002 --script warp
1174 distinct client frames, fmid [1, 23, 24, 35]
```

The fixture carries tape provenance (journal format 3, oracle SHA, config digest, tape SHA-256,
2,376 packets, 3 peers) and the frames (fmid, tick, peer, ordinal, length, hex). The tape itself
(3.9 MB) stays outside the repo: `~/allegiance-evidence/RS-H10/warp.alj`. The test decodes all
1,174 frames and re-encodes each to identical bytes; the LOGONREQ frame is the fixture identity
(`rs-h05b-0`, CDKey `rs-h05b-fixture-bearer`), not a real credential. POSITION_REQ (id 39) is in the
tape but belongs to RS-H12; chat, ping and ship-update frames are all present.

## 4. Negative controls

Ten flipped field bytes, each named by the production diagnostic:

```
id 2  LOGONACK       time_server   @8    bit0
id 4  BUY_LOADOUT    flags         @8    bit1
id 7  SET_CLUSTER    state_m       @8    bit0
id 10 PLAYERINFO     money         @36   bit0
id 15 SET_TEAM_INFO  side_id       @8    bit0
id 20 SHIP_DELETE    sdr           @8    bit0
id 23 CHATMESSAGE    chat_target   @12   bit0
id 28 TREASURE       amount        @42   bit0
id 33 DROP_PART      et            @6    bit0
id 35 PING           time_client   @4    bit0
```

Each must still decode, differ at exactly that (field, offset) by `describe_difference`, and the
decode→encode of the altered bytes must name the same field again. Eight truncated tails (ids 1, 4,
7, 10, 15, 23, 28, 35) must refuse with the sheet's C# class+message. The C#-side controls
`07-set-cluster-flipped-pad` (a non-zero pad byte at 17) and `09-briefing-bad-offset` (ib 9 → 0x8000)
are rows of the same sheet.

## 5. Accounting sheet

`docs/plans/rust-server/ledger/wire-accounting.csv` (157 rows, LF only):

```
$ python3 - <<'PY'
import csv, collections
rows = list(csv.DictReader(open("docs/plans/rust-server/ledger/wire-accounting.csv")))
print(len(rows), collections.Counter(r["rs_h08_status"] for r in rows))
PY
157 Counter({'pending H10+': 117, 'schema-proved': 32, 'frame-only': 8})
```

- ids 1–35 except 26 → `schema-proved` (29 rows; 18 and 31 are inactive but keep their codec rows
  marked `baseline_status=inactive` with the reason in the evidence column). 9 and 35 were already
  `schema-proved` from RS-H08; their evidence now names the RS-H10 declaration.
- 27 POSTER → stays `frame-only`: the inactive row has a declared 36-byte shape (`layout_covers`)
  but no C# codec and no producer, so there is no C# byte row to prove.
- The other three `schema-proved` rows are outside this range and unchanged: 76 SIDE_ATTRIBUTE_CHANGE
  and 78 SINGLE_SHIP_UPDATE (owning RS-H13), 176 HEAVY_SHIPS_UPDATE (owning RS-H15).
- The only status change beyond those rows is 31 NEW_SHIP_INSTANCE moving `frame-only` →
  `schema-proved` (the inactive legacy codec now has a declaration and corpus rows); every other
  row is untouched.

## 6. Performance note

Rust: `cargo run --release --example ids_bench -- 1000000` (thin LTO, 1 CGU), 16:41Z.
C#: `schema-oracle --bench 200000`, Release build, 16:42Z. Same host, one run each; the sub-10 ns
cases vary run to run (an earlier Rust run gave PING 0.8/6.3 ns).

| message | size | Rust encode | Rust decode | Rust alloc | C# encode | C# decode | C# alloc (enc/dec) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| PING (35) | 16 B | 0.7 ns | 5.9 ns | 0 | 38.2 ns | 42.0 ns | 40 / 32 B |
| SHIP_UPDATE (24) | 48 B | 2.4 ns | 7.7 ns | 0 | 41.2 ns | 52.9 ns | 72 / 120 B |
| SET_CLUSTER (7) | 54 B | 2.7 ns | 8.2 ns | 0 | 45.5 ns | 58.4 ns | 80 / 144 B |
| CHATMESSAGE (23) | 40 B | 4.7 ns | 8.1 ns | 0 | 187.9 ns | 72.0 ns | 320 / 96 B |
| PLAYERINFO (10) | 80 B | 3.0 ns | 17.5 ns | 0 | 194.9 ns | 157.4 ns | 136 / 136 B |

The Rust decode borrows the input (`Cow::Borrowed` for var items) and stores compact payloads as
their wire bytes, so no path allocates; `wire_alloc` proves it with a sensitised counter over 1,000
iterations of every family. The C# encoders allocate their result and the C# decoders allocate the
object graph (a `List` per record blob), as the production paths do.

## 7. Ledger and glossary

- `GLOSSARY.md` — one RS-H10 bullet naming the module, the engine kinds, the oracle sheet, the
  replay fixture, the tests, the benchmark and this report;
  `python3 tools/check-glossary-links.py` → `GLOSSARY.md link check OK (1496 distinct paths checked)`.
- `docs/plans/rust-server/ledger/changes.csv` — 8 rows with **`PENDING` in the commit column**: one
  classifier audit row (`no watched path changed (20 file(s) outside the watched set)`) plus seven
  owner-RS-H10 contract rows (declarations, the var-kind engine extension, LOGONREQ tails,
  CHATMESSAGE nullable tail, oracle/tooling, tests/measurement, accounting sheet).
- `docs/plans/rust-server/ledger/README.md` — RS-H10 accounting-vocabulary note (27 stays
  frame-only, inactive rows keep their baseline status).

```
$ python3 tools/rs-oracle/classify_changes.py --from 3d430618 --to WORKTREE --audit-clean
PENDING,no watched path changed (20 file(s) outside the watched set),none,n/a (the diff intersects no contract path),n/a,none,RS-H01 catch-up,next review (<=2 working days),,,outstanding
$ grep -c "^PENDING," docs/plans/rust-server/ledger/changes.csv      # 8
$ grep -c "RS-H10"   docs/plans/rust-server/ledger/changes.csv      # 7
```

## Verification

All Rust commands run in `src/Allegiance.Server.Rust` with `CARGO_HOME=<worktree>/.scratch/cargo-home`
and, for the workspace runs, `TMPDIR=/tmp`.

```
$ cargo fmt --check --all                              # 17:03Z, exit 0 (clean)
$ cargo clippy --workspace --all-targets --locked -- -D warnings
    Finished `dev` profile [unoptimized + debuginfo] target(s) in 0.06s   # exit 0
$ cargo test --workspace --locked --no-fail-fast       # 3 runs, TMPDIR=/tmp, 16:47:42Z / 16:49:00Z / 16:50:17Z
    run 1/2/3, identical: 23 targets green, 69 `test result` lines (23 × 3),
    wire_ids_1_35 4 passed, wire_alloc 1 passed, wire_schema 11, wire_compact 8,
    catalog_tables 8 (passes with TMPDIR=/tmp), population 6 (the long target),
    every other target green; 0 failed in every run
$ cargo test --locked --test wire_ids_1_35             # 3× alone: 4 passed each (16:52Z)
$ cargo test --locked --test wire_alloc                # 3× alone: 1 passed each (16:52Z)
# final re-run 17:04:52Z after the last documentation edit: wire_ids_1_35 4 passed, wire_alloc 1 passed
$ cargo deny --locked check                            # cargo-deny not installed on this host
```

C# / tools gate:

```
$ dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
Build succeeded.  0 Warning(s)  0 Error(s)                        # 49.53 s
$ MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 bash tools/build-tools.sh
build-tools: all 170 tool projects built                          # includes tools/rs-oracle/schema-oracle.csproj
$ python3 tools/rs-oracle/bundles/check.py                        # RS-H06 bundle
bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match
$ python3 tools/rs-oracle/schema/check.py                         # RS-H08/H09/H10 corpus drift
schema corpus clean: 4 file(s) match the shipped C# oracle
$ python3 tools/check-glossary-links.py
GLOSSARY.md link check OK (1496 distinct paths checked).
```

`docker compose config` was not run: no service, store, port, volume, env var or healthcheck changed
(this session adds no app and touches no `docker/` file).

### Continuation re-verification (2026-12-06T17:12–17:32Z)

After the context hand-off the gate was re-run on the same working tree (report edits only; no
production, test, oracle or ledger change):

```
$ cargo fmt --check --all                              # exit 0, clean
$ cargo clippy --workspace --all-targets --locked -- -D warnings
    Finished `dev` profile in 5.78s                     # exit 0
$ TMPDIR=/tmp cargo test --workspace --locked --no-fail-fast   # 3 runs, 17:13 / 17:14 / 17:15Z
    23 targets per run, 69 `test result: ok` lines, 0 failed;
    wire_ids_1_35 4 passed, wire_alloc 1 passed
$ cargo test --locked --test wire_ids_1_35             # 3× alone: 4 passed each
$ cargo test --locked --test wire_alloc                # 3× alone: 1 passed each
$ cargo run --release --example ids_bench -- 200000    # 0 heap allocations per operation
    PING 0.7/5.8  SHIP_UPDATE 2.3/7.4  SET_CLUSTER 2.6/7.8  CHATMESSAGE 4.4/7.8  PLAYERINFO 2.9/17.5 ns
$ dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
    Build succeeded.  0 Warning(s)  0 Error(s)         # 1m 02.93s
$ MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 bash tools/build-tools.sh
    build-tools: all 170 tool projects built
$ python3 tools/check-glossary-links.py               # OK, 1496 distinct paths
$ python3 tools/rs-oracle/schema/check.py             # schema corpus clean: 4 file(s)
$ python3 tools/rs-oracle/bundles/check.py            # 19 hashed payload files match
$ python3 tools/rs-oracle/classify_changes.py --from 3d430618 --to WORKTREE --audit-clean
    PENDING,no watched path changed (20 file(s) outside the watched set),...
$ cargo deny --locked check                           # cargo-deny not installed on this host
```

The fixture re-check reads 1,174 frames (fmid 1:3, 23:6, 24:568, 35:597; 3 peers, 2,376 packets),
matching §3. The one MSB3026 warning seen in a `schema/check.py` transcript was a transient
file-copy retry (it builds while the solution build was copying `Allegiance.Core.dll`); the
solution build's own run logged 0 warnings as above.

### Pre-existing failure (not this task)

`tests/Allegiance.Server.Rust.Tests/catalog_tables.rs::every_independent_csharp_catalog_outcome_matches`
(the `plans-collation-directory` plan-ordering tie) is the already-diagnosed, separately owned failure
named in the brief: it fails when `TMPDIR` is on ext4 and passes with `TMPDIR=/tmp`. The three
workspace runs above used `TMPDIR=/tmp`, where it is green (8 passed, every run); it is not edited
here.

## Remaining deltas / notes

- ID 26 EXPORT is RS-H11; ids 36+ are RS-H12+; handlers/semantics/networking are later phases.
- POSITION_REQ (39) frames exist in the replay tape but are out of this task's range (RS-H12).
- `PROJECTILE_INSTANCE` keeps the C# natural-alignment assumption (2 pad bytes at 10) and the
  optional launcher-type trailer; the sheet proves both lengths.
- `POSTER` (27) has no C# codec, so its row stays `frame-only`; only the declared shape is proven.
- No commits, pushes or stash; no secrets, personal emails, absolute home paths or media in code
  (the fixture carries only the in-repo fixture identity). Raw tapes/logs live outside the repo in
  `~/allegiance-evidence/RS-H10/`.
