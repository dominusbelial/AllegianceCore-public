# RS-H19 static tables II and catalogs

Started: **2026-12-05T20:28:01Z**, from `date -u -Is`. Codex lane; base
`93d0db15`, frozen C# oracle `85ec8623`. Work remains in the working tree;
no commits, pushes or stash. Times below are actual UTC wall-clock readings,
including shared initial source review. The performance row isolates the measured run.

## Brief items

| Item | Status | Evidence | Start (UTC) | End (UTC) |
| --- | --- | --- | --- | --- |
| 1. Static tables II and references | done | All remaining fields, dense tables, ordered maps and measured reference/refusal outcomes | 2026-12-05T20:28:01Z | 2026-12-05T20:53:48Z |
| 2. Catalog files and cache ownership | done | Maps/ranks, strict plans, directory/override selection, prerequisite replay, cache leases | 2026-12-05T20:28:01Z | 2026-12-05T21:05:32Z |
| 3. Canonical dump | done | H18 writer reused; all H06 core/map canonical rows and hashes | 2026-12-05T20:28:01Z | 2026-12-05T20:53:48Z |
| 4. Equality and refusal tests | done | 219 new C# outcomes; 8 Rust tests ×3 alone; 32 workspace tests ×3; public/private checks ×3 | 2026-12-05T20:28:01Z | 2026-12-05T21:16:46Z |
| 5. Full-load performance note | done | Seven Release samples, all 14 tables, then maps/ranks/plans with IO; external and managed allocation receipts | 2026-12-05T21:08:30Z | 2026-12-05T21:10:32Z |
| 6. Ledger, glossary, parity and gates | done | Nine RS-H19 PENDING rows, 13 parity rows, glossary, clean builds and final hygiene | 2026-12-05T21:02:19Z | 2026-12-05T21:25:22Z |

## Implementation and covered records

`data/records.rs` adds the remaining typed cold records. `data/catalog.rs`
loads the complete core once in input order, sizing contiguous row slabs and
ID→dense-index maps in a framing count pass. It reuses H18's `F32`, fixed ASCII,
technology/part masks, checked field reads, `Table<T>` and canonical writer.
`CoreParts` remains the explicit four-table H18 compatibility projection;
new consumers use `catalog::StaticCore`, which includes that base. No second
IGC reader, format, object graph or runtime backend was introduced.

Every C# decoded field keeps its width. Floats retain raw IEEE bits, including
NaNs, infinities, subnormals and negative zero. Masks retain unknown/sign bits;
new station, asteroid and expendable masks and treasure tags are typed. Native
noncanonical boolean bytes decode as nonzero. Fixed ASCII storage retains the
original buffers while canonical text stops at NUL with C# ASCII replacement.

| Records | Payload bytes | Checked native source |
| --- | ---: | --- |
| Projectile | 88 | `Igc/igc.h:1904-1911,1924-1937` |
| Missile | 524 | `Igc/igc.h:1947-1988`; capability getters `:771-774` |
| Mine / probe / chaff | 480 / 492 / 468 | `Igc/igc.h:1947-1958,1990-2017` |
| Civilization | 268 | `Igc/igc.h:2071-2084` |
| Station type | 524 | `Igc/igc.h:2649-2689`; masks `:744-766` |
| Development / drone | 468 / 384 | `Igc/igc.h:2691-2708` |
| Treasure set / entries | 32 + 4×n | `Igc/igc.h:2100-2118`; C# legacy ushort entry IDs override modern native ObjectID width |
| Cluster | 92 | `Igc/igc.h:1733-1751` |
| Warp | 108 | `Igc/igc.h:1722-1730,2506-2515` |
| Station | 88 | `Igc/igc.h:2634-2647` |
| Asteroid | 144 | `Igc/igc.h:1709-1720,1891-1902` |
| Runtime treasure / buoy | 44 / minimum 20 | `Igc/igc.h:2517-2529,1913-1922`; C# buoy ignores extra bytes |

The treasure-set header count is ignored: entry count comes from payload size,
exactly as the C# decoder does. Runtime treasure/buoy have standalone decoders
but are refused by `MissionMap.Load`, matching C#. Maps retain duplicate IDs,
per-type insertion order and the cross-type imported model order needed by H21.
No authored-map home/bootstrap resolution, generated maps, CVH or collision
work is included.

Visual metadata (color, textures, icons, posters, planets, HUD names, lighting
and sounds) is retained in decoded rows even where server simulation ignores
it. There are no extra render-only record kinds silently accepted by these C#
loaders: unknown/runtime kinds are refused. No media or rendering graph is loaded.

## References and refusal policy

C# `StaticCore.Load` preserves raw references and does not validate a graph.
The Rust loader does the same: missing tables are legal except for exactly one
Constants record; duplicate IDs fail within each separate namespace, including
negative IDs; part and compact-launcher namespaces remain distinct. The full
loader reports the first error in original file order. Exact C# structural
refusal classes/messages are fixed by independent fixtures.

`validate` separately reproduces `CrossRefValidator`'s ordered, non-throwing
findings: hull/part successors, civilization lifepod/initial station,
weapon→projectile, launcher→expendable, treasure entries and map links.
Sentinels, default/skip behavior and ushort→signed treasure-ID interpretation
match C#. Station successors, constructor IDs, drone hulls and technology/effect
masks remain raw lookups where C# does not report a validator finding. Station
successors are followed by the pure plan validator with C# availability rules.
Dangling successor/constructor targets do not become new load refusals.

Launcher lookup returns a borrowed typed row, choosing **missile → mine →
chaff → probe** when IDs overlap. Missing launchers or targets return `None`.
No fabricated mountable part is produced. Pure plan unlock queries use the
same launcher name/required-tech/equipment identity as the C# bridge.

The loader admits raw cyclic successor references. Plan validation guards an
unbounded multi-station successor walk with a controlled error; the C# recursive
consumer would not return on such corrupt cycles. No gameplay parity is claimed
for those corrupt-cycle consumers.

## Catalog files and ownership

`catalog_files.rs` implements the actual standalone maps/ranks policies,
including CR/LF/CRLF, BOM-decoded UTF text, header-driven consumption, malformed
line skips, blank/comment lines consuming their slot, extra trailing lines,
UTF-16 length limits, duplicate order, integer bounds/NUL behavior, rank short
wrap and absent files. Maps retain the first matching entry, exact team/name
selection, extension handling and claimed-map basename checks. Sources:
`Server.StaticMaps.cs`; `RankInfo.FromRanksFile`; native
`FedSrv/FedSrv.CPP:125-148,211-245`.

`research.rs` parses case-sensitive camelCase JSON, rejects unknown members,
comments/trailing commas and invalid types, preserves duplicate setter order,
handles defaults/nulls and base64 technology masks, and retains double bits.
Numeric overflow is accepted as infinity by parsing and rejected as an invalid
wait by validation, matching C#. Decimal rounding, signed zero, underflow,
invalid plans, missing files and stale identities have independent outcomes.
JSON refusal classes are compared; STJ and serde retain their own parser
position/diagnostic prose. Business/data refusal messages are exact.

All authored files are validated before civilization filtering or generated
selection. Duplicate civ/name pairs fail. Named/auto/generated selection and
messages match; an override replaces the entire bundled root, including an
empty/missing override. Validation replays pure prerequisite state, station
local masks, obsolete developments, constructor eligibility, asteroid classes
and expected unlocks; it spends no money and spawns nothing. Generated fallback
ordering includes the measured .NET 10 saturating float→int price conversion.
Native prerequisite provenance is recorded in the parity CSV.

Culture ordering is not Rust ordinal order. The pinned ICU root collator matches
the invariant C# oracle's measured case, accents, punctuation and normalized-name
ties; stable filesystem enumeration is retained for collation-equal names.
Qualification is for this Linux invariant oracle and its fixtures, not every
possible OS locale/Unicode-data version.

`core_cache.rs` maps native named sharing and final-consumer retirement
(`Igc/missionigc.cpp:2390-2431,3033-3053`) to a per-owner `Arc<Mutex<...>>` cache
and RAII leases. Names use measured OrdinalIgnoreCase distinctions. Active
loads share identity and ignore new paths; retain is identity-only; duplicate
release is harmless; the last lease evicts the entry so a later load sees new
bytes. An externally retained `Arc` to an old core remains valid but cannot
rejoin the retired entry. Failed loads publish nothing. There is no global
mutable cache. Version probes acquire no lease and read no body, including
native text-folder version detection (`missionigc.cpp:2637-2640`). `load_with`
is the import-provider boundary; `load_binary` supplies binary IGC. A CSV
text-core importer is not added by this session.

## Oracle evidence and verification

The existing `tools/rs-igc-oracle` executable, checker and benchmark are extended;
`H19.cs` calls unchanged production decoders and private maps methods through
offline reflection. No C# production seam or behavior changed. The original
H18 fixture directory and frozen H06 bundle remain unchanged.

- All fourteen core and four map tables match H06 canonical metadata and actual
  committed C# row-array bytes for synthetic plain/encrypted cores and map.
- 219 independent new C# outcomes cover every new decoder, structural errors,
  duplicates/missing/dangling IDs, catalogs, plans and cache ownership. H18's
  75 original outcomes still match. Prefix tests are bounded without panics.
- A real station float-bit flip reports
  `StationTypes[0].MaxArmorHitPoints.f32`, expected `00000000`, actual `00000001`.
- Mounted corpus: **38 inputs / 162 tables**, comprising one 14-table core and
  37 four-table maps, match frozen input hashes, counts, ordered IDs and canonical
  hashes. Expected-missing map locators remain missing.
- Mounted maps/ranks and all four bundled plans match actual C# UTF-8 bytes in
  captured memory: **39 maps, 40 ranks, four plans (676 steps)**. Private rows
  and private assets are never written to the repository or evidence.
- New Rust target: **8/8 ×3 alone**. Workspace: **32/32 ×3**. Public/private
  checker: **5/5 ×3** mounted; **2 passed / 3 explicit `private corpus missing`
  skips ×3** absent. The shared .NET test lock is used for every oracle run.
- `cargo fmt --check`, locked all-target workspace Clippy with `-D warnings`,
  locked workspace tests and portable Release example build pass.
- `dotnet build AllegianceCore.slnx`: **0 warnings / 0 errors**.
  `tools/build-tools.sh`: **all 168 projects green**, no warning summaries.
  `NuGetAudit=false` was used. A read-only global-cache restore failure was
  recovered with a writable local package cache and read-only fallback.
- H06 drift: **all 19 payload files, manifest and SHA256SUMS match**, including
  mounted private input verification. H18 oracle checks remain clean.
- No C# production seam was added, so the brief's Fast tier condition was not
  triggered; **Fast was not required and was not run**. No flake ledger changed.

Exact repeat receipts are [rust-tests.json](RS_H19_TABLES_II_CATALOGS_assets/rust-tests.json),
[oracle-tests.json](RS_H19_TABLES_II_CATALOGS_assets/oracle-tests.json) and
[verification.json](RS_H19_TABLES_II_CATALOGS_assets/verification.json).

## Load performance observations

Same host: **AMD Ryzen 9 9955HX 16-Core Processor**, 16 CPUs in affinity,
glibc **2.41**. Rust **1.95.0**, portable Release opt-level 3,
thin LTO, one codegen unit; C# SDK **10.0.404**, Release with tiering
disabled. The benchmark takes the shared test lock and ran after builds/tests
finished. These are shared-host startup observations, not a simulation or rig
speedup claim or target.

Both languages load **all fourteen static tables**. Core IO and JSON dumping
are excluded. Seven fresh-process samples use 100 warmups and then 10,000
synthetic or 1,000 mounted-core loads. Rust also reports plain parse-plus-load.
C# reports preparsed `StaticCore.Load`.

| Input | Recipe | Median µs | Min–max µs | Allocation requests/load | Bytes/load |
| --- | --- | ---: | ---: | ---: | ---: |
| Synthetic | Rust load | 0.827 | 0.808–0.937 | 26 | 5,820 requested |
| Synthetic | Rust parse + load | 0.864 | 0.839–0.918 | 26 | 5,820 requested |
| Synthetic | C# StaticCore.Load | 2.940 | 2.900–3.160 | not measured | 18,320 managed |
| Mounted core | Rust load | 64.969 | 63.364–67.166 | 306 | 683,340 requested |
| Mounted core | Rust parse + load | 67.529 | 66.009–70.636 | 306 | 683,340 requested |
| Mounted core | C# StaticCore.Load | 680.551 | 678.054–687.509 | not measured | 2,389,256 managed |

The next recipe also reads maps/ranks and validates authored plans, including
warm filesystem IO in both languages. It uses 1,000 synthetic or 100 mounted
loads per sample. Synthetic catalogs have two maps/two ranks and no authored
plan for that core name; mounted catalogs validate all four public bundled
plans (676 steps). A single pre-existing unbooted C# Server is used for its
actual maps loader; construction is excluded. No core geometry is loaded.

| Input | Recipe | Median µs | Min–max µs | Allocation requests/load | Bytes/load |
| --- | --- | ---: | ---: | ---: | ---: |
| Synthetic | Rust load | 5.453 | 5.057–6.323 | 48 | 6,827 requested |
| Synthetic | Rust parse + load | 5.116 | 5.074–6.043 | 48 | 6,827 requested |
| Synthetic | C# StaticCore.Load | 12.330 | 12.213–12.518 | not measured | 34,864 managed |
| Mounted core | Rust load | 15,742.628 | 15,617.877–16,029.731 | 222,307 | 21,621,592 requested |
| Mounted core | Rust parse + load | 15,520.672 | 15,389.086–15,619.385 | 222,307 | 21,621,592 requested |
| Mounted core | C# StaticCore.Load | 41,075.582 | 40,467.393–41,664.649 | not measured | 45,679,574 managed |

Thus the mounted full core plus catalogs has medians **15.743 ms Rust /
41.076 ms C#**. Small parse/preparsed reversals are measurement noise, not an
optimization claim. Plan parsing/validation is cold boot work and dominates
this recipe; no per-tick allocation or throughput claim is made.

Rust allocation requests/requested bytes come from the unchanged Linux/glibc
H18 external preload meter, subtracting a zero-measured-load process with the
same warmup. Small argv-length fractions are rounded above. C# uses managed
thread-allocation bytes; these are different measures, not peak/live memory or
RSS. Timing samples omit the shim. Full samples and binary/profile digests:
[performance-tables.json](RS_H19_TABLES_II_CATALOGS_assets/performance-tables.json),
[performance-catalogs.json](RS_H19_TABLES_II_CATALOGS_assets/performance-catalogs.json),
[host-profile.json](RS_H19_TABLES_II_CATALOGS_assets/host-profile.json).
Reproduction is in `tools/rs-igc-oracle/README.md`.

## Dependencies, change tracking and hygiene

`DEPENDENCIES.md` reviews the existing serde_core traits/raw JSON token feature
and the new pinned ICU collation closure. The original shared serde_json
entry is untouched; an additive always-true target dependency unifies its
required raw-value feature. The target-filtered metadata inventory contains
**43 locked packages**, including 41 registry packages. All licenses remain
inside the existing allowlist. No source/license/advisory exception was added;
server `forbid(unsafe_code)` remains. Initially absent `cargo-deny 0.19.0` was
installed into ignored scratch storage: **advisories, bans, licenses, sources
all OK**. The existing SPDX generator checks locked checksums/features and
retains registry license notices. Per-package review and SPDX/feature inventory
are in the evidence directory. No new runtime env var, service, deployment
store or listener was added; Compose definitions need no change.

The no-commit adapter delegates to the unchanged classifier:
`python3 tools/rs-oracle/config/classify_wip.py --from 93d0db15 --to WIP --audit-clean`.
It reads the worktree without staging or creating Git objects. There are no
watched C# production-path changes. Its audit plus eight explicit rows in
`changes.csv` have owner **RS-H19**, commit **PENDING**, and outstanding reviewer
disposition. Integration replaces PENDING. The glossary adds only H19's bullet;
shared module/test/ledger registrations retain existing order. Thirteen native/
C# provenance rows in `docs/parity/rs-h19-tables-catalogs.csv` are test-only and
claim no running-backend gameplay credit.

Glossary links, all repository parity matrices and whitespace checks pass.
The commit-based publish guard reports no new commits; a separate worktree
scan covers every candidate file for secrets, personal emails, absolute home
paths, private IPs, prohibited media and protected-path edits. Public binary
fixtures are reviewed authored patterns, numeric controls and the synthetic
research graph, reproduced exactly by C#. Evidence remains below 2 MB.
The final [hygiene receipt](RS_H19_TABLES_II_CATALOGS_assets/hygiene.json) records
counts and bytes. No client, CVH, Collision, journal/replay/tape/determinism
production path was changed. HEAD/index and the supplied brief remain untouched.

Final closure: **2026-12-05T21:25:22Z**, within the four-hour cap. All changes remain in the
working tree for review; no commits, pushes or stash were performed.
