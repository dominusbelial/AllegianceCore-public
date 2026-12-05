# RS-H18 IGC framing and static tables I

Started: **2026-12-05T17:21:33Z**. Codex lane; base `4c9cd29c`, frozen C# oracle `85ec8623`.
No commits, pushes or stash. Work remains in the working tree.

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Rust IGC reader | done | Borrowed framing, explicit body decryption; exact wrapper/refusal oracle outcomes | 2026-12-05T17:21:33Z | 2026-12-05T18:11:00Z |
| 2. Static tables I | done | All decoded fields and five part tails; typed masks, raw floats, flat rows and dense indices | 2026-12-05T17:21:33Z | 2026-12-05T18:11:00Z |
| 3. Canonical dump | done | Exact committed C# row bytes and hashes; four-table rs-decoded-tables/1 projection | 2026-12-05T17:21:33Z | 2026-12-05T18:11:00Z |
| 4. Equality and refusal tests | done | 8 Rust tests / 75 C# cases ×3; 24 workspace tests ×3; public/private/explicit skip ×3 | 2026-12-05T17:21:33Z | 2026-12-05T18:11:00Z |
| 5. Performance note | done | Seven Release samples; synthetic and mounted core; time plus external/managed allocation measurements | 2026-12-05T17:21:33Z | 2026-12-05T18:11:07Z |
| 6. Ledger and glossary | done | Seven RS-H18 PENDING rows, glossary and eight native/C# provenance rows; final hygiene | 2026-12-05T17:21:33Z | 2026-12-05T18:15:16Z |

## Implementation and covered rules

The new Rust data modules are `data/igc.rs`, `data/core_parts.rs` and
`data/canonical.rs`. The offline `examples/igc_tables.rs` can dump or benchmark
these tables without starting a backend. No C# production reader, client,
journal, replay, tape or determinism source is changed.

`File::parse` borrows plain bodies and payloads. Encrypted candidates own their
decrypted body; record iteration allocates no list. Both C# wrapper forms,
exact-candidate preference, first loose fallback, short in-body tails, bytes
outside the declared body, zero-sized records and unknown signed object kinds
retain the oracle outcomes. Encryption is explicit, body-only and handles a
partial final DWORD (`Igc/missionigc.cpp:94-109`, `FedSrv/FedSrv.CPP:31-41`).
The native object-kind constants retain signed 16-bit unknown values
(`Igc/igc.h:114-160`). C#'s wrapper heuristics/tolerance are port policy.

Bounds errors return values. In addition to `InvalidDataException`, the oracle
probe found `ArgumentOutOfRangeException` from unchecked signed record-offset
overflow for near-maximum positive sizes. Rust reproduces that refusal class
and invariant message without overflowing or panicking. Decoders validate their
entire payload before internal field reads. Refusals also cover unsupported
part discriminants, size mismatches, missing/duplicate constants and duplicate
IDs in each covered namespace. Unimplemented H19 payloads are retained by the
framing reader and deliberately not decoded/validated by the partial catalog.

| Covered table/record | Layout and native source |
| --- | --- |
| Constants | 40 float constants and a contiguous row-major 20×20 damage matrix; 1760 bytes. `Igc/missionigc.h:21-25`, `Igc/igc.h:107,565,568`. |
| Hulls / hardpoints | Every C# decoded buyable/hull field, fixed arrays, signed group byte, 540-byte base and 30-byte hardpoints. Equipment masks start at 510. The stored hardpoint offset remains data; decoding uses 540 as C# does. `Igc/igc.h:1696-1708,1748-1820`. |
| Parts / weapons | Every common field and all five tails: weapon 424, shield 412, cloak/afterburner 416, pack 400 bytes. Part group remains unsigned per C#. Weapon is an inline part tail, matching H06 PartTypes. `Igc/igc.h:530-539,1822-1880`. |
| Launchers | All six compact fields; exactly 24 bytes; separate part-ID namespace. `Igc/igc.h:1881-1889`, `Igc/missionigc.cpp:3344-3355`. |

Every float is stored as a four-byte raw-bit wrapper. No arithmetic or float
normalization occurs during decoding. Part/hull masks are signed 16-bit typed
bitsets retaining unknown/sign bits; technology masks retain all 400 bits.
Hull capability constants match `Igc/igc.h:726-741`. Native references were
checked against the mounted native tree. Eight provenance rows in
`docs/parity/rs-h18-igc-tables.csv` are test-only reachability: no new running
backend or gameplay parity credit is claimed.

## Ownership, canonical output and oracle proof

Plan §5 permits ordinary structs for cold immutable metadata. Tables use
`Vec<Record>` with fixed arrays, inline native ASCII buffers and inline tagged
part tails, plus one signed-ID→dense-index `HashMap` per table. A framing count
pass sizes slabs/maps once and avoids growth copies. Hull hardpoints are cold
per-hull vectors. Lookup returns borrowed rows without allocation; row order
always follows input insertion order. No runtime graph, service or per-tick
allocation was introduced. H19/H20 retain ownership of remaining catalogs,
reference validation and geometry.

The offline dump projects `rs-decoded-tables/1` to Constants, HullTypes,
Launchers and PartTypes. It retains counts, ordered IDs, original row order,
raw-bit hex floats and canonical SHA-256. Metadata properties are sorted.
Canonical row bytes use exact System.Text.Json default escaping, two-space
indentation, LF and final LF. Tests compare actual committed C# row-array byte
spans, removing only their enclosing-manifest indentation; expected row bytes
are not re-encoded by the Rust writer. Full table metadata and independent
committed hashes are checked too. The H06 fourteen-table fixture is unchanged.

`tools/rs-igc-oracle/Program.cs` only references Core and invokes its unchanged
readers. Public additional fixtures use authored pattern/zero/control bytes,
all ASCII controls, signed IDs, all part tails, two and maximum-255 hardpoints,
negative zero, subnormal, quiet/signalling NaN payloads and infinities. They
exercise exact/loose wrapper selection and malformed/overflow lengths. The
sensitivity test flips one actual synthetic-core float bit and reports
`Constants[0].FloatConstants[0].f32`, including expected/actual hex.
RS-H06 `errors.json` contains wire-layer outcomes; the new IGC refusal cases
are captured directly from the real C# reader/decoders by this tool.

Private acceptance calls the real H06 private-table exporter, verifies its
frozen input locators/hashes and compares the four Rust table counts, ordered
IDs and canonical hashes. Private Rust rows stay in captured memory; private
C# receipts stay in temporary directories outside the repository. Missing
inputs produce a real unittest skip with `private corpus missing`; hash
mismatches fail. Both branches were exercised. The mounted core has **447 hulls, 117 parts,
123 launchers and one constants record**, all matching the H06 manifest.
CI runs this disposition next
to the existing bundle drift gate. No new dependency, env var, service, store
or listener was added; Compose changes are unnecessary.

## Verification

The solution build completed with **0 warnings / 0 errors**. The complete
`tools/build-tools.sh` gate built **all 168 tool projects** with no failed
projects. Existing `StaticCoreTests` and `P870StaticCoreLoaderTests` passed
**5/5 cases ×3** in fresh processes under the shared .NET test lock, with
artwork. Final `cargo fmt --check` and
`cargo clippy --workspace --all-targets --locked -- -D warnings` pass.
`cargo test --workspace --locked` passed **24/24 ×3**; the new integration target
also passed **8/8 ×3 alone**, including all 75 independent C# outcomes each time.
Both plain/encrypted frozen cores match the actual committed C# row bytes.
Public oracle drift and mounted private acceptance passed **2/2 ×3**;
without the corpus, **1 passed / 1 explicit private-corpus skip ×3**. The default
CI entry point (including its own builds) also passed with the explicit skip.
H06 regeneration matches all 19 payload files, manifest and SHA256SUMS, and
verifies mounted private hashes. Final oracle revisions rebuilt with zero
warnings/errors. New C# code is offline tooling only; the Fast suite was still
run once.
`cargo-deny` is unavailable on this host (`cargo deny --version`: no such
command); CI retains its pinned checker. No crate or lockfile changed.

Exactly **one** complete .NET Fast sweep ran: **17,667 cases in 722.5 seconds**,
**17,655 passed / 5 failed / 7 not executed**. All nine infrastructure checks
passed and coverage reconciled. The calibrated threshold was **13.676 seconds**;
16 executions from 14 exact methods exceeded it. The broad gate remains **red**.
The five failed cases are the two already-ledgered P1091 software-GL goldens
(Classic `C100F69A43C7A4E8`, Modern `1093B39B5B9BA161`), WarpTransitServerTests
sector-change receipt, P1031 treasure creation receipt, and NpcDodgeLiveTests
station clearance (`minObsDist=73.4`, `rObs=60.0`). Existing ledger entries cover
these assertion families. All 18 failed/over-limit exact methods then ran three times alone, including
all theory rows. The three Core failures passed all repeats. P1091 retained
19 passing rows and the same two failed goldens in each repeat. Every timing
method passed below the calibrated limit in isolation. P1100's newly named
timing observation is now recorded in `docs/TEST_FLAKES.md`; the remaining
families were already ledgered. No assertion, golden, calibration, timeout,
quarantine or tier was changed.

## Change tracking and hygiene

The unchanged classifier is invoked through its existing read-only WIP adapter:
`python3 tools/rs-oracle/config/classify_wip.py --from 4c9cd29c --to WIP --audit-clean`.
The adapter delegates watched-path/crosswalk logic to
`tools/rs-oracle/classify_changes.py`; WIP reads the working tree without staging,
new objects or commits. Its audit has no watched C# production-path change.
The audit plus six explicit data/tooling/documentation rows have owner **RS-H18**,
commit **PENDING**, and outstanding reviewer disposition in
`docs/plans/rust-server/ledger/changes.csv`. Integration replaces PENDING.

The glossary names all new modules and test/benchmark entry points. Glossary
links, the eight-row parity CSV, repository parity matrices and whitespace
checks pass. Worktree-content scans find no added secret, personal email,
absolute home path or private IP. Public binary fixtures are authored pattern,
zero and numeric-control records, reviewed through exact C# regeneration.
Protected oracle/client paths remain untouched. HEAD/index remain at the base;
the supplied brief is untouched. No commits, pushes or stash were performed.
Compact sanitized evidence is in
[RS_H18_IGC_TABLES_I_assets](RS_H18_IGC_TABLES_I_assets/), with its own checksum
list. Raw logs and private manifests are excluded. All candidate content,
including the full pre-existing modified flake ledger, remains below **2 MB**;
`hygiene.json` records the final count/bytes. All changes remain in the working
tree, with the reviewer still responsible for ledger disposition.

## Load performance observations

Same x86-64 host: **AMD Ryzen 9 9955HX**, 16 CPUs in affinity, glibc **2.41**,
GCC **14.2.0**. Rust **1.95.0**, LLVM **22.1.2**, portable Release opt-level 3,
thin LTO and one codegen unit. C# SDK **10.0.404**, runtime **10.0.15**, optimized
Release with tiering disabled. The entire benchmark takes the shared test lock
and started after tool builds and isolated reruns finished.

Seven fresh-process samples per recipe, each with 100 warmup loads, then
10,000 synthetic or 1,000 private-core loads. Disk IO and JSON are excluded.
Rust times both preparsed load and plain parse-plus-load; C# times preparsed
`StaticCore.Load`. **Rust covers four tables; C# covers all fourteen.** These
are scope-labeled startup measurements, not a full-port speedup claim or target.

| Input | Recipe | Median µs/load | Min–max µs | Allocation requests/load | Heap bytes/load |
| --- | --- | ---: | ---: | ---: | ---: |
| Synthetic | Rust load, four tables | 0.278 | 0.271–0.280 | 6 | 1,256 requested |
| Synthetic | Rust parse + load | 0.299 | 0.294–0.314 | 6 | 1,256 requested |
| Synthetic | C# StaticCore.Load, fourteen tables | 2.789 | 2.743–2.845 | not measured | 18,320 managed |
| Mounted core | Rust load, four tables | 33.005 | 32.638–33.650 | 285 | 342,728 requested |
| Mounted core | Rust parse + load | 35.853 | 35.649–36.233 | 285 | 342,728 requested |
| Mounted core | C# StaticCore.Load, fourteen tables | 667.600 | 664.990–677.048 | not measured | 2,389,256 managed |

`allocations.c` is a Linux/glibc external preload meter; Rust retains
`forbid(unsafe_code)` and its ordinary system allocator. It counts allocation
requests and requested bytes, including reallocations. Subtracting an identical
zero-measured-load process removes startup/warmup; the raw receipt retains tiny
argv-length byte fractions, rounded above. Timing runs omit the shim. C# uses
`GC.GetAllocatedBytesForCurrentThread`; managed bytes are a different measure.
Neither column measures peak/live memory, retained input buffers or stack
storage (Rust constants are inline). Plain framing adds no allocation requests
in either measured recipe. No new crate was added. Reproduction and limitations
are in `tools/rs-igc-oracle/README.md`; exact samples/profile/binary digest are in
[performance.json](RS_H18_IGC_TABLES_I_assets/performance.json).

## Isolated Fast qualification

All **18** failed/over-limit methods ran in **54 fresh processes** under the
shared test lock: **168 passed / 6 failed**, the latter being the same two
P1091 goldens in each of three runs. Every over-limit method passed below the
unchanged calibrated threshold in isolation. Full names, theory counts and
per-run timings are in
[fast-isolation.json](RS_H18_IGC_TABLES_I_assets/fast-isolation.json).
The broad Fast gate remains red; isolated successes do not establish fixes.
The new P1100 timing observation and the existing failure signatures are
recorded in `docs/TEST_FLAKES.md`. No test or policy was changed to mask them.

Final report closure: **2026-12-05T18:15:16Z**, within the four-hour cap. Correctness
receipts closed at **2026-12-05T18:11:00Z**; benchmark closed at **2026-12-05T18:11:07Z**.
