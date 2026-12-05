# Fixture bundle v1 (RS-H06)

Frozen oracle **85ec8623c1cb4c50a5293a970bb340ddee1530ec**. The wire, IGC
reader and ALR reader sources are unchanged from that oracle; their actual
source hashes are in the manifest. Consumers: RS-H08–H16 and RS-H18–H23.
No production encoder/decoder behavior or Rust packet/data codec is changed.

## Regeneration and drift

```sh
python3 tools/rs-oracle/bundles/check.py             # regenerate in temp; fail on drift
python3 tools/rs-oracle/bundles/check.py --write     # intentional oracle-reviewed refresh
python3 tools/rs-oracle/bundles/check.py --private   # also verify mounted private corpus
python3 -m unittest discover -s tools/rs-oracle/bundles/tests -v
```

The C# project is `tools/rs-oracle/bundle-export/bundle-export.csproj`; the
wrapper at `tools/rs-oracle/bundle-export.csproj` exposes it to build-tools.
No simulation boot, network listener, authentication key or external service is
needed. Export requires linux-x64 and net10.0, Debug, unchecked integer defaults,
invariant culture. It executes the original public Wire assertions under
`/tmp/allegiance-test-tiers.lock`, also used by the normal .NET tier runner.
Direct DLL invocations must take that lock too:

```sh
flock /tmp/allegiance-test-tiers.lock dotnet \
  tools/rs-oracle/bundle-export/bin/Debug/net10.0/bundle-export.dll \
  "$PWD" /tmp/rs-h06-local --private
```

A fresh empty output directory is required. `check.py` always uses one.
`--private` writes its private receipt at OUTPUT-private-tables.json, beside
the public bundle and outside the repository. Missing
inputs print **`SKIP: private corpus missing`** and produce a structured
`status=skipped`, `reason=private corpus missing` result. The unittest reports a
real skip with that reason. Hash mismatches fail; they never become skips.
CI runs public drift plus this explicit missing-corpus path. `check.py` deletes
its private temporary receipt; use the direct command to retain one locally.
Use the existing `ALLEGIANCE_ARTWORK_PATH` locator from RS-H01; no new env var.

## Format and integrity

`schema.v1.json` describes the manifest and common source vector structure.
`v1/manifest.json` records schema/endian/math versions, target/runtime/build
recipe, deterministic scenario/initial-state applicability, redaction, source
input hashes and **every payload file's** byte count and SHA-256. There is no RNG
or simulation boot in these fixtures; the offline dispatcher entries carry
their explicit seeded peer/ship/sector state. No mission/cookie/next-ID behavior
is certified. Scenario-dependent boot/checkpoint bundles belong to RS-H05.

`SHA256SUMS` covers every payload **and the manifest**. The manifest cannot hash
itself, and the checksum file cannot hash itself. Rust verifies both inventories
and rejects extra files. Paths are relative. Ordering, LF, final LF and bytes are
part of the contract; timestamps and machine-specific paths never enter it.
The schema is copied into the payload and hashed as well.

| Payload | Contract |
| --- | --- |
| `source-vectors.json` | Every semantically typed byte-array or byte-span literal site from `tests/Allegiance.Core.Tests/Wire/`, plus manual/declarative expected buffers and production `Encode`/`EncodeBody`/`Pack` results. `Id` combines test/theory case, source location, role and digest. `Hex` is exact bytes; `Sha256` covers decoded hex. |
| `literal-sites.json`, `source-coverage.json` | Every literal site must execute and export or generation fails. All public Fact/InlineData cases execute with their original Xunit assertions. The one artwork-only live-world method is excluded explicitly; private table generation does not claim to run it. |
| `production.json`, `wire-coverage.json` | Independent calls to all 156 `IFedMessage` codec types: 149 IDs and all eight EXPORT subtypes. The 157-row frozen crosswalk retains directions, consumer sessions and inactive/no-producer rows. An offline encoding is never a claim that an inactive ID acquired a server producer. All 21 port extensions have examples. |
| `captured.json`, `captured-numeric-packet.bin` | Exact original messages for fixed-size numeric-only IDs 14,35,37,60,78,115, and one untouched allowlisted packet with original CRC, extracted from committed `data/benchmarks/battle.alr`. Ordinals count transport deliveries, excluding camera markers. Other messages, names, chat, auth and private table payloads are omitted; no re-encoding/repacking. |
| `crc.json` | Reflected IEEE `EDB88320`, seed `FFFFFFFF`, **no final XOR**, zero→one. Published check value, single zero, empty seed, hand-worked zero residue `FFFFFFFF`, mixed-message packet and original captured CRC. Native `_Utility/CRC.cpp:162-176`, `_Utility/Messages.cpp:529-537`. |
| `boundaries.json`, `var-item-max.bin` | 65,535-byte message, var offset 20 / length 65,515, compressed pose with signed/sentinel/maximum values, and mixed-message packet. |
| `errors.json` | Exact invariant-culture C# exception type/message or accepted result per named API/layer. Short header/CRC slot, bad length/CRC, over-long var item, unknown ID, truncation, ushort length wrap and packet-count cap. Framing accepts unknown IDs. The encoder's unchecked ushort wrap is recorded as it exists. |
| `dispatcher-outcomes.json` | Actual offline server dispatch for unknown IDs, before logon and with a seated synthetic player; single and 106-message flood. Exact TrapHack/refusal/summary logs, peer state and next valid PING reply. Diagnostic windows are pinned in memory; no production seam or behavior is modified. C# soft-refuses rather than disconnecting (`FedSrv/FedSrv.CPP:7811-7814`). |
| `tables.json`, `synthetic-*.igc` | Hand-worked public core, map and rolling-XOR encrypted core. Fourteen static tables and four map tables, ordered IDs/counts/canonical decoded rows/table hashes. Signed zero and a NaN payload remain raw bits. Encryption uses native `FedSrv/FedSrv.CPP:31-41`, outside the wrapper (`Igc/missionigc.cpp:94-109`). |
| `legacy.alr`, `alr.json` | Synthetic **P729RPL1** gzip container passed through the real `BattleReplay` reader and `ConnectionSession.ReplayPacket`, with final state hash. Committed capture aggregate counts/digest are separate; the capture itself is never rewritten. ALR is a port-only format. |

Provenance categories are `literal-native-cited`, `captured-sanitized`,
`hand-worked`, `csharp-production`. Test vectors retain their original test
file:line and the native citations present in that test file; uncited handwork
stays `hand-worked`. Expected arrays are tapped by reference and serialized only
after the test completes, so handwritten writes are retained. Direct production
results are snapshotted at the call, before malformed-input tests mutate them.
Arrays that might derive from encoders are conservatively grouped with production
bytes; constants and explicitly authored expected/declarative-builder buffers
remain separate. Span-target collection literals (including malformed-input empty spans) are materialized as the same bytes for export. Production bytes are never promoted to independent evidence
merely because they round-trip. The Roslyn taps return the original arrays and
leave every assertion in place. The copied harness sorts Directory.GetFiles
ordinally before the original test's selection: tied largest authored research
plans otherwise depend on filesystem enumeration order. This does not change
production code or original test sources. All authored plan inputs and their
reader sources are hashed. No literal byte vector is copied by hand.

## Canonical decoded tables and private data

The IGC reader unwraps and optionally decrypts; `StaticCore.Load` and
`MissionMap.Load` decode the actual records. Dump table names are sorted;
**row and ID order is the loader's input/insertion order**, including duplicates
where the map loader allows them. Constants use one row with a null ID.

Each table digest hashes its `canonical` row array encoded by System.Text.Json
(net10.0 default JavaScriptEncoder), `WriteIndented=true` (two spaces), UTF-8,
LF and a final LF. Object properties are sorted ordinally. Integers/enums are
integral JSON numbers; booleans/strings/null retain their type. Floats are objects
`{"f32":"80000000"}` / `{"f64":"..."}` containing lower-case fixed-width
IEEE bit hex, preserving NaNs and negative zero. Arrays keep order. This hashes
**decoded fields**, rather than source payload bytes or only IDs.

Private mode verifies every frozen top-level file and existing map locator from
`tools/rs-oracle/manifest/private-inputs.json` against its expected SHA-256.
It generates one core plus every expected-present map's table counts, IDs and
canonical decoded-table SHA-256. Private canonical row dumps and original asset
bytes are never written. The two maps already marked missing by RS-H01 remain
listed as missing in that locator; they are not invented. Receipts stay local
outside the repo and public hashes are identical whether the corpus is mounted
or absent. Public synthetic files and the already-committed recording are the
only game-data inputs to the public bundle.

Rust smoke uses the existing serde_json dependency, a test-only SHA-256 with
independent empty/abc/million-a controls, and a tiny bitwise CRC. It verifies
manifest/SHA256SUMS/vector integrity and CRC only. It does not implement packet
framing, quantization, gameplay or IGC decoding; those belong to later sessions.
