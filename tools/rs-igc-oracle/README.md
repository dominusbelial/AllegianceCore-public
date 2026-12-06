# RS-H18 IGC tables I oracle and benchmark

The C# oracle SHA is `85ec8623`. Production C# readers are unchanged. This tool
references Core and Server and calls their real readers; it adds no production seam.
`Program.cs` generates independent patterned public cases, including all part
subtypes, signed IDs, 400-bit technology masks, hull hardpoints, ASCII escaping,
raw IEEE controls, wrapper choices, encrypted partial DWORDs and refusal classes.
No private bytes enter these fixtures. The H06 bundle stays unchanged.

From the repository root (Rust 1.95.0 on PATH):

```sh
export PATH="$HOME/.cargo/bin:$PATH"
export CARGO_HOME="$PWD/.scratch/cargo-home"
python3 tools/rs-igc-oracle/check.py
cargo +1.95.0 test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --test igc_tables --locked
cargo +1.95.0 run --manifest-path src/Allegiance.Server.Rust/Cargo.toml --example igc_tables --locked -- \
  dump tools/rs-oracle/bundles/v1/synthetic-core.igc
```

Add `--encrypted` after the dump path for the encrypted fixture. Format selection
is explicit; filenames do not select encryption. The offline dump uses
`rs-decoded-tables/1` and projects `Constants`, `HullTypes`, `Launchers`,
`PartTypes`. Each table retains the H06 name, ordered IDs, count, canonical rows
and SHA-256 of exact .NET row bytes. Weapon rows remain part rows with an inline
weapon tail, matching C#. Metadata properties are sorted; row bytes/hashes are
identical to H06. The other H19 tables remain framed and available to future
consumers; `CoreParts` deliberately does not decode or validate their payloads.

`check.py --no-build` uses already built Debug tools. It runs the tests in
`tests/Allegiance.Server.Rust.Tests/test_igc_oracle.py`. Public mode regenerates
every fixture in a temporary directory and compares bytes. With the existing
`ALLEGIANCE_ARTWORK_PATH` mounted, the actual H06 private exporter verifies its
frozen input locators/hashes and supplies expected counts, IDs and table hashes.
Rust private row dumps stay in captured memory; the H06 receipt remains in a
temporary directory outside the repository. Missing inputs cause a real
`unittest` skip with **private corpus missing**. Hash mismatches fail. CI runs
this disposition explicitly. Every C# oracle/test invocation uses
`/tmp/allegiance-test-tiers.lock`.

To intentionally regenerate the public oracle cases for review, build the C#
project and run `export OUTPUT` under that lock with a fresh output directory;
compare OUTPUT with `tests/Allegiance.Server.Rust.Tests/fixtures/igc/` before
replacing files. Expected values never come from Rust.

## Performance recipe

```sh
cargo +1.95.0 build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --release --example igc_tables --locked
dotnet build tools/rs-igc-oracle/rs-igc-oracle.csproj -c Release
python3 tools/rs-igc-oracle/bench.py
```

`bench.py` is Linux/glibc-only, uses GCC and no new crate. Run when other builds
are idle. Seven fresh-process samples use 100 warmup loads, then 10,000 synthetic
or 1,000 real-core loads. IO and JSON serialization are excluded. Rust reports
both preparsed `CoreParts::load` and parse-plus-load. C# reports preparsed
`StaticCore.Load`, optimized Release with tiering disabled. Rust covers four
tables; C# covers all fourteen, so these are scope-labeled startup observations,
not full-port speedup claims or a performance target.

The external `allocations.c` preload shim counts malloc/calloc/realloc/aligned
requests and requested bytes, including successful slab/index growth. Subtract
the identical zero-measured-load process (including warmup) to remove startup.
This changes no Rust allocator and leaves `forbid(unsafe_code)` intact. The
count is allocation requests, not live bytes or RSS. Timing runs omit the shim.
C# uses `GC.GetAllocatedBytesForCurrentThread`; its bytes are managed allocations
and are labeled separately. No C# allocation-call count is claimed. The report
records host/toolchains, exact results and missing-corpus disposition.

## RS-H19 complete tables and catalogs

`dump-full FILE [--encrypted]` extends the same reader, dense-row layout and
canonical writer to all fourteen core tables and all four ordered map tables.
The compatibility `dump` command still projects the four H18 tables. Every
canonical row-array byte and hash is compared with the unchanged H06 bundle.
`records.rs` also decodes runtime treasure and buoy payloads; the file loaders
refuse those record kinds because C# does. Color, textures, icons, posters,
planets, HUD and sound fields are retained even when server simulation ignores
them. No visual-only object graph is constructed.

`H19.cs` extends this oracle executable, referencing the unchanged Server
assembly to call its real private maps loader/resolvers through reflection.
It adds no production seam. The `fixtures/catalog/` cases cover patterned
records, all new exact/minimum lengths, ignored treasure header counts,
duplicate IDs, empty core tables, dangling references, launcher namespace
collisions, ordered duplicate map records, maps/ranks text and encodings, strict
plan JSON, prerequisite/obsolete rules, directory validation, auto/named/generated
selection, override precedence and cache leases. C# business/data refusal
classes and messages are exact. JSON parsers retain their native diagnostic
wording; their refusal class and admission outcome are compared, not STJ's
byte-position prose. Plan doubles retain raw bits, including signed zero,
correct decimal rounding, underflow and accepted numeric overflow; invalid
wait durations are rejected by validation.

`check.py` now runs both H18 and H19 public drift and private acceptance.
H19 compares every core/map table from the frozen private manifest, plus exact
in-memory C# bytes for maps, ranks and all bundled plans. Missing corpus yields
an explicit `private corpus missing` unittest skip for each private test.
Neither private decoded rows nor original assets are saved or printed.

```sh
cargo run --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --example igc_tables -- \
  dump-full tools/rs-oracle/bundles/v1/synthetic-map.igc
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --test catalog_tables
```

The cache owns an `Arc` entry per case-insensitive name while explicit RAII
leases exist. Retain checks identity, not content equality. The final release
removes the entry even if callers retain an `Arc` to the old immutable data;
those callers remain valid while the next load reads fresh content. Double
release is harmless. `read_version` never parses a body or acquires a lease;
it recognizes the native text-folder version marker. `load_with` is the asset
import boundary, and `load_binary` is the binary IGC convenience provider. This
session does not add a CSV text-core importer. There is no global mutable cache.

The default full benchmark loads all fourteen tables in both languages:

```sh
python3 tools/rs-igc-oracle/bench.py --full
python3 tools/rs-igc-oracle/bench.py --full --catalogs
```

Build the same Release binaries first. `--catalogs` includes filesystem IO for
maps/ranks and authored-plan validation in both languages; core bytes remain
pre-read. Synthetic catalogs are authored in a temporary directory, with no
plans for the synthetic core name. The mounted core validates all four public
bundled plans. Catalog recipes use 1,000 synthetic or 100 private loads per
sample; table-only counts retain the H18 10,000/1,000 recipe. Each has 100
warmups and seven fresh-process timing samples, plus separate allocation-meter
runs. C# maps reflection targets one pre-existing unbooted Server object, so
server construction is excluded. Rust also reports parse-plus-load. Catalog
IO is warm-cache startup work, not a tick or cold-disk throughput measurement.
Run after builds and tests are idle; the harness takes the shared test lock.

## RS-H21 authored boot tables

The same C# oracle now calls the unchanged production `Mission.Assemble`,
`ReplaceUnavailableStationTypes`, home/civ helpers, debug topology, optional
required-tech union grant, and initial-miner creation. Reflection stays in
`H21.cs`; no C# production seam, host boot, listener or tick is introduced.
`export-h21 OUTPUT` regenerates the public outcomes into an empty directory.
Core/map inputs and identical expected dumps are deduplicated by SHA-256;
`fixtures/file_map/cases.json` names each input, option document and expected
file. Only authored zero/numeric/text records and the frozen public H06 bundle
are used. Rust tests compare the actual C# UTF-8 bytes, including escaping,
field order, raw float bits and final LF. A negative control flips a warp's
position bit in the binary input and names the affected boot field.

```sh
cargo build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --examples
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --test file_map
cargo run --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --example file_map -- \
  boot CORE MAP OPTIONS
# Equivalent oracle command (under the shared test lock):
flock /tmp/allegiance-test-tiers.lock dotnet tools/rs-igc-oracle/bin/Debug/net10.0/rs-igc-oracle.dll \
  boot CORE MAP OPTIONS
python3 tools/rs-igc-oracle/check.py --no-build --boot-receipt /tmp/boot-digests.json
```

`OPTIONS` is an offline envelope containing `game` (the real camelCase
GameConfig DTO), `debugMode`, optional `testUnlock`, `matchNumber` (positive),
explicit resolved `civSeed`, and `spawnCount`. Defaults are in `H21.Options`.
Library callers use `BootOptions::from_resolved` with H17's already resolved
config and the host's selected rotation entry/seed. This is a projection, not
another server configuration parser. It does not enable H17-refused runtime
settings or choose/schedule rotations. RS-H23 replaces the generated deferral
with `BootOutcome::Generated`, containing the complete populated world and
ignoring authored map bytes. `file_map::boot` now completes either source;
`assemble_bootstrap` explicitly retains the H21 snapshot boundary. `fromMapGen`
is an independent debug-policy fixture seam for an already supplied graph.

The canonical envelope uses `Schema=rs-decoded-tables/1` and
`BootVersion=rs-file-map-boot/1`. It retains full decoded sector, warp, rock and
station records, sector membership/mixed pickable order, the mission runtime
station registry, dangling snapshot, side/home/tech and buyable-hull data,
initial-miner descriptors and join-position previews. Previewing the ordinary
spawner holds its connected-peer count at zero; the debug preview advances
its actual monotonic closure ordinal. Neither preview inserts Rust ships.
The C# file loader refuses runtime treasure and buoy records, so these tables
are empty, with explicit refusal fixtures rather than invented imports.
The version-1 authored H21 dump intentionally remains a pre-population
snapshot for regression comparison. Its three generated selections now reach
the actual H23 population refusal in the zero-radius H21 synthetic core (one
deduplicated expected fixture changes). Full generated and authored boots use
the H23 envelope below. No simulation/loadout implementation is claimed.

With `ALLEGIANCE_ARTWORK_PATH`, the checker obtains the actual catalog and
legal civ IDs from C#, checks the frozen H01 input hashes, and compares every
catalog entry in ordinary and debug modes. Present maps must boot successfully;
frozen missing files must give the same refusal bytes. Private decoded rows
remain in captured memory, and only per-map names/status/digests are written
to the optional receipt. Without the corpus it reports **private corpus
missing** as a real unittest skip. All .NET oracle executions share
`/tmp/allegiance-test-tiers.lock`. The existing Rust CI oracle step includes
these checks automatically.

The boot-only benchmark reuses H18's external Linux/glibc allocation meter:

```sh
cargo build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --release --locked --example file_map
dotnet build tools/rs-igc-oracle/rs-igc-oracle.csproj -c Release -p:NuGetAudit=false
python3 tools/rs-igc-oracle/boot_bench.py --output /tmp/boot-performance.json
```

Seven fresh-process samples use 100 warmups, 10,000 measured synthetic boots
or 100 per private map. Core/map bytes are decoded once; IO, decoding, JSON,
join previews and H23-generated population are excluded. The default ordinary
configuration includes compatibility, home/tech resolution and initial miners.
Rust constructs dense boot descriptors; C# constructs its real Mission/Ship
objects, preferred loadouts and buckets through the private helper calls.
Reflection and those richer C# allocations remain included and are labeled.
These are startup scope observations, not a whole-server speedup claim. Rust
allocation calls/requested bytes subtract a zero-measured-loop baseline;
C# uses per-thread managed bytes. Neither measures live/peak memory or RSS.
The harness holds the shared test lock for the entire measurement.

## RS-H22 generated topology and explicit-seed RNG

`H22.cs` extends this executable with the unchanged production topology phase:
private `MapGenContext`/generator construction, `GenerateLayout`, then
`PlaceWarps`. It stops before `PopulateClusters`. Invalid parameter cases
call public `Generate` for the exact ordered validation/refusal. Synthetic
constants supply universe radius; no private artwork is needed for H22.
No C# production seam, server boot, listener or tick is introduced.

The 794 public cases cover all 15 families, eight edge/ordinary seeds,
2/3/4 sides and both size branches, plus 5/6-side links, noncanonical map sizes,
radius controls and validation order. Full raw dumps and per-draw operations,
bounds and value bits are byte-equal in `check.py`; large intermediate streams
are temporary, length-framed canonical JSON bytes (u32 little-endian length).
The compact `fixtures/topology/cases.json` retains graph/draw/envelope SHA-256
for offline Rust tests. `single-ring.json` retains a short full-byte example.
`random.json` retains independent C# prefixes, full 100,000-draw hashes and
next-sample state for eight seeds × four methods and a mixed sequence.
It covers small/equal/zero bounds and the large-range sign-sample path.

```sh
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --test net_random --test topology
cargo build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --example topology
# TYPE TEAMS MAPSIZE SEED CIVCOUNT RADIUS_BITS (3000f = 453b8000):
cargo run --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --example topology -- \
  topology 0 2 0 42 2 453b8000
flock /tmp/allegiance-test-tiers.lock dotnet tools/rs-igc-oracle/bin/Debug/net10.0/rs-igc-oracle.dll \
  topology 0 2 0 42 2 453b8000
# Regeneration, into a fresh empty directory (expected bytes come only from C#):
flock /tmp/allegiance-test-tiers.lock dotnet tools/rs-igc-oracle/bin/Debug/net10.0/rs-igc-oracle.dll \
  export-h22 /tmp/rs-h22-review
python3 tools/rs-igc-oracle/check.py
```

The Rust generator borrows a caller-owned `MapRandom`, so H23 can continue
at the exact population-boundary ordinal. No global RNG or ambient-entropy
policy is added. `NetRandom` is a reusable inline state, now shared with H21's
civilization draws. Seed selection preserves rotation > configured > mission
stream > host-supplied ambient seed, and evaluates only the selected source.
Generated runtime boot remains deferred until the population consumer lands.

To measure all fifteen families (4 sides, except EastWest's required 2;
MapSize=1, seed=42, radius=3000), build Release tools first, then run:

```sh
cargo build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --release --example topology
dotnet build tools/rs-igc-oracle/rs-igc-oracle.csproj -c Release
python3 tools/rs-igc-oracle/topology_bench.py --output /tmp/rs-h22-performance.json
```

Seven fresh-process timing samples use 100 warmups and 10,000 measured
layout/placement generations. RNG initialization and graph construction are
included; IO, core decode, JSON, recording and population are excluded.
C# also includes the reflection/tuple-boxing harness overhead. Allocation
requests/bytes use the existing Linux/glibc preload meter with a zero-loop
baseline; C# managed bytes use `GC.GetAllocatedBytesForCurrentThread`.
No allocator or steady-tick performance claim is made.


## RS-H23 complete population

`H23.cs` extends this same executable and reuses the H21 projection. It invokes
the unchanged public production generator with the existing map-tape seam,
then `Mission.PopulateGoalObjects` / `PopulateFileMap` / `PopulateTreasures`.
The mission RNG is an independent seeded `Random` subclass delegating to a
real `System.Random`; recording never supplies expected outcomes. The public
fixture core extends H21's authored numeric core with valid radius/lens/He3,
a final pedestal and weighted synthetic treasure sets. No private bytes enter
public fixtures. Core variants cover malformed-but-decodable amounts and
geometry. Map variants cover wrapped reserved IDs and static-only stations.

```sh
cargo build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --examples
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --test population
cargo run --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --example population -- \
  population CORE MAP OPTIONS
flock /tmp/allegiance-test-tiers.lock dotnet tools/rs-igc-oracle/bin/Debug/net10.0/rs-igc-oracle.dll \
  population CORE MAP OPTIONS
python3 tools/rs-igc-oracle/check.py --no-build --population-receipt /tmp/population-digests.json
```

The existing offline `game` envelope gains `missionSeed` and `rotationSeed`;
`game.mapGen.seed` supplies the configured map seed. Rotation > configured >
mission `Next()` matches the host (file maps have no configured map-gen seed).
Both generators are explicit, reproducible streams; no process-global entropy
is added. `population::populate_generated` consumes H22's existing topology
and its retained RNG directly. `population::boot_with` accepts caller-owned
map and mission RNGs; `population::boot` and `file_map::boot` are convenience
complete boots from the resolved options. Debug, unlock and initial miners
run after population. Initial boot time is zero in this offline contract.

`BootVersion=rs-populated-boot/1` retains the H21 fields and adds ordered
runtime treasures, per-sector treasure/pickable memberships, initial ranking
counts, next object/station counters and separate `MapDraws`/`MissionDraws`.
Every float uses the existing raw-bit contract. Global rock registration
preserves imports first and then filled rocks; sector order is independent.
The 1,144-case fixture manifest covers eight edge seeds, all fifteen families,
2/3 sides, both map sizes and home swaps (including genuine refusals), plus
all research paths, zero specials/counts, weighted and missing treasure sets,
part amounts, seed precedence, malformed amounts/geometry, Enum.TryParse type grammar and 2/3-side authored
ordinary/debug boots. Rust validates independent whole/component hashes; the
Python checker compares every complete C#/Rust byte stream in temporary
length-framed files. The negative controls name a flipped ore bit and a
skipped draw at the actual H22/H23 boundary.

The private core also drives all families at 2/3 sides and two-side home
swaps, proving distinct civilization initial-station types in 45 additional
complete streams (42 boots and three matching topology refusals).
The mounted maps.txt set is checked in ordinary/debug modes after validating
its frozen input hashes. Private decoded rows stay in memory; the optional
receipt contains metadata and digests only. Missing artwork is an explicit
**private corpus missing** unittest skip. Checker scripts take their own
`/tmp/allegiance-test-tiers.lock`; never wrap them in `flock`.

```sh
cargo build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --release --locked --examples
dotnet build tools/rs-igc-oracle/rs-igc-oracle.csproj -c Release -p:NuGetAudit=false
python3 tools/rs-igc-oracle/population_bench.py --output /tmp/population-performance.json
```

Population-only timing has two regions: generated `PopulateClusters` (or Rust
`populate_generated`) after layout/warp placement, then runtime goal/treasure
population and authored rock fill after mission assembly. No IO, JSON, tape
recording, debug, unlock or initial miners are timed. C# static-region
reflection is included. Rust teardown is outside the creation timers; C#
timings include any GC triggered inside those calls. Each process warms
100 iterations; seven fresh
process samples measure 200 iterations by default. The existing glibc shim
recognizes safe stderr write markers from the Rust example, counts allocation
requests only inside those regions, and resets after warmup. No unsafe Rust,
allocator switch or crate is introduced. C# counts managed requested bytes
inside the same regions. Full cold-boot timing remains available through
`population-bench`. These are startup observations, not a server/tick claim.

## RS-H24 fixed-time owner and arena

`H24.cs` extends this oracle rather than creating a new app: the public H23
synthetic core/map corpus already exercises authored and generated boots. It
calls the unchanged production host assembly, allocators, tick work/cadence,
rotation, shutdown and drain methods through existing public/reflection APIs.
No C# production seam or listener is added. Input scripts and independently
exported raw-bit canonical output are in
`tests/Allegiance.Server.Rust.Tests/fixtures/tick-owner/`.

```sh
cargo build --locked --example tick_owner --manifest-path src/Allegiance.Server.Rust/Cargo.toml
python3 tools/rs-igc-oracle/check_h24.py --no-build
```

The checker takes `/tmp/allegiance-test-tiers.lock` itself. Never wrap it in
`flock`. It regenerates C# fixtures in a temporary directory and compares every
byte against both Rust and saved goldens. The manifest hashes source, input
scripts and goldens. `--write` explicitly refreshes public goldens only after
C#/Rust equality succeeds. Full 16-bit ID exhaustion invokes the real C# scans
and takes appreciably longer than ordinary scripts. Private files are neither
required nor exported for H24; the ordinary `check.py` still verifies H18–H23.

The standalone example takes a script path, or `SCRIPT bench MISSIONS COUNT`.
Release performance observations, including an external zero-allocation proof:

```sh
cargo build --locked --release --example tick_owner --manifest-path src/Allegiance.Server.Rust/Cargo.toml
dotnet build tools/rs-igc-oracle/rs-igc-oracle.csproj -c Release -p:NuGetAudit=false
python3 tools/rs-igc-oracle/tick_owner_bench.py --output .scratch/rs-h24/performance.json
```

`CARGO_HOME` is the workspace's `.scratch/cargo-home`. Rust times `Owner.step`;
C# times the production `Server.TickSim`. Boots, JSON, reflection and profiling
are outside the timing/allocation region. The Rust owner leaves all simulation
and packet work for later sessions; C# still runs its existing empty rule and
broadcast methods. These are scope-labeled overhead observations, not a full
server speedup or qualification result. The unchanged Linux/glibc preload meter
uses its historical H23 begin/end markers to bracket only H24's measured steps.
Rust `forbid(unsafe_code)` remains enabled. Connected-player reseating and the
full multi-peer ingress scheduler remain H26+; H24 rotation requires no connected
players. Internal generation saturation retires the slot permanently.
