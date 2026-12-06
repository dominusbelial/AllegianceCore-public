# RS-H08 — Rust server port: packet and schema engine (framing, CRC, checked fields)

Started: **2026-12-06T12:37:05Z** (`date -u`). Finished: **2026-12-06T13:22:39Z** (`date -u`, end of the final gate re-run after the last source edit).
Base: master **ffada0738**. Oracle C# SHA: **85ec8623** (read from `tools/rs-oracle/manifest/manifest.json`).
Runs on the **hermes lane**; nothing committed, pushed or stashed — every change is in the working tree of
the hermes lane worktree.

Sources read: `AGENTS.md`; `GLOSSARY.md` (Rust server port); `docs/plans/RUST_SERVER_PLAN.md` §4–§6;
`docs/plans/rust-server/hermes-task-sequence.md` §B intro and rows RS-H08/RS-H09/RS-H10;
`docs/reports/RS_H06_FIXTURE_EXPORT.md`; `docs/reports/RS_H07_WORKSPACE_CI.md`;
`src/Allegiance.Core/Wire/{FedPacket,FedMsgCrc,WireWire,FedMessageHeader,FedMessageDumper,Ping,SideAttributeChange,SetBriefingText,ZtsBlob,ChatData,ChatMessage}.cs`;
native `_Utility/Messages.cpp`, `_Utility/CRC.cpp`, `src/Inc/Messages.h`, `src/Igc/igc.h`.

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Frame engine (`src/wire/frame`) | done | `src/Allegiance.Server.Rust/src/wire/frame.rs`; `wire_schema` 11/11 ×3 alone; 11 packet rows (valid/empty/3-message/zero-id/max/short/CRC/bad-count/partial-header/zero-cbmsg/cbmsg-overrun) matched byte for byte and outcome for outcome | 2026-12-06T12:37:05Z | 2026-12-06T13:15:24Z |
| 2. CRC | done | `frame::crc` = RS-H06 `crc.json` 6/6 vectors (IEEE check, empty seed, single zero, zero→one, literal multi-message, captured), plus every accepted packet's trailing CRC recomputed in `wire_schema` | 2026-12-06T12:37:05Z | 2026-12-06T13:15:24Z |
| 3. Schema engine + three messages | done | `wire/schema.rs` (`schema!` macro), `wire/messages.rs` (PING 35 fixed, SIDE_ATTRIBUTE_CHANGE 76 pad + `f32x(25)`, SET_BRIEFING_TEXT 9 var tail); layout/encode/decode rows strict; allocation proof 1/1 | 2026-12-06T12:37:05Z | 2026-12-06T13:15:24Z |
| 4. Independent oracle (`tools/rs-oracle/schema/`) | done | New `schema-oracle.csproj` (not a bundle-export extension, see below); corpus 3 messages / 14 decode rows / 11 packet rows; `check.py` regenerates and reports clean | 2026-12-06T12:37:05Z | 2026-12-06T13:14:10Z |
| 5. Negative controls | done | `negative_control_changed_padding_byte_fails_and_is_named` (pad @6), `negative_control_changed_crc_byte_fails_and_is_named` (CRC slot), `negative_control_shifted_var_offset_fails_and_is_named` (var slot @4) | 2026-12-06T12:37:05Z | 2026-12-06T13:15:24Z |
| 6. 157-row accounting sheet | done | `docs/plans/rust-server/ledger/wire-accounting.csv`: 157 rows = 3 `schema-proved` + 9 `frame-only` (inactive ids) + 145 `pending H10+`; LF only | 2026-12-06T12:37:05Z | 2026-12-06T13:01:22Z |
| 7. Performance note | done | `examples/wire_bench.rs` (release, 1,000,000 iterations) vs `schema-oracle --bench 200000` (Release); Rust 0 heap allocations, C# allocates per operation | 2026-12-06T12:37:05Z | 2026-12-06T13:17:02Z |
| 8. Ledger and glossary | done | `GLOSSARY.md` RS-H08 bullet (link check OK, 1464 paths); 7 `changes.csv` rows owner RS-H08 with `PENDING` in the commit column (classifier audit row + six explicit contract rows); ledger README rows. `classify_changes.py --audit-clean` on the WIP snapshot emits `no watched path changed (20 file(s) outside the watched set)` | 2026-12-06T12:37:05Z | 2026-12-06T13:21:01Z |

## What changed

New production module (no game logic, no networking):

- `src/Allegiance.Server.Rust/src/wire/frame.rs` — packet framing + FedMsg CRC.
- `src/Allegiance.Server.Rust/src/wire/schema.rs` — the `schema!` checked-field engine.
- `src/Allegiance.Server.Rust/src/wire/messages.rs` — the three declarations + engine-only unit tests.
- `src/Allegiance.Server.Rust/src/wire.rs` — module docs (was the reserved boundary stub).

Tests / benchmark / oracle / docs:

- `tests/Allegiance.Server.Rust.Tests/wire_schema.rs` (11 tests), `wire_alloc.rs` (allocation proof).
- `src/Allegiance.Server.Rust/examples/wire_bench.rs` (offline benchmark; never starts a backend).
- `src/Allegiance.Server.Rust/Cargo.toml` — two `[[test]]` targets (`wire_schema`, `wire_alloc`), only mine.
- `tools/rs-oracle/schema/` — `schema-oracle.csproj`, `Program.cs`, `corpus/schema-corpus.json`,
  `corpus/SHA256SUMS`, `check.py`, `README.md`; wrapper `tools/rs-oracle/schema-oracle.csproj` for
  `tools/build-tools.sh`.
- `docs/plans/rust-server/ledger/wire-accounting.csv`, ledger `README.md` row, `GLOSSARY.md` bullet,
  this report.

No C# production file changed (`src/Allegiance.Server/`, `src/Allegiance.Core/`, clients untouched), so no
C# class tests were owed; the light gate still ran (below). `src/Allegiance.Server.Rust/src/data*`,
`tools/rs-igc-oracle/` (RS-H23) untouched.

## Frame engine and CRC (contract, citations)

C# `FedPacket.cs` (P315/P619/P636) and `FedMsgCrc.cs` port native `_Utility/Messages.cpp:529-537`
(pack/CRC), `940-1000` (receive guard) and `PfmGetNext` `451-471`; `_Utility/CRC.cpp:162-176` is the
checksum. Implemented exactly:

- Header `ushort cbmsg` @0, `ushort fmid` @2, little-endian (`messagecore.h:35-46`, `FedMessageHeader.cs:3-10`).
- `crc`: reflected IEEE table (`0xEDB88320`), seed `0xFFFFFFFF`, **no final XOR**, zero result mapped to 1
  (`CRC.cpp:162-176`, `FedMsgCrc.cs:43-49`). One `crc_step` per byte; the table is a `const fn`.
- `Frame::unpack`: CRC recompute vs trailing little-endian CRC, then the `cbmsg` walk in the C# check order —
  count cap (256, `FedPacket.cs:28`), partial header, `cbmsg == 0 || pos + cbmsg > messageBytes`. Refusals are
  `FedCrcException` with the C# invariant-culture messages (`frame::FrameError::class/message`), byte for byte.
- Zero-id mapping: C# framing has **no id check**, so a `fmid = 0` message frames and reaches dispatch, where it
  is refused like any unsupported id; `FedMessageCatalog.Name(0) = "(unknown)"` (`FedMessageDumper.cs:69`).
  Native is stricter (`pfm->fmid > 0`, `Messages.cpp:947`) — recorded as `frame::native_accepts_id(0) == false`
  rather than smoothed over. The corpus `zero-id` packet row proves the framing accept.
- Pack/CRC into a caller buffer (`pack_into`, `packed_len`, `empty_packet`) with no intermediate `List`/array
  (the C# `Pack` allocations removed); a short buffer is a port-only refusal (`PackError::class` says so).
- Bounded iteration: the walk never reads past `packet.len() - 4`; the iterator and the max-size (65,539 B)
  packet row prove it.

Every outcome in the report is measured from C#, never guessed: `tools/rs-oracle/schema/Program.cs` calls
`FedPacket.Pack/Unpack` and records `e.GetType().FullName` + `e.Message`.

## Schema engine and the three proofs

`schema!` is a declarative `macro_rules!` (no proc macro, **no new crate**) generating

- `pub struct <Msg>` with typed `Copy` scalars, `[f32; N]` fixed arrays (raw IEEE bits, `from_bits`/`to_bits`),
  `[u8; N]` blobs and `Option<Cow<'a, [u8]>>` var items;
- `decode(&[u8]) -> Result<Self, SchemaError>` — envelope checks in C# order (min length, header, `fmid`,
  `cbmsg == buffer length`), explicit-offset reads, no allocation (`Cow::Borrowed` for the tail);
- `encode(&self, &mut [u8]) -> Result<usize, SchemaError>` — zero-fill, fixed region in wire order, blobs
  appended after it, `ib`/`cb` patched, `cbmsg` last: the `PFedMsgCreate` placement
  (`_Utility/Messages.cpp:358-438`, C# `WireWire.cs`), no allocation;
- `FIELDS: &[FieldDesc]` (name/offset/width/kind) for byte-level diagnostics; `layout_covers` proves every
  fixed byte is declared exactly once.

| Proof | id | shape | C# source | native |
| --- | --- | --- | --- | --- |
| `Ping` | 35 | fixed scalars, no pad, no tail | `Ping.cs:52-80` | `Messages.h:280-284` |
| `SideAttributeChange` | 76 | 2-byte alignment pad + fixed `float[25]` | `SideAttributeChange.cs:58-92` | `Messages.h:566-570`, `igc.h:915,948` |
| `SetBriefingText` | 9 | `IB`/`CB` `CB_ZTS` variable tail + bool | `SetBriefingText.cs:73-111` | `Messages.h` (FM_S_SET_BRIEFING_TEXT), `fsmission.cpp:722-732` |

Fixed arrays and the `u64/i64/f64/u8/i8/bytes(N)` arms the three proofs do not reach are exercised by an
engine-only synthetic unit test (`EngineProbe`, declared as *not* a wire message) in `wire/messages.rs`.
`CB_ZTS` trimming/NUL matches `ZtsBlob.cs:17-46`; the decoded-absent var item re-encodes as the empty C string,
which is exactly what C# `SetBriefingText.Encode` does (proved by the `briefing-absent-var` row). The C#
*nullable* tail (`ChatMessage`'s `cb = 0` null path) is a separate declaration and belongs to RS-H10+.

## Independent oracle

`tools/rs-oracle/schema/` — a **new** `ProjectReference` project rather than an extension of the RS-H06 bundle
export: the RS-H06 exporter compiles copied Wire *test* sources through Roslyn and its bundle hashes are frozen
for RS-H06–H16 consumers, so adding a call-driven corpus there would change every consumer's hashes and couple
this output to the test-source trampolines. This project is ~200 lines, independent and regenerable.

Corpus (`corpus/schema-corpus.json`, 803,948 B, SHA-256
`685f7970d739ae376ca9a733fb89fba8a7cb23e2642ba1aa6a8c5e5a6c21a593`), produced by the shipped C# codecs and
`FedPacket`/`FedMsgCrc` only:

- 3 messages with declared layout, encoder values and literal bytes + SHA-256.
- 14 decode rows: valid, absent var, truncated (×2), bad `ib`, bad `cb`, wrong `fmid`, wrong `cbmsg`, the zero
  id as each message, and the maximum message (65,535 B).
- 11 packet rows: empty, single, literal three-message, zero id, maximum frame (65,539 B), short packet, CRC
  mismatch, 257-message count cap, partial header, `cbmsg = 0`, `cbmsg` overrun.
- Catalog names for ids 0, 9, 23, 35, 76; SHA-256 of all eight C# input sources.

`wire_schema` compares every row strictly: encode byte for byte (first differing byte named by field), decode
values and `Decode → Encode` bytes (`reencodedHex`) for every accepted row, refusal class and message for every
refused row, pack bytes and unpack message lists/outcomes for every packet, and re-hashes every recorded C# source
so a changed codec fails until the corpus is regenerated.

## Negative controls

Each flips exactly one input byte and must fail **and name** the field and byte offset:

1. **Changed padding byte** — `SIDE_ATTRIBUTE_CHANGE` oracle bytes with byte 6 flipped: Rust encode still writes
   0, the diff is at offset 6 and `field_name_at` returns `"pad"` (the declared 2-byte alignment pad).
2. **Changed CRC byte** — the literal three-message packet with its first CRC byte flipped: `Frame::unpack`
   refuses with `FedCrcException`, `CRC mismatch: got 0x…, packet 0x…`; the differing offset is the CRC slot
   `len - 4`.
3. **Shifted var offset** — `SET_BRIEFING_TEXT` with `ib` moved 9 → 10: `ArgumentOutOfRangeException`
   (`Specified argument was out of the range of valid values.`, exactly the C# `Span.Slice` message), and the
   descriptor at offset 4 is named `"text"`.

Sensitivity of the test harness itself: the corpus receipt test flips one corpus byte and requires the SHA-256
receipt to change; the allocation test first proves a plain `Vec` allocation is observed before asserting zero.

## Accounting sheet

`docs/plans/rust-server/ledger/wire-accounting.csv` — one row per `wire.csv` id (157), with `baseline_status`
(input 25 / output 97 / both 25 / inactive 9 / codec-only 1), `owning_rs_h`, and the RS-H08 status:

- `schema-proved` — 3 (ids 9, 35, 76): an RS-H08 declaration proven byte for byte against the C# corpus.
- `frame-only` — 9 (the inactive ids): framing/CRC only, no producer/consumer to prove.
- `pending H10+` — 145: the per-ID schema still owed, with the owning row from `wire.csv`.

The vocabulary is documented in `docs/plans/rust-server/ledger/README.md`; later sessions close rows in place.

## Performance note

Rust: `cargo run --release --example wire_bench -- 1000000` (13:17:02Z), 0 heap allocations per operation
(`wire_alloc` proves it). C#: `schema-oracle --bench 200000`, Release build (13:17:02Z); the shipped encoders
allocate their result, as the production paths do.

| message | Rust encode | Rust decode | Rust alloc | C# encode | C# decode | C# bytes/op (enc/dec) |
| --- | --- | --- | --- | --- | --- | --- |
| PING (16 B) | 0.7 ns | 5.8 ns | 0 | 42.6 ns | 33.9 ns | 40 / 32 |
| SIDE_ATTRIBUTE_CHANGE (108 B) | 1.8 ns | 6.2 ns | 0 | 267.5 ns | 239.5 ns | 136 / 288 |
| SET_BRIEFING_TEXT (14 B) | 4.4 ns | 2.6 ns | 0 | 98.2 ns | 45.5 ns | 72 / 64 |
| pack/unpack 3-message (142 B) | 201.1 ns | 200.8 ns | 0 | — | — | — |

Caveats: single host, run-to-run variance is large on the sub-10 ns cases (earlier runs gave PING 1.3/11.7 and
SIDE 4.4/11.2 ns); the C# SIDE cost is dominated by the per-float `BitConverter.GetBytes` arrays the oracle
codec allocates. The three-message frame cost is the byte-at-a-time CRC table, not message walking. A Debug C#
run gave 50.8/90.8, 243.2/441.5 and 113.4/67.8 ns for the same three messages.

## Verification

All commands run in this worktree; Rust on PATH from `~/.cargo/bin`, `CARGO_HOME=<worktree>/.scratch/cargo-home`.

```
$ cargo fmt --check --all                    # 13:14:57Z
fmt: clean
$ cargo clippy --workspace --all-targets --locked -- -D warnings
    Finished `dev` profile [unoptimized + debuginfo] target(s) in 0.05s
clippy exit=0
$ cargo test --workspace --locked --no-fail-fast      # 3 runs, 13:14:57Z–13:15:24Z
  ... 18 targets per run: lib 4, bundle_reader 3, catalog_tables 7+1 failed, config_compat 7,
  cvh_geometry 7, file_map 7, igc_tables 8, journal_framing 4, net_random 2, topology 4,
  wire_alloc 1, wire_schema 11, rs-journal lib/main 0, journal_cli 1, doc-tests 0 (1 ignored)
  test result: ok. 11 passed; 0 failed   (wire_schema, every run)
  test result: ok. 1 passed; 0 failed    (wire_alloc, every run)
  catalog_tables: test result: FAILED. 7 passed; 1 failed   (every run — pre-existing, see below)
# final re-run after the last source edit, 13:22:18Z–13:22:39Z: identical results,
# wire_schema 11/11 and wire_alloc 1/1 in every run and 3× alone each
$ cargo test --locked --test wire_schema    # 3× alone
  ok. 11 passed ×3
$ cargo test --locked --test wire_alloc     # 3× alone
  ok. 1 passed ×3
$ cargo deny --locked check                 # cargo-deny is not installed on this host: not run
```

C# / tools gate:

```
$ dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
Build succeeded.  0 Warning(s)  0 Error(s)
$ MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 bash tools/build-tools.sh
build-tools: all 170 tool projects built        (includes tools/rs-oracle/schema-oracle.csproj)
$ python3 tools/rs-oracle/bundles/check.py       # RS-H06 bundle still clean
bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match
$ python3 tools/rs-oracle/schema/check.py        # RS-H08 corpus drift check
schema corpus clean: 2 file(s) match the shipped C# oracle
$ python3 tools/check-glossary-links.py
GLOSSARY.md link check OK (1464 distinct paths checked).
```

### Pre-existing failure (not this task)

`tests/Allegiance.Server.Rust.Tests/catalog_tables.rs::every_independent_csharp_catalog_outcome_matches`
fails `plans-collation-directory[2].Name: expected "é" (NFD), got "é" (NFC)` — a Unicode-normalisation artifact in
the RS-H19 fixture (`fixtures/catalog/cases.json:15245`), deterministic on this host. It fails 3/3 alone in this
worktree **and 3/3 in a pristine `git archive ffada0738` extraction built in `.scratch/base`** (same test name,
same assertion), and this diff touches none of its inputs (`src/Allegiance.Server.Rust/src/data/*`,
`tests/Allegiance.Server.Rust.Tests/catalog_tables.rs`, `tools/rs-igc-oracle/*` are RS-H19/RS-H23-owned and
untouched). Left for its owner; not edited here.

## Remaining deltas / notes

- Per-ID schemas beyond PING/SIDE_ATTRIBUTE_CHANGE/SET_BRIEFING_TEXT: RS-H10+ (accounting sheet rows
  `pending H10+`). The engine supports `u8/i8/bool/u16/i16/u32/i32/u64/i64/f32/f64`, `bytes(N)`, `f32x(N)`,
  declared padding, one or more `CB_ZTS` var tails; compact primitives (RS-H09) are not modelled.
- The nullable var tail (`ChatMessage`'s `cb = 0` null path) needs a declaration variant when RS-H10 adds id 23.
- `cargo deny` was unavailable; `deny.toml` and CI's `rust.yml` know no new dependency (none added).
- No commits, pushes or stash; raw scratch is deleted (see below); no secrets, emails, absolute home paths or
  media added (`src tests scripts tools docker .github` contain only repo-relative paths).
