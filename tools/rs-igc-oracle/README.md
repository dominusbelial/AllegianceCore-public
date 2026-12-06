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
