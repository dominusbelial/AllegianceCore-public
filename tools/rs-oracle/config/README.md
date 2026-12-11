# RS-H17 resolved-config contract v1

The C# server remains the behavior oracle and runnable fallback. Rust parses and
resolves config here; ordinary configured games remain refused by the process bootstrap.

Build the JIT-only oracle with `dotnet build tools/rs-oracle/config-dump/config-dump.csproj`
(or `tools/build-tools.sh`, which discovers the sibling wrapper project).
`Program.csharp` is explicitly compiled by that project: its extension prevents
the existing parent journal-replay project's recursive `*.cs` glob from compiling
a second entry point. Its Directory.Build.props also moves generated sources
to worktree scratch so those cannot enter the parent glob. No journal/tape/state
source is changed.

Run `dotnet tools/rs-oracle/config-dump/bin/Debug/net10.0/config-dump.dll request.json`.
A request is `{ "workingDirectory": "fixture", "args": ["--config", "server.json"],
"env": {}, "cpus": 8 }`. Each request runs in its own process, clears inherited
ALLEGIANCE variables, installs its explicit map, and runs the **real** loader,
shared entry-point argument grammar, boot validation and resolver methods. It
never opens artwork, maps, keys, sockets, log/capture/journal files or update feeds.
The CPU seam bypasses per-machine calibration so dumps do not depend on the runner.
ExternalPaths uses an explicit base-directory context; fixture solution markers
stop ancestor `local.env` discovery. In normal production these seams stay null.
Asset-dependent identity key import and map/core validation belong to H18–H23;
they are not simulated by the dumper. Calibration remains refused for Rust startup.

Successful stdout is one UTF-8 line plus LF, sorted ordinally at every object:
`{"schemaVersion":1,"settings":{"port":{"layer":"default","value":6073},...}}`.
Unprefixed paths are the resolved DTO snapshot (after goal env, CLI, boot DTO
setters and research-mode normalization). `effective.*` paths record host-derived
and nullable-fallback boot values, with the layer of the winning input.
`environment.*` inventories all 49 frozen env rows, preserving absent vs empty.
Arrays use `[index]`; empty collections and null sections are retained. A missing
member of `{}` retains the initializer's default layer. Derived defaults remain
`default` unless the setting or its nullable section was explicitly supplied.
Numbers have no integral decimal suffix; exponent spelling is normalized.
Secret/password/bearer moderator entries, enrollment files and PEM values are
always `<redacted>`, including absent/null secrets, before serialization.
The manifest's sensitivity list is checked against the redaction policy.
Invalid requests emit sorted `{"error":...,"exitCode":1|2}` and that process exit.
No wrapper invents successful results for C# failures.

`schema.v1.json` is exported by reflection from real config DTO constructors and
writable JSON properties; it is not handwritten defaults. Host-dependent ArtPath
is resolved from the request context separately. Reflection is confined to this
JIT tool; the production source-generated loader is retained. Rust overlays typed
file values onto these initializers, ports CLI and boot precedence explicitly,
and calls its own validation. Non-ASCII public WebSocket endpoint hosts are
refused by setting name pending the transport owner's exact IDNA port. The contract is independently regenerated from C#
on CI: changing a C# initializer breaks drift checks, rather than silently
updating Rust expectations. The parser's two linear comment/trailing-comma passes
preserve quoted markers and escapes; schema member folding preserves last-write
order across case variants. Dictionaries in this DTO graph have numeric keys.

`manifest.v1.json` has one stable `owner_class.name` ID for each ledger row.
`build_manifest.py` regenerates it from `config.csv`; the checker and Rust test
derive the count from that ledger and require unique, complete manifest IDs.
Before any .NET execution, `check.py` compares all writable reflected schema
properties with ledger properties in both directions. It shares the builder's
nested path mapping (`games[]`, `showcase`, etc.), rejects duplicate properties
and unknown schema types, and repeats the comparison against the live C# schema.
A missing `quickPlayBalance` row therefore fails even if goldens are refreshed.

`bindings.json` records environment-to-effective-path resolution. The sibling
`supported.json` records reviewed runtime-supported setting IDs and Rust consumer
citations. It includes the seven CLI aliases formerly special-cased in bootstrap
and `ServerConfig.QuickPlayBalance`. Add entries only after opening the consumer;
unknown IDs and empty citations fail generation. Program's shared CLI grammar
remains supported; three client/reference locator env rows remain inert. All
other settings remain `refused-at-startup`. Bootstrap uses the generated status
through `ResolvedConfig.refused_settings()`, with no second supported-ID list.
Resolution coverage is separate from runtime support. Refusal checks use raw
values (including nested arrays) and effective defaults. Nonempty strings such
as a password equal to `off` still count as values; only explicit manifest
`switch` activations interpret false-like env tokens. Process-specific refusal
gates (including ordinary Games) still apply independently of manifest status.
`--print-config` resolves and exits without
activating runtime consumers; it is the deployment comparison interface.

From the repo root:

```sh
python3 tools/rs-oracle/config/check.py           # build and fail on drift
python3 tools/rs-oracle/config/check.py --write   # intentional oracle refresh
python3 tools/rs-oracle/config/fixtures.py        # intentional input matrix refresh
TMPDIR=/tmp cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --test config_compat
python3 tools/rs-oracle/config/classify_wip.py --from 074ce44c --to WIP
```

`check.py` leases `/tmp/allegiance-test-tiers.lock` for each .NET execution.
It checks schema/ledger coverage, manifest, all C# outcomes and SHA256SUMS
(including the supported-setting data). It does not
modify files without `--write`. Public Compose placeholders and the Linux example's home-directory artwork
placeholder are replaced only as recorded in cases.json; other input copies are literal. The input builder also
extracts Compose's server env defaults. Rust's fixture test compares exact dump
bytes/exit status, reports differing setting names, and exercises a deliberately
altered default in a fixture copy. Binary tests cover redaction and startup refusal;
a manifest test individually activates every refused row, including nested arrays.
The WIP adapter passes read-only worktree queries to the unchanged classifier;
it neither stages nor commits. Ledger rows remain pending independent review.
