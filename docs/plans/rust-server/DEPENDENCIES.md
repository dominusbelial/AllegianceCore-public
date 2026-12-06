# Rust dependency policy (RS-H07)

The workspace at `src/Allegiance.Server.Rust/` starts with **zero external
dependencies**. `rs-journal` is a local workspace tool, not a registry crate.
Rust is pinned by `rust-toolchain.toml`; `Cargo.lock` belongs in review and in
the eventual integration commit, even though this lane creates no commits.

Before adding a crate, propose its purpose and the std/existing-crate alternatives
in the change description. Review maintenance, full transitive closure, default
features, build scripts, unsafe code, advisories and licenses. Prefer one serde
stack, one IO/runtime stack and maintained TLS/signature/WS implementations per
the plan §6. Disable default features when possible and explicitly enumerate
the required features. Review `cargo tree --locked -e features` and the lock diff;
never use wildcard versions or unreviewed Git/path dependencies outside this
workspace. Registry sources are crates.io only.

`deny.toml` permits MIT, Apache-2.0, BSD-2-Clause, BSD-3-Clause, ISC, Unicode-3.0
and Zlib. Other terms require a separate reviewed policy change. Duplicate
versions, yanked crates, unknown sources and RustSec advisories are checked.
Any temporary exception needs an owner, reason, expiry and follow-up ledger row;
do not silence a check to obtain a green build.

From the workspace directory, CI installs and runs:

```sh
cargo install cargo-deny --version 0.19.0 --locked
cargo deny --locked check
```

The tool's own installation graph is separate from the server lockfile. Retain
an SBOM and license notices for each distributable: until registry dependencies
are added, the workspace `cargo metadata --locked --format-version 1` inventory
plus `Cargo.lock` and the repository MIT `LICENSE` describe the complete package
closure. Before the first external dependency ships, add a pinned CycloneDX or
SPDX generator to CI, archive its output and all transitive license notices, and
verify the SBOM against the locked feature graph. Dependency or toolchain
upgrades require an explicit RS ledger entry and the full Rust gate.

Release flags are portable: do not set `target-cpu=native` or globally enable FMA.
The profile uses thin LTO, one codegen unit, no incremental compilation, unwind
panics and packed line-table debug symbols. Docker image/linker/sysroot pinning
and the selectable backend are RS-H80; this scaffold changes no deployment.

## RS-H17 JSON dependency review

Purpose: parse and emit the operator config contract, including real JSON string,
number and nesting rules. A handwritten parser would duplicate a large security
boundary; std has no JSON parser. Use the planned single serde stack.
Direct dependency: `serde_json =1.0.154`, **default features disabled**, feature
`std` only. No derive, preserve_order, raw_value, arbitrary_precision, unbounded_depth
or float_roundtrip feature is enabled. Source-order case folding is a small
schema-driven pre-pass; comments/trailing commas are stripped outside strings.
The normal JSON parser still validates the result. Server code forbids unsafe.

Reviewed compiled registry closure (`cargo tree --locked -e features`):

| Crate | Version | Selected license | Features / review |
| --- | --- | --- | --- |
| serde_json | 1.0.154 | MIT OR Apache-2.0 | std; parser/writer, four source files use unsafe internally for validated byte/string buffer operations. build.rs probes compiler capabilities and emits cfg; no network or native compilation. |
| serde_core | 1.0.229 | MIT OR Apache-2.0 | std; two source files use unsafe for representation/array internals. build.rs emits compatibility cfg and generated private module; no native compilation/network. |
| itoa | 1.0.19 | MIT OR Apache-2.0 | upstream default (empty); integer buffer formatter uses unsafe for proven initialized slices. No build script. |
| memchr | 2.8.3 | MIT | std + alloc; reviewed mature byte search, runtime SIMD dispatch and scalar fallback contain unsafe. No build script or globally enabled CPU flags. |
| zmij | 1.0.23 | MIT | upstream default (empty); float formatter's table/buffer internals contain unsafe. build.rs probes compiler support and cfg only. |

The lockfile additionally records target-inactive serde 1.0.229, serde_derive
1.0.229, proc-macro2 1.0.107, quote 1.0.47, syn 3.0.10 and unicode-ident
1.0.27 (serde_core's `cfg(any())` dependency). These are **not compiled** for the
pinned x86-64 target; Cargo's unfiltered metadata includes them. MIT/Apache-2.0
terms cover those except unicode-ident's `(MIT OR Apache-2.0) AND Unicode-3.0`.
No registry advisory/license/source exception was added. `cargo deny --locked
check` passes with the existing allowlist. The exact five-crate compiled graph
is the target-filtered metadata graph, not a count of all lockfile entries.

The pinned in-repo generator `tools/rs-oracle/config/sbom.py` (version 1) emits
SPDX-2.3, verifies each active package's source/version/checksum against Cargo.lock,
records the selected feature graph for x86_64-unknown-linux-gnu and copies its
license notices. CI runs it and archives the JSON, feature graph and notices.
The generator itself needs only Python's standard library (no installer or
mutable remote generator version). Re-run it for each distributable. Cargo.lock
pins the registry archive hashes; Cargo verifies the downloaded sources. These
are configuration-only dependencies; no async runtime or networking stack is added.

## RS-H19 ordered JSON visitor review

Research-plan JSON uses an ordered visitor so an invalid first occurrence of a
property cannot be hidden by a later duplicate. The existing `serde_json::Value`
map alone loses that information. Directly name **serde_core =1.0.229**, defaults
disabled, `std` only, to implement its Deserialize/Visitor traits. This is the
same compiled crate/version/features/checksum already reviewed above. No new
registry package, feature, build script, unsafe source or license enters the
compiled closure from this direct serde addition; no serde derive feature is enabled. The server retains
`forbid(unsafe_code)`. `cargo tree` and the existing SPDX generator verify this
unchanged registry closure. A separate handwritten JSON tokenizer or second JSON
stack would duplicate the existing parser's string/number validation.

## RS-H19 invariant catalog collation review

The measured C# `.Order()` / `OrderBy(Name)` contract is invariant-culture
collation on this lane, including case, accents and punctuation. Ordinal Rust
sorting fails the independent `B.json` / `a.json` fixture. std and serde have no
Unicode collation; an ASCII fold would silently choose different plans, and a
handwritten Unicode ordering table would duplicate ICU. Use the Unicode
Consortium's pure-Rust **icu_collator =2.4.1**, defaults disabled,
`compiled_data` only. Only cold catalog sorting uses it; no tick path does.
The production core/table loaders have no collation dependency in their loops.

The exact locked closure, selected features, source review, license notices and
advisory disposition are recorded in the RS-H19 report and its SPDX receipt.
No native ICU linkage, filesystem locale data, network lookup or runtime locale
configuration is introduced. Data and algorithms are pinned with the crate
archives; root/invariant collation is explicit, avoiding the machine's locale.

The H19 serde_json feature addition enables **raw_value** on the shared
`serde_json` dependency entry (folded in at merge review, replacing an always-true
target-dependency workaround), retaining numeric tokens
until their typed property is parsed. The C# oracle accepts `1e400` as a double
infinity and rejects it later as an invalid wait; coercing to `Value` first
would refuse during JSON parsing. Integral fields also reject lexical `1.0`.
Rust's standard typed numeric parse preserves exact double rounding and signed
zero. No arbitrary_precision, float_roundtrip or second number parser is used.
This feature adds no crate or unsafe source; the same reviewed serde_json raw
value implementation validates syntax and captures tokens.

The expanded target-filtered metadata inventory contains 43 locked packages
(41 registry packages plus the two workspace packages). ICU4X 2.4.x and its
support crates use Unicode-3.0; remaining packages select MIT/Apache-2.0, with
unicode-ident additionally Unicode-3.0 and synstructure MIT. No allowlist or
advisory exception changed. ICU data build scripts only select baked/custom
build data from a build-time environment probe; default pinned baked data was
used. The proc-macro2/quote/serde/zmij scripts only perform compiler probes and
emit compatibility cfg. They do not download or compile native code.
ICU derives use displaydoc/syn/quote and yoke/zerovec derives; serde's derive
feature is not enabled by the server. Source review includes generated unsafe
representational code in ICU's validated zero-copy containers, Unicode scalar
construction, stable-deref and smallvec buffer internals. Server code remains
safe Rust. `cargo deny 0.19.0 --locked check` reports advisories, bans, licenses
and sources OK; the existing SPDX generator verifies package checksums/features
and retains every registry license notice. Exact per-package features, build
scripts and unsafe source-file inventory accompany the H19 report.


## RS-H22 explicit-seed compatibility source

`src/Allegiance.Server.Rust/src/data/net_random.rs` is a safe Rust translation
of .NET's explicit-seed subtractive generator, not a registry dependency or a
runtime link to CoreCLR. Source: `dotnet/runtime` tag `v10.0.0`,
`System/Random.CompatImpl.cs:17-51,256-400`. Its MIT notice is retained in
`src/Allegiance.Server.Rust/THIRD_PARTY_NOTICES.md`. No crate, feature,
Cargo.lock entry, build script, unsafe adapter or allocator policy changes.
H21 civilization resolution and H22 topology generation share this one type.
