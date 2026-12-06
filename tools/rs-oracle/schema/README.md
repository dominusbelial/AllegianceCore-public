# RS-H08 schema/framing oracle (`tools/rs-oracle/schema/`)

Independent C# oracle for the Rust packet/schema engine. It calls the **shipped**
C# wire codecs and packet framing — no test source is copied, no production
behaviour changes — and writes literal bytes plus exact decode/unpack outcomes.

| Path | Contents |
| --- | --- |
| `schema-oracle.csproj` / `Program.cs` | The generator (console, net10.0, invariant culture). Calls `Ping`, `SideAttributeChange`, `SetBriefingText`, `FedPacket`, `FedMsgCrc`, `FedMessageCatalog`; since RS-H09 also `HeavyShipUpdateEntry`, `HeavyShipsUpdate` and `SingleShipUpdate`. |
| `corpus/schema-corpus.json` | The frozen corpus: declared layouts, encode bytes, decode outcomes, packet bytes/outcomes, catalog names, the RS-H09 `compact` section (primitive boundary rows + the two composite messages) and C# source hashes. |
| `corpus/compact-scalars.csv` | RS-H09 scalar bit/byte table: one row per compact primitive (input range, bits, rounding rule, sentinel, C# and native citation). |
| `corpus/SHA256SUMS` / `corpus/compact-scalars.sha256` | SHA-256 receipts of the JSON corpus and of the scalar table (kept separate so the RS-H08 receipt stays one line). |
| `check.py` | Regenerates into a temp dir and fails on drift (`--write` to refresh intentionally). |

**Why a new project instead of extending the RS-H06 bundle export.** The RS-H06
exporter (`tools/rs-oracle/bundle-export/`) compiles copied Wire *test* sources
with Roslyn and its bundle hashes are frozen for RS-H06–H16 consumers; adding a
call-driven corpus there would change every consumer's hashes and couple this
session's output to the test-source trampolines. This project is a plain
`ProjectReference` to `Allegiance.Core`, so it stays small, independent and
regenerable without touching the RS-H06 bundle.

## Regeneration and drift

```sh
dotnet build tools/rs-oracle/schema/schema-oracle.csproj
python3 tools/rs-oracle/schema/check.py            # verify; exit 1 on drift
python3 tools/rs-oracle/schema/check.py --write    # intentional, reviewed refresh
```

`--write` is only for a reviewed change to the C# wire sources: the corpus is
the Rust side's independent expectation, so a silent refresh would remove its
value. The Rust test `wire_schema` also hashes every recorded C# input, so a
changed codec fails the test until the corpus is regenerated.

## Corpus rows

- **messages** — declared layout (name/offset/width/kind), the encoder's values
  and literal bytes for the three proofs (PING 35, SIDE_ATTRIBUTE_CHANGE 76,
  SET_BRIEFING_TEXT 9).
- **decode** — valid, absent var item, truncated, wrong fmid, wrong `cbmsg`, an
  out-of-range `ib`/`cb`, the zero id as each of the three messages, and the
  maximum message (65,535 bytes).
- **packets** — empty, single, literal three-message, zero id, maximum frame,
  short packet, CRC mismatch, 257-message count cap, partial header, `cbmsg`
  zero and `cbmsg` overrun; every accepted row records the decoded message bytes.
- **catalog** — `FedMessageCatalog.Name` for ids 0, 9, 23, 35, 76.
- **compact** (RS-H09) — `record` = 74 rows of the 39-byte `HeavyShipUpdateEntry`
  (`compact.record`) covering each primitive's boundaries (rounding ties, sentinels,
  NaN/±Inf/−0, clamping, maximum ranges) with the C# bytes, the primitive's slot and every
  decoded accessor's raw float bits; `messages` = `HEAVY_SHIPS_UPDATE` (176) as a non-origin
  viewer sees it (viewer-relative `CompactTime`/`CompactPosition`, two heavy records and a turret
  relay record), the empty heavy message, and `SINGLE_SHIP_UPDATE` (78) with and without the
  ripcord flag — bytes, decoded values and the decode→encode round-trip; `refusals` = 9 malformed
  composite messages (short buffer, wrong id, wrong `cbmsg`, blob range and blob-multiple) with the
  shipped `Decode` exception class and message.
- **ids1_35** (RS-H10) — the per-ID sheet for wire ids 1–35 except 26: `catalog` (30 rows: id,
  message, declared direction, inactive flag), `messages` (29 coded ids: fixed/minimum size,
  literal encoder bytes and SHA-256), `shape` (id 27 `POSTER`: a declared shape with no C#
  codec) and `decode` (155 rows — for every id the `typical` row, `truncated`, `wrong-fmid`,
  `wrong-cbmsg` and, where the message has a var item, `bad-var`; plus the family-wide
  `absent`, `max` (maximum string/array, compared by SHA-256 rather than echoed) and
  `flipped-pad`/`bad-offset` controls). Accepted rows carry the decode values, re-encoded
  length/SHA-256 and the round-trip flag; refused rows the shipped exception class and message.
  `extract_client_frames.py` turns a recorded RS-H05b inbound journal into the
  `wire-1-35-client-frames.json` replay fixture (real client LOGONREQ/CHATMESSAGE/SHIP_UPDATE/PING).
- **export26** (RS-H11) — the `FM_S_EXPORT` (26) sheet: `catalog` (the eight object subtypes with
  `objecttype`, payload width, minimum message length, C# codec and native struct), `messages` (each
  subtype's typical literal encoder bytes and SHA-256) and `decode` (103 rows). Per subtype a
  `typical`, a `minimal` and a `maximal` object (longest names, 255 ship parts), the `truncated`,
  `wrong-fmid`, `wrong-cbmsg`, `bad-var-ib`, `bad-var-cb`, `bad-payload-length`, `codec-objecttype`
  (the codec called directly with a foreign `objecttype`) and `dispatch-objecttype` (the consumers'
  branch on offset 8 picking the other subtype's codec) rows, one `flipped-<field>` bit control per
  subtype, the ship body checks (`partsOffset`, `nParts` vs the tail, `pilotType`, a payload length
  that matches no subtype) and the two shapes the C# consumers skip without refusing (`ignored`):
  an unknown `objecttype` and a message shorter than 12 bytes. Accepted rows carry the decode values,
  re-encoded length/SHA-256 and the round-trip flag; refused rows the shipped exception class and
  message. The positive fixtures (`wire-26-export-frames.json`) come from
  `tools/rs-oracle/runner capture` (production `Server.Boot` + the server's own capture sink):
  `tools/rs-oracle/runner/v1/exports.json`.

## Benchmark

```sh
dotnet build tools/rs-oracle/schema/schema-oracle.csproj -c Release
dotnet exec tools/rs-oracle/schema/bin/Release/net10.0/schema-oracle.dll --bench 200000
```

Prints ns and GC bytes per encode/decode for the three messages, the RS-H09 compact rows, the
five most frequent ids 1–35 messages (PING, SHIP_UPDATE, SET_CLUSTER, CHATMESSAGE, PLAYERINFO) and
the RS-H11 EXPORT subtypes (OT_ship, OT_station).
The C# encoders allocate their result (as the production paths do); the Rust side encodes into a
caller buffer and borrows on decode, so its allocation count is zero.
