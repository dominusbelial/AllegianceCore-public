# RS-H11 — Rust server port: EXPORT (wire ID 26) — eight subtypes by object type and payload shape

Started: **2026-12-06T18:32:55Z** (`date -u`, before the first edit; the report file was created
at the same time). Finished: **2026-12-06T19:21Z** (`date -u`; the final workspace re-run after the last code edit
finished at 19:18:26Z, the edits after it are this report).

Base: master **3d430618** + RS-H25 + RS-H10, merged as **9f6134f9** in this worktree. Oracle C#
SHA: **85ec8623** (`tools/rs-oracle/manifest/manifest.json`).

Runs on the **hermes lane**; nothing committed, pushed or stashed — every change is in the working
tree of this worktree. Rust 1.95.0 from `~/.cargo/bin`, `CARGO_HOME=<worktree>/.scratch/cargo-home`,
workspace tests with `TMPDIR=/tmp` (the ext4 `TMPDIR` catalog failure is the pre-existing one noted
in the RS-H10 report).

Sources read: `AGENTS.md`; `GLOSSARY.md` (Rust server port); `docs/plans/RUST_SERVER_PLAN.md` §4
(wire, byte/refusal goldens), §5 (allocation), §6 (repository/CI);
`docs/plans/rust-server/hermes-task-sequence.md` row RS-H11; `docs/reports/RS_H08_PACKET_SCHEMA.md`,
`RS_H09_COMPACT_PRIMITIVES.md`, `RS_H10_WIRE_IDS_1_35.md` and their code;
`src/Allegiance.Core/Wire/Export{Ship,Station,Mine,Probe,Asteroid,Warp,BuildingEffect,Cluster}.cs`,
`Data{Mine,Probe,BuildingEffect}Export.cs`, `PartData.cs`,
`src/Allegiance.Core/Data/Data{Ship,Station,Asteroid,Warp,Cluster}IGC` payloads, the inline
dispatch in `src/Allegiance.ClientCore/Session/ConnectionSession.cs:1716-1744` and
`src/Allegiance.Bot/Bot.cs:2311-2336`; native `src/Inc/Messages.h:240-243` and
`src/Igc/igc.h:114-160`.

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. EXPORT declarations (`wire/export`): envelope + all eight subtypes as `schema!`/`schema_record!`, discriminated exactly as C# discriminates (object type and payload shape/length), both directions, allocation-free, RS-H09 kinds reused | done | `src/Allegiance.Server.Rust/src/wire/export.rs` (33 KB: `ExportEnvelope` `schema!`, `ShipExport` + `DataShipIgc`/`PartRecord`, `StationExport`, `MineExport`, `ProbeExport`, `AsteroidExport`, `WarpExport`, `BuildingEffectExport`, `ClusterExport` and the `decode` dispatch on the offset-8 int32); `schema_record!` gained an optional `pads` block (`wire/schema.rs`, 73 lines); `DataShipIgc` now declares its pads at 39/50; `sheet_catalog_and_declarations_agree` proves `layout_covers` over the envelope and all nine records; `wire_alloc` proves 0 heap allocations over 1,000 iterations of all eight decode+encode pairs; clippy `-D warnings` clean | 2026-12-06T18:32:55Z | 2026-12-06T18:41:46Z |
| 2. Oracle sheet: per subtype typical/maximal/minimal literal bytes + decode values + refusal class+message for wrong object type, no-subtype length, truncated payload, bad var offset/length; Rust equals C# byte for byte | done | `tools/rs-oracle/schema/Export26.cs` (extended the RS-H08 oracle, no new tool) → `corpus/schema-corpus.json` §`export26`: 8 catalog rows, 8 typical message rows, **103 decode rows** (32 accept, 60 `System.ArgumentException`, 9 `System.ArgumentOutOfRangeException`, 2 `ignored`); `wire_export_26::every_sheet_row_matches_the_csharp_outcome` compares outcome, class, message, every decode value, re-encoded length/SHA-256 and the round-trip flag; `python3 tools/rs-oracle/schema/check.py` → `schema corpus clean: 4 file(s) match the shipped C# oracle` | 2026-12-06T18:41:46Z | 2026-12-06T18:49:58Z |
| 3. Eight independent positive fixtures: one real EXPORT per subtype from a running C# server's outbound stream | done | `tools/rs-oracle/runner capture` (new mode in the RS-H05b config-boot runner, `ExportCapture.cs`, config `tools/rs-oracle/runner/v1/exports.json`) boots the production `Server.Boot`, runs three real bot peers on TCP and writes the server's own capture sink (`ServerConfig.CapturePath`, `CaptureStream` `S` frames): **2,133 sent packets**, 60 ticks → `tests/Allegiance.Server.Rust.Tests/fixtures/wire-26-export-frames.json` (3,187 B, capture SHA-256 `e8bf032d…`, config SHA-256 `431efc93…`, seed 74002) with 8 frames (OT_ship 64, OT_station 100, OT_mine 44, OT_probe 48, OT_asteroid 156, OT_warp 120, OT_buildingEffect 68, OT_cluster 104); `wire_export_26::eight_positive_fixtures_decode_and_reencode_identically` decodes and re-encodes all eight to identical bytes | 2026-12-06T18:49:58Z | 2026-12-06T18:56:15Z |
| 4. Negative controls: wrong object type and truncated variant per subtype plus one flipped field byte, each named (subtype, field, offset) | done | `wire_export_26::negative_controls_name_the_flipped_field_and_offset`: eight flipped field bits named by `schema::describe_difference` (ship hull_id @18, station cluster_id @64, mine time0 @24, probe probe_id @28, asteroid asteroid_id @78, warp warp_id @12, buildingEffect time_start @12, cluster star_seed @12); eight truncated variants (FixedSize−1) refusing with the codec's minimum-length message; eight dispatch-level wrong-object-type rows naming the other codec's refusal; eight direct-codec `objecttype=` refusals; the ship body checks (`partsOffset`, `nParts`, `pilotType`, a no-subtype payload length); the two shapes C# skips (`ignored`) | 2026-12-06T18:56:32Z | 2026-12-06T18:56:32Z |
| 5. Accounting sheet closes ID 26 | done | `docs/plans/rust-server/ledger/wire-accounting.csv` row 26 = `schema-proved` with the declaration, corpus rows and fixture named; 157 rows, `Counter({'pending H10+': 116, 'schema-proved': 33, 'frame-only': 8})`, LF only | 2026-12-06T18:57:17Z | 2026-12-06T18:57:17Z |
| 6. Performance note: decode/encode ns and allocations for ExportShip and ExportStation, Rust vs C# | done | `cargo run --release --example export_bench -- 1000000` (Rust 8.6/9.2 ns ship, 6.6/4.2 ns station, **0 heap allocations**) vs `schema-oracle --bench 200000` (C# 331.3/254.0 ns + 176/152 B ship, 251.0/133.2 ns + 272/352 B station); table in §6 | 2026-12-06T18:54:49Z | 2026-12-06T18:54:49Z |
| 7. Ledger and glossary: glossary bullet, `changes.csv` rows (owner RS-H11) via `classify_changes.py --audit-clean`, `PENDING` in the commit column | done | `GLOSSARY.md` RS-H11 bullet (`python3 tools/check-glossary-links.py` → OK, 1507 paths); `docs/plans/rust-server/ledger/changes.csv`: 8 `PENDING` rows (1 classifier audit row + 7 owner-RS-H11 rows), `grep -c '^PENDING,'` = 8, `grep -c RS-H11` = 7; ledger `README.md` accounting-vocabulary note; `tools/rs-oracle/schema/README.md` and `tools/rs-oracle/runner/V1.md` extended | 2026-12-06T18:57:17Z | 2026-12-06T19:10:00Z |

No C# production file changed (`src/Allegiance.Server/`, `src/Allegiance.Core/`, clients untouched),
so no C# class tests or AOT publish were owed; the light gate still ran (below).
`src/Allegiance.Server.Rust/src/{net,transport}*`, `ingress*`, `{data,world,tick}*`,
`tools/rs-igc-oracle/`, `tools/rs-tcp-oracle/` were not touched. No new crate, no new dependency.

## What changed

New production module:

- `src/Allegiance.Server.Rust/src/wire/export.rs` — `ExportEnvelope` (`schema!`: header, the
  `exportData` var item, the 4-byte `objecttype`), the payload `schema_record!` declarations
  (`PartRecord`, `StationRecord`, `AsteroidRecord`, `WarpRecord`, `ClusterRecord`, `ProbeRecord`,
  `MineRecord`, `BuildingEffectRecord`, reusing `DataShipIgc`), `ShipExport` (variable
  `DataShipIGC + PartData[]` body, hand-written around the engine), the seven fixed-payload
  subtypes via a `fixed_export!` macro, byte-exact C# writers (`encode_wire`, zero-padded names,
  `activeF` forced false), the `SUBTYPES` catalog and `decode` — the consumers' dispatch on the
  int32 at offset 8, with `Export::Unhandled`/`Export::Short` for the shapes C# skips.
- `src/Allegiance.Server.Rust/src/wire/schema.rs` — `schema_record!` accepts an optional
  `pads { n @ off, … }` block (Pad fields, zero on encode), so a C++-aligned payload struct proves
  its layout with `layout_covers`; the existing no-pads form is unchanged.
- `src/Allegiance.Server.Rust/src/wire/messages_001_035.rs` — `DataShipIgc` declares its pads at
  39 and 50 (the C# `DataShipIGC` alignment gaps); RS-H10's `NewShipInstance` keeps using it.
- `src/Allegiance.Server.Rust/src/wire.rs` — module registration/doc.

Tests, oracle, capture, benchmark, docs:

- `tests/Allegiance.Server.Rust.Tests/wire_export_26.rs` (4 tests), `wire_alloc.rs` (extended to
  the eight EXPORT subtypes), `src/Allegiance.Server.Rust/Cargo.toml` (one `[[test]]` target),
  `examples/export_bench.rs` (offline benchmark; never starts a backend).
- `tests/Allegiance.Server.Rust.Tests/fixtures/wire-26-export-frames.json` (3,187 B: eight real
  server-outbound EXPORT messages + capture/config SHA-256, oracle SHA, seed, peer count).
- `tools/rs-oracle/schema/Export26.cs` (new sheet), `Program.cs` (section wiring, 17 more hashed
  C# inputs, bench, console line), `schema-oracle.csproj` (one `Compile`), `README.md`,
  `corpus/` regenerated.
- `tools/rs-oracle/runner/ExportCapture.cs` (new `capture` mode), `Program.cs` (one dispatch case +
  usage line), `v1/exports.json` (v1 file-map config, no absolute path), `V1.md`.
- `docs/plans/rust-server/ledger/{wire-accounting.csv,changes.csv,README.md}`, `GLOSSARY.md`,
  this report.

## 1. Declarations and the C# discrimination

EXPORT is native `DEFINE_FEDMSG(S, EXPORT, 26)` + `FM_VAR_ITEM(exportData)` + `ObjectType
objecttype` (`src/Inc/Messages.h:240-243`). `ObjectType` is the native `short`
(`src/Igc/igc.h:114`) but every C# EXPORT codec carries it as a 4-byte `[v1_enum]` `int32` at
message offset 8, and both C# consumers branch on exactly that word
(`ConnectionSession.cs:1726-1744`, `Bot.cs:2320-2336`):

```csharp
int ot = BitConverter.ToInt32(m.AsSpan(8, 4));
if (ot == ExportShip.OtShip) ... else if (ot == ExportCluster.OtCluster) ...
```

So the Rust dispatch is:

```rust
if buf.len() < ENVELOPE_SIZE { return Ok(Export::Short { length: buf.len() }); }   // C# skips it
let object_type = read_i32(buf, 8);
match object_type {
    OT_SHIP => Export::Ship(ShipExport::decode(buf)?),            // 0
    OT_STATION => Export::Station(StationExport::decode(buf)?),   // 1
    OT_MINE => ...                                                // 3
    OT_PROBE => ...                                               // 4
    OT_ASTEROID => ...                                            // 5
    OT_WARP => ...                                                // 7
    OT_BUILDING_EFFECT => ...                                     // 11
    OT_CLUSTER => ...                                             // 13
    other => Export::Unhandled { object_type: other },            // C# skips it
}
```

Once a codec is chosen it applies the C# checks in C# order — minimum length (`EXPORT station
needs >= 100 bytes, got N`), `expected EXPORT fmid=26, got X`, `cbmsg=X != buffer length N`,
`objecttype=X != OT_station 1 (this codec only emits stations)`, the payload-shape check
(`exportData cb=X != DataStationIGC 88`, or for the ship the
`DataShipIGC(52) + a whole PartData(5) tail` form), then the ship body's `partsOffset`,
`nParts`-vs-tail and `pilotType` checks. `Export::Short`/`Export::Unhandled` reproduce the two
shapes C# skips without a refusal (a message under 12 bytes, or an `objecttype` outside the
eight). The native marker is `S`: the C# server encodes, the C# clients decode — both halves are
declared; there is no client→server producer at the baseline.

Fixed regions are declared byte-explicitly (including the C++ alignment pads at station 87,
asteroid 113-115, warp 57-59/106-107, cluster 90-91, probe 19/33-35, mine 19/30-31, ship 39/50)
and the sheet test proves `layout_covers` for the envelope and all nine records:

```
$ cargo test --locked --test wire_export_26 sheet_catalog_and_declarations_agree
test sheet_catalog_and_declarations_agree ... ok
```

No EXPORT payload field is a quantized/compact primitive: every member of the eight payload
structs is a plain scalar, a fixed array or a fixed `char[N]` (the RS-H09 kinds are reused by the
ship-update messages, not here), which is why these records are `schema_record!` scalars rather
than compact kinds — the C# payload structs have no `BytePercentage`/`Compact*` member.

Payload encoders reproduce the C# writers, not just the decoded values: fixed `char[N]` names are
written up to the first NUL and zero-padded (`zero_after_nul`), `DataClusterIGC.activeF` is
**forced false** (`src/Igc/clusterIGC.cpp:494`), and `DataShipIGC`'s never-on-the-wire body fields
(`dwPrivate = 0`, `partsOffset = 52`, `abmOrders = 0`, `baseObjectID = -1`, the three counters 0)
are constants, exactly as `ExportShip.Encode` writes them.

Allocation: `wire_alloc` (single-test binary, counting allocator, sensitised with a plain `Vec`
first) decodes through the dispatch and re-encodes one typical message of **every** subtype 1,000
times with **0** heap allocations.

## 2. Per-subtype oracle sheet

`schema-corpus.json` §`export26`, generated only by the shipped C# codecs:

- `catalog` — 8 rows: `objectType`, subtype, payload size, minimum message length, C# codec,
  native struct.
- `messages` — each subtype's typical literal bytes, length and SHA-256.
- `decode` — **103 rows**: per subtype a `typical`, a `minimal` (empty names/zeroed ids) and a
  `maximal` (longest names, `nParts = 255` ship → 1,339 B), then `truncated` (`FixedSize − 1`),
  `wrong-fmid`, `wrong-cbmsg`, `bad-var-ib`, `bad-var-cb`, `bad-payload-length`,
  `codec-objecttype` (the codec called directly with a foreign `objecttype`) and
  `dispatch-objecttype` (the consumers' branch picking the other codec), plus one
  `flipped-<field>` control per subtype; then the ship body checks
  (`payload-shape`, `parts-offset`, `nparts-disagree`, `pilot-type`, `bad-var-length`) and the two
  skipped shapes (`unknown-object-type`, `short-message`).

Outcomes: **32 accept, 60 `System.ArgumentException`, 9 `System.ArgumentOutOfRangeException`,
2 `ignored`**. Accepted rows compare every decode value key for key (floats as raw IEEE bits),
the re-encoded length, its SHA-256 and `round_trip_equal`; refused rows compare the class and the
literal message; skipped rows compare the dispatch outcome. The Rust test:

```
$ cargo test --locked --test wire_export_26
running 4 tests
test eight_positive_fixtures_decode_and_reencode_identically ... ok
test sheet_catalog_and_declarations_agree ... ok
test negative_controls_name_the_flipped_field_and_offset ... ok
test every_sheet_row_matches_the_csharp_outcome ... ok
test result: ok. 4 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.01s
```

**Mismatches: none.** No accepted row differs in a single byte (all 32 round-trip rows are
byte-identical), so there is no "subtype, length, first differing offset" line to print; the test
would fail with the case name and the differing field if any appeared. The corpus receipt:

```
$ python3 tools/rs-oracle/schema/check.py
schema corpus: 3 messages, 14 decode rows, 11 packet rows, 103 EXPORT(26) rows, 74 compact record rows, 4 compact message rows, 9 compact refusal rows; SHA-256 receipt written
schema corpus clean: 4 file(s) match the shipped C# oracle
```

Producer rows also exist in the sheet by construction (every `messages`/`typical` row is the
shipped encoder's output, and the clamp/truncation cases live in the maximal rows: 24-char ship
name with 255 parts, 25/13-char names in the fixed records, `uint.MaxValue` timestamps and 32767
ids), so both the server half (encode) and the client half (decode) are compared.

## 3. The eight positive fixtures

Provenance — real server→client bytes, not synthesised:

```
$ cd /home/domingo/wt-rs-h11
$ ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork dotnet exec \
      tools/rs-oracle/runner/bin/Debug/net10.0/rs-oracle-runner.dll capture \
      --config tools/rs-oracle/runner/v1/exports.json \
      --capture ~/allegiance-evidence/RS-H11/export.cap \
      --out tests/Allegiance.Server.Rust.Tests/fixtures/wire-26-export-frames.json \
      --seed 74002 --oracle-sha 85ec8623c1cb4c50a5293a970bb340ddee1530ec
[mine] ship 8098 deployed -> EXPORT(26)/OT_mine 1 pos ... -> 2 same-side peer(s)
[probe] ship 8098 deployed -> EXPORT(26)/OT_probe 2 pos ... side 0 -> 2 same-side peer(s)
[build] building effect started on asteroid 7901 (station Outpost (Lt)) -> EXPORT(26)/OT_buildingEffect(11) to 3 informed peer(s)
[shutdown] clean: 60 ticks, 0 overruns
EXPORT frames: 8 subtype(s), 0, 1, 3, 4, 5, 7, 11, 13
```

Where the bytes came from, exactly: the runner's new `capture` mode (an additive mode of the
RS-H05b config-boot runner; its `record` mode still works, see Verification) loads
`tools/rs-oracle/runner/v1/exports.json` through the production `ServerConfigLoader`, boots the
production `Server.Boot(config)` on the file map `XXV_simple.igc`, sets the missions to
`MissionStage.Started`, and connects **three real in-repo headless clients** (`src/Allegiance.Bot`)
over the real TCP transport, driving their real logon → ack → `POSITION_REQ` → `SET_CLUSTER` flow.
The bytes are the packets the server itself sent: `config.CapturePath` makes the server's own
`--capture` sink write every send with the `CaptureStream` framing (`S` marker + length + the
`FedPacket` bytes, `Server.Lifecycle.cs:1149-1203`). The join burst carries cluster/station/warp/
asteroid exports (`Server.Lobby.cs:5527-5601`); the ship export is the teammate broadcast to the
same-side peer; mine, probe and building effect are triggered through the same public Sim entry
points the live wire tests use (`Ship.DeployMine`, `Ship.DeployProbe`,
`Sector.StartBuildingEffect`) after the deployer undocks. The fixture carries the capture's and the
config's SHA-256, the oracle SHA, the seed, the peer count, the 2,133 sent packets and each frame's
length/hex; the raw 125 KB capture stays outside the repo in
`~/allegiance-evidence/RS-H11/export.cap`.

The fixture frames:

| subtype | objecttype | length | packet index |
| --- | --- | --- | --- |
| OT_ship | 0 | 64 | 19 |
| OT_station | 1 | 100 | 376 |
| OT_cluster | 13 | 104 | 344 |
| OT_warp | 7 | 120 | 345 |
| OT_asteroid | 5 | 156 | 353 |
| OT_mine | 3 | 44 | 1761 |
| OT_probe | 4 | 48 | 1766 |
| OT_buildingEffect | 11 | 68 | 1768 |

`eight_positive_fixtures_decode_and_reencode_identically` decodes each with `export::decode`
(asserting the dispatcher picks the named subtype) and re-encodes it to identical bytes.

## 4. Negative controls

One flipped field bit per subtype (decode still accepts; the production diagnostic names the
declared field at the exact byte and bit; the shipped codecs' own messages carry the refusals):

```
OT_ship            hull_id      len=74   first-diff offset=18 field-byte 03->02
OT_station         cluster_id   len=100  first-diff offset=64 field-byte 02->03
OT_mine            time0        len=44   first-diff offset=24 field-byte 00->01
OT_probe           probe_id     len=48   first-diff offset=28 field-byte 06->07
OT_asteroid        asteroid_id  len=156  first-diff offset=78 field-byte 4d->4c
OT_warp            warp_id      len=120  first-diff offset=12 field-byte 05->04
OT_buildingEffect  time_start   len=68   first-diff offset=12 field-byte 00->01
OT_cluster         star_seed    len=104  first-diff offset=12 field-byte 40->41
```

(The table is the sheet's own bytes vs its typical row; the Rust test regenerates the same
`(field, offset, bit)` with `schema::describe_difference` over the declaration's `FieldDesc`s and
requires `bit == 0`.)

Truncated variants: one byte short of each subtype's minimum length — `EXPORT needs >= 64 bytes,
got 63`, `EXPORT station needs >= 100 bytes, got 99`, `EXPORT mine needs >= 44 bytes, got 43`,
`EXPORT probe needs >= 48 bytes, got 47`, `EXPORT asteroid needs >= 156 bytes, got 155`,
`EXPORT warp needs >= 120 bytes, got 119`, `EXPORT buildingEffect needs >= 68 bytes, got 67`,
`EXPORT cluster needs >= 104 bytes, got 103`.

Wrong object type, both ways C# can meet it:

- dispatch level (a valid payload labelled with another subtype's constant → the chosen codec's
  refusal), 8 rows, e.g. `EXPORT station needs >= 100 bytes, got 74` (ship bytes labelled
  station), `exportData cb=144 != DataStationIGC 88` (asteroid bytes labelled station);
- codec level (the subtype's `Decode` called directly with a foreign `objecttype`), 8 rows, e.g.
  `objecttype=1 != OT_ship 0 (this codec only emits ships)`.

Payload lengths that match no subtype, in the shipped codec's words: `exportData cb=88 is not
DataShipIGC(52) + a whole PartData(5) tail`, `partsOffset=50 != DataShipSize 52`,
`nParts field=3 disagrees with tail length implied by cb (2)`, `pilotType=11 != c_ptPlayer 10`.
Bad var offset/length: `ArgumentOutOfRangeException` ("Specified argument was out of the range of
valid values.") for a shifted `ib` and for a shape-valid `cb` whose span runs past the message.
And the two shapes C# skips rather than refuses: `objecttype=99` and an 8-byte EXPORT land in
`Export::Unhandled` / `Export::Short`.

## 5. Accounting sheet

`docs/plans/rust-server/ledger/wire-accounting.csv` (157 rows, LF only):

```
$ python3 - <<'PY'
import csv, collections
rows = list(csv.DictReader(open("docs/plans/rust-server/ledger/wire-accounting.csv")))
print(len(rows), collections.Counter(r["rs_h08_status"] for r in rows))
PY
157 Counter({'pending H10+': 116, 'schema-proved': 33, 'frame-only': 8})
```

Row 26 (`EXPORT`, `baseline_status=output`, `owning_rs_h=RS-H11`) moved `pending H10+` →
`schema-proved`, with the declaration, the `export26` corpus rows and the eight real fixtures in
the evidence column. No other row changed (RS-H10's numbers move by exactly this one row).

## 6. Performance note

Rust: `cargo run --release --example export_bench -- 1000000` (thin LTO, 1 CGU; 18:54Z).
C#: `schema-oracle --bench 200000`, Release build (18:52Z). Same host, one run each.

| subtype | size | Rust encode | Rust decode | Rust alloc | C# encode | C# decode | C# alloc (enc/dec) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| EXPORT/OT_ship | 74 B (2 parts) | 8.6 ns | 9.2 ns | 0 | 331.3 ns | 254.0 ns | 176 / 152 B |
| EXPORT/OT_station | 100 B | 6.6 ns | 4.2 ns | 0 | 251.0 ns | 133.2 ns | 272 / 352 B |

The Rust decode borrows the blob (`Cow::Borrowed` for the ship's `PartData[]` tail, plain records
for the fixed payloads) and the encode writes into the caller's buffer, so no path allocates;
`wire_alloc` proves it for all eight subtypes. The C# encoders allocate their result array and
the C# decoders allocate the object graph (float arrays per record, a `List<PartData>` for the
ship), as the production paths do.

## 7. Ledger and glossary

- `GLOSSARY.md` — one RS-H11 bullet naming the module, the eight subtypes, the dispatch, the
  byte-exact C# writers, the oracle sheet, the real fixtures, the tests and the benchmark;
  `python3 tools/check-glossary-links.py` → `GLOSSARY.md link check OK (1507 distinct paths checked)`.
- `docs/plans/rust-server/ledger/changes.csv` — appended the `classify_changes.py --audit-clean`
  classifier row plus seven owner-RS-H11 contract rows, all with **`PENDING` in the commit
  column**: the declarations, the `schema_record!` pads extension, the `DataShipIgc` pads, the
  oracle sheet, the runner capture mode + `v1/exports.json`, the tests/benchmark, the accounting
  sheet + glossary + report.

```
$ python3 tools/rs-oracle/classify_changes.py --from 9f6134f9 --to WORKTREE --audit-clean
commit,symbol_contract,direction_or_parity_id,native_citation_or_port_only_reason,fixture,impact,task_owner,due_cycle,implemented_sha,verifier,status
PENDING,no watched path changed (19 file(s) outside the watched set),none,n/a (the diff intersects no contract path),n/a,none,RS-H01 catch-up,next review (<=2 working days),,,outstanding
$ grep -c "^PENDING," docs/plans/rust-server/ledger/changes.csv      # 8
$ grep -c "RS-H11"   docs/plans/rust-server/ledger/changes.csv       # 7
```

- `docs/plans/rust-server/ledger/README.md` — accounting-vocabulary note (RS-H11 closed 26).

## Verification

All Rust commands run in `src/Allegiance.Server.Rust` with
`CARGO_HOME=<worktree>/.scratch/cargo-home` and, for the workspace runs, `TMPDIR=/tmp`.

```
$ cargo fmt --check --all                              # exit 0 (clean)
$ cargo clippy --workspace --all-targets --locked -- -D warnings
    Finished `dev` profile [unoptimized + debuginfo] target(s) in 1.12s   # exit 0
$ TMPDIR=/tmp cargo test --workspace --locked --no-fail-fast    # 3 runs: 18:58:28Z / 18:59:55Z / 19:01:40Z
    every run: 25 targets, all `test result: ok`, 0 failed; wire_export_26 4, wire_alloc 1
$ TMPDIR=/tmp cargo test --workspace --locked --no-fail-fast    # 19:03:31Z, counted
    25 targets, 112 passed, 0 failed (EXIT=0)
$ cargo test --locked --test wire_export_26            # 3× alone: 4 passed each (19:04Z)
$ cargo test --locked --test wire_alloc                # 3× alone: 1 passed each (19:04Z)
$ TMPDIR=/tmp cargo test --workspace --locked --no-fail-fast    # final re-run 19:18:26Z after the
    last edit: 25 targets, 112 passed, 0 failed (EXIT=0)
$ cargo deny --locked check                            # cargo-deny not installed on this host
```

C# / tools gate:

```
$ dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
Build succeeded.  0 Warning(s)  0 Error(s)                        # 50.84 s, 19:05:09Z
$ MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 bash tools/build-tools.sh
build-tools: all 171 tool projects built                          # includes schema-oracle and rs-oracle-runner
$ python3 tools/rs-oracle/bundles/check.py                        # RS-H06 bundle
bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match
$ python3 tools/rs-oracle/schema/check.py                         # RS-H08/H09/H10/H11 corpus drift
schema corpus clean: 4 file(s) match the shipped C# oracle
$ python3 tools/check-glossary-links.py
GLOSSARY.md link check OK (1507 distinct paths checked).
```

Runner regression (the shared RS-H05b runner was edited, so its existing mode was re-run):

```
$ ALLEGIANCE_ARTWORK_PATH=/srv/corpus/Artwork dotnet exec tools/rs-oracle/runner/bin/Debug/net10.0/rs-oracle-runner.dll \
      record --config tools/rs-oracle/runner/v1/warp.json --seed 74002 --script warp \
      --tape ~/allegiance-evidence/RS-H11/warp-regression.alj --ticks 200
RECORDED 200 1468868 {"ticks":200,"tapeBytes":1468868,"arrivals":749,"joins":3,"leaves":3,
 "drainedReceives":742,"tieDrains":197,"tieFramePairs":1064,"refusedFrames":0,"carriedSegments":0,
 "maxDeferred":0,"sectorTransfers":4,"rotations":0}
```

`docker compose config` was not run: no service, store, port, volume, env var or healthcheck
changed (this session adds no app and touches no `docker/` file).

## Remaining deltas / notes

- IDs > 35 are RS-H12+; handlers/semantics/networking are later phases. EXPORT has no handler here
  (wire only), matching the task.
- The payload encoders normalise exactly like the C# writers (names up to the first NUL + zero
  pad, `activeF` false, ship body constants), so the only rows where `round_trip_equal` is false
  would be ones whose input carries garbage in a normalised field — the sheet has none, and the
  flipped-field controls are compared against their typical row, not round-tripped.
- The capture tool latches every warp visible to both sides before the peers join, because the
  side-join burst sends only objects the joining side has SEEN (`Server.Lobby.cs:5570-5601`) and
  a real client's first live scanner tick does the same; without it the `OT_warp` export never
  appears in a 60-tick run. This is a capture-side precondition, not a server change.
- The lane scratch directory (`.scratch/`, used as `CARGO_HOME` and for the transient oracle
  output during the runs) was deleted at the end; nothing in this report links into it.
- No commits, pushes or stash; no secrets, personal emails, absolute home paths or media in code
  (the fixture carries only hashes, the fixture identity `rs-h11-fixture-bearer` and the bytes).
  Raw captures and the regression tape live outside the repo in
  `~/allegiance-evidence/RS-H11/`.
