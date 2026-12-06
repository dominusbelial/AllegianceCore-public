# RS-H22 — generated map topologies

Started: **2026-12-06T02:49:09Z**. Finished: **2026-12-06T03:14:58Z**.
All times are UTC readings from `date -u`; elapsed work is within the four-hour cap.
Codex lane; base **d59cdbe7**; frozen C# oracle **85ec8623**.
No commits, pushes or stash. Changes remain in the working tree.

## Brief items

| Item | Status | Start (UTC) | End (UTC) | Evidence |
|---|---|---|---|---|
| 1. Seeded .NET Random | done | 2026-12-06T02:49:09Z | 2026-12-06T03:06:27Z | Eight seeds × 100,000 draws per method plus mixed calls: full hashes, prefixes and continuation samples; large ranges and exact invalid-bound refusals. |
| 2. All topologies | done | 2026-12-06T02:49:09Z | 2026-12-06T03:06:27Z | Fifteen families, both MapSize branches, 2–6 sides, original ordering, names, decoration and warp geometry; shared H21 RNG. |
| 3. Canonical graph and draws | done | 2026-12-06T02:50:29Z | 2026-12-06T03:12:07Z | 794 full C#/Rust graph/transcript byte streams ×3; all also match in Release. Existing row/writer contract reused. |
| 4. Equality and refusals | done | 2026-12-06T02:57:26Z | 2026-12-06T03:12:18Z | Six new Rust tests ×3 alone; 52 workspace tests ×3; field/skip negative controls; all compatibility checks pass. |
| 5. Performance | done | 2026-12-06T03:10:59Z | 2026-12-06T03:11:17Z | Seven fresh-process Release samples per family; existing external allocation meter and C# managed-byte counters. |
| 6. Ledger, glossary, parity and hygiene | done | 2026-12-06T03:02:21Z | 2026-12-06T03:14:58Z | Nine RS-H22 PENDING ledger rows, 24 test-only parity rows, glossary, MIT notice and clean worktree-content checks. |

## Implementation and consumer boundary

`src/Allegiance.Server.Rust/src/data/net_random.rs` owns an inline 56-int
state. It implements `Next()`, `Next(max)`, `Next(min,max)` and `NextDouble()`
for explicit-seed .NET 10 `CompatSeedImpl`/`CompatPrng` (the implementation
formerly named `Net5CompatSeedImpl`). Zero/equal bounds still consume a sample;
large ranges consume the extra sign sample; invalid bounds consume nothing.
Initialization and integer updates preserve unchecked arithmetic, including
Int32.MinValue, Int32.MaxValue, zero and negative seeds. H21 civilization
resolution now uses this type instead of its private partial RNG.

Source: `dotnet/runtime` tag `v10.0.0`,
`System/Random.CompatImpl.cs:17-51,256-400`. Its MIT notice is retained in
`src/Allegiance.Server.Rust/THIRD_PARTY_NOTICES.md` and the source-derived
review is recorded in `docs/plans/rust-server/DEPENDENCIES.md`. No crate,
feature, Cargo.lock, unsafe-code or allocator-policy change is introduced.

`data/topology.rs` and `topology/links.rs` return owning H19 cluster/warp rows,
ordered side IDs and layout counts. The ordinary multi-sector path makes
three heap allocation requests for the contiguous cluster, side and warp
vectors; Brawl makes two. Names, posters, planets and geometry are inline.
Warp placement uses stack counts/ordinals instead of allocating a dictionary
and a list per sector. Optional recording wraps the caller-owned RNG; ordinary
generation has no transcript allocation. The caller retains its generator at
exactly the pre-population boundary for RS-H23.

The generator preserves all fifteen families: SingleRing, DoubleRing, BigRing,
HiLo, HiHigher, LargeSplit, InsideOut, Star, PinWheel, DiamondRing, SnowFlake,
Grid, EastWest, SplitBase and Brawl. Duplicate warp pairs, including DoubleRing's
parallel pairs at two sides, are retained. LargeSplit forces two home slots; InsideOut
forces one and uses the hidden-to-player center link; EastWest forces two
13-sector halves; Brawl is one neutral sector with no links. MapSize is tested
as zero/nonzero, including negative and maximum nonzero values. Civilization
IDs are only length-checked by this topology phase, as in C#.

Validation retains the public C# order: team lower bound, upper bound, civ-ID
length, family validity, then unknown topology. DiamondRing needs more than
two teams; EastWest needs exactly two. The lazy seed selector follows
`Server.Lifecycle.cs:1211-1214,1516-1519`: rotation seed, configured seed,
mission-stream `Next()`, then the host's ambient seed draw. Only the selected
source executes; there is no new process-global entropy source.

`Topology::into_map` supplies an empty-population H19 map for H23. Population,
home/station placement, rocks, neutrals, treasures, objectives and runtime
objects remain out of scope. H21's generated-boot deferral stays intact.
No sim tick, client change, listener or running Rust backend is enabled.

## Independent oracle and exact equality

`tools/rs-igc-oracle/H22.cs` extends the existing IGC executable. Accepted
cases call the unchanged production constructor, `GenerateLayout` and
`PlaceWarps` through reflection, stopping before `PopulateClusters`. Invalid
cases call public `Generate` to obtain its actual exception class/message and
ordered gates. No C# production seam or behavior change was needed. Synthetic
constants provide the universe radius; H22 needs no private artwork.

The producer runs the current base's production assembly; the topology
algorithms match the frozen oracle. Since 85ec8623, the relevant generator
changes only add RS-H03's optional recorder plumbing and tape parameter.
Actual source hashes are retained in [build-gates.json](RS_H22_assets/build-gates.json).

The matrix contains **794 outcomes: 735 accepted and 59 refused**. Eight seeds
are Int32.MinValue, Int32.MinValue+1, -42, -1, 0, 1, 42 and Int32.MaxValue.
Every family runs at 2/3/4 sides and MapSize 0/1, including exact forbidden
family/side combinations. Additional cases exercise 5/6-side cross links,
default and invalid parameter ordering, unknown positive/negative types,
extra civ slots, negative/maximum MapSize, zero/negative-zero/negative/tiny
and custom radius bits. Every family is public.

`fixtures/topology/cases.json` stores three SHA-256 digests per case: whole
envelope, graph and draw transcript. One short complete graph is retained in
`single-ring.json`. The live Python checker compares **every full raw C# and
Rust byte stream**, using temporary length-framed files rather than storing
megabytes of dumps in the repo. Framing is a u32 little-endian length followed
by canonical UTF-8 JSON bytes. The envelope is versioned
`rs-generated-topology/1`, reusing `rs-decoded-tables/1`, H19 cluster/warp
records, default .NET escaping, sorted properties, original array order,
raw IEEE bits, two-space indentation and final LF.

Draw records carry operation, both argument slots and exact returned bits;
array position is the call ordinal. They count IMapRandom calls, so a large
range's second internal subtractive sample is not mislabeled as another
public call. `random.json` separately proves **40 sequences / 4,000,000
values**: eight seeds × four methods and a mixed sequence, 100,000 values
each. Each sequence retains eight prefix values, SHA-256 of fixed-width
little-endian result bits and the next continuation value. Range cases
straddle the Int32.MaxValue threshold and cover the full Int32 span.

Negative controls run the real Rust generator. Flipping the lowest ScreenX
bit names `topology.Outcome.Clusters[0].Data.ScreenX.f32` and changes the dump
hash. Removing transcript ordinal 1 names `Draws[1].Value`; skipping one source
value before generation names `Draws[0].Value` and the changed
`graph.Clusters[0].Data.StarSeed`. No float tolerance is used. The benchmark
also rechecks all 794 complete dumps using both Release binaries before timing.

## Provenance and verification

The 24 rows in `docs/parity/rs-h22-generated-topologies.csv` cite native
`Igc/mapmakerigc.cpp`/`.h` and `igc.h` plus the unchanged C# port. Native
references were checked against the mounted source. Ring generation/counts
are `mapmakerigc.cpp:647-678,879-893`; naming is `21-41,119-128`;
decoration is `550-644`; aleph records and cross links are `705-855`;
the per-family rows cite their individual methods through `2625`.
C#'s .NET RNG, deterministic screen/warp circles, validation wording and server
seed precedence are explicitly identified as port policy. Native cosmetic
randomization/pruning and reveal steps are absent from the C# oracle too.
All rows have **test-only** reachability; no gameplay parity credit is claimed.

- `cargo fmt --check` and `cargo clippy --workspace --all-targets --locked -- -D warnings`: pass.
- Six new Rust tests **×3 alone** and **52 workspace tests ×3**: pass. Final semantic changes, including shared H21 RNG and allocation sizing, are covered. See [rust-gates.json](RS_H22_assets/rust-gates.json).
- IGC/H19/H21/H22 checker: **10/10 ×3 with artwork**; **6 passed / 4 explicit private-corpus skips** without artwork. All 794 full topology byte streams match each run.
- Mounted H18/H19 checks: 38 inputs and 162 tables, plus actual maps/ranks and four bundled plans, remain clean. H21's 39 catalog entries retain 37 successful maps in ordinary/debug modes and two matching missing-file refusals.
- H20 CVH checker: **4/4 with artwork**, covering 627 CVHs and 447 hull / 143 station type geometries; **2 passed / 2 explicit private-corpus skips** without it.
- H06 bundle: all 19 payload files, manifest and SHA256SUMS match; mounted private hashes verify. See [oracle-gates.json](RS_H22_assets/oracle-gates.json).
- `dotnet build AllegianceCore.slnx`: **0 warnings / 0 errors**. `tools/build-tools.sh`: **all 169 projects green**, also with zero warnings/errors. `NuGetAudit=false` was supplied. The read-only global NuGet cache required writable scratch package/HTTP caches with the existing cache as fallback. Debug and Release oracle builds pass.
- `cargo deny --locked check`: **unavailable** (`cargo: no such command deny`). No dependency or lockfile changes were made; the upstream source license notice is retained.
- No C# production change or seam was added, so the brief's conditional fast tier was **not required** and was not run. No training/HUD work is included.
- Every .NET oracle run took `/tmp/allegiance-test-tiers.lock`. All builds and checks completed within the time cap.

## Performance observations

Measured **2026-12-06T03:10:59Z–2026-12-06T03:11:17Z** after other
builds finished, under the shared test lock. Host: AMD Ryzen 9 9955HX,
16 affinity CPUs, x86-64, glibc 2.41. Rust 1.95.0 Release uses opt-level 3,
thin LTO, one codegen unit and the system allocator. C# SDK 10.0.404 / runtime
10.0.15 uses Release with `DOTNET_TieredCompilation=0`.

Each family has seven fresh-process timing samples, 100 warmups and 10,000
measured generations. Parameters are seed 42, MapSize 1, radius 3000 and four
sides, except EastWest's required two. RNG initialization, layout, decoration,
linking and warp placement are included. IO, core decode, parameters, JSON,
recording and population are excluded. C# includes reflection and tuple boxing;
Rust constructs its dense cold rows. These are startup observations, with
that harness overhead included, not a whole-server or steady-tick claim.

| Family | Rust median µs | C# median µs | Rust allocation calls | Rust requested bytes | C# managed bytes |
|---|---:|---:|---:|---:|---:|
| SingleRing | 1.259 | 4.247 | 3 | 7608 | 20,480 |
| DoubleRing | 1.918 | 5.749 | 3 | 7608 | 31,544 |
| PinWheel | 0.914 | 3.116 | 3 | 5072 | 16,904 |
| DiamondRing | 1.964 | 6.130 | 3 | 10144 | 31,192 |
| SnowFlake | 2.837 | 8.594 | 3 | 12680 | 51,080 |
| SplitBase | 1.853 | 5.849 | 3 | 10144 | 30,456 |
| Brawl | 0.215 | 0.908 | 2 | 94 | 5,584 |
| BigRing | 1.845 | 5.680 | 3 | 10144 | 30,008 |
| HiLo | 2.210 | 6.842 | 3 | 13314 | 35,848 |
| HiHigher | 3.206 | 9.596 | 3 | 18386 | 52,960 |
| Star | 3.202 | 9.775 | 3 | 17752 | 53,032 |
| InsideOut | 2.860 | 8.654 | 3 | 15850 | 50,432 |
| Grid | 3.050 | 8.935 | 3 | 15216 | 52,200 |
| EastWest | 3.353 | 9.832 | 3 | 16484 | 55,128 |
| LargeSplit | 3.029 | 9.309 | 3 | 18386 | 51,040 |

All samples and binary hashes are in [performance.json](RS_H22_assets/performance.json).
Rust allocation requests/bytes use the existing Linux/glibc preload shim,
subtracting a zero-measured-loop process with identical startup/warmup.
C# uses `GC.GetAllocatedBytesForCurrentThread`; these are different measures,
not live bytes or RSS. Byte counts in the table are rounded to the nearest
byte; the receipt preserves the tiny process-output baseline residual.
No allocator or dependency policy was changed.

## Ledger and public repository hygiene

The existing no-commit adapter delegates to the frozen classifier:
`python3 tools/rs-oracle/config/classify_wip.py --from d59cdbe7 --to WIP --audit-clean`.
It maps WIP queries to read-only working-tree reads without staging, commits,
stash or new Git objects. No watched C# production contract changed. The audit
row plus eight explicit data/tooling/documentation rows have owner **RS-H22**
and commit **PENDING** in `changes.csv`; reviewer disposition remains
outstanding. No Claude verification or committed implementation SHA is claimed.

The glossary indexes the RNG/topology modules, tests, oracle and report.
No service, store, port or runtime environment variable was added, so no
Compose change is needed. Protected server/client/determinism and
runner/checkpoint/diff/journal/state/tape paths remain untouched.
Fixtures contain authored public names/numbers and synthetic constants,
regenerated independently by C#. No private game data, media, secret, personal
email, absolute home path or private IP was added. Private dumps were never
retained as evidence. HEAD, index and Cargo.lock are unchanged. The user-supplied
brief is untouched and untracked. The publish guard reports no new commits;
the separate worktree scan covers actual unstaged and untracked content.
Evidence remains below 2 MB; final counts are in
[hygiene.json](RS_H22_assets/hygiene.json).
