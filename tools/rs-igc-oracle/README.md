# RS-H18 IGC tables I oracle and benchmark

The C# oracle SHA is `85ec8623`. Production C# readers are unchanged. This tool
references only Core and calls its real decoders; it adds no server seam.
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
