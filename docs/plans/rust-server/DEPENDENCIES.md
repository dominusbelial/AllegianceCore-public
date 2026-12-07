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

## RS-H33b crypto dependency review (promotion blocker)

RS-H33 hand-wrote SHA-256, HMAC, P-256 field/point arithmetic, ECDSA
verification, PEM/SPKI parsing and base64 because its brief wrongly forbade
dependencies. Domingo (2026-12-07) made replacing them with reviewed crates a
promotion blocker. This section adds the first cryptographic dependencies and
bumps one existing pinned version; the full review, run evidence and findings
are in `docs/reports/RS_H33B_CRYPTO_CRATES.md`.

Direct dependencies added to `src/Allegiance.Server.Rust/Cargo.toml`
(crates.io only, exact versions, defaults disabled, features enumerated):

| Crate | Version | Features | Purpose / alternatives |
| --- | --- | --- | --- |
| p256 | =0.14.0 | `ecdsa`, `std`, `precomputed-tables` (defaults off) | ECDSA P-256 verification (`verify_prehash`, fixed-field `r‖s` with the `r`,`s` ∈ `[1, n-1]` decode), SEC1 point decoding (compressed/uncompressed, on-curve check) and the tests'/example's deterministic RFC 6979 signing. Alternatives: `ring`/`openssl` (native C/asm linkage — the workspace stays pure Rust; `ring` also wants DER signatures, not the JWT fixed-field form); the std-only hand-written code this replaces (the blocker). `std` is required by `precomputed-tables` (primeorder's basepoint table refuses no-std builds) and brings `getrandom`, which the signing API uses; the server never calls a random generator. `precomputed-tables` is the static basepoint-table data feature — it made verification *faster* than the hand-written double-and-add (report item 5). |
| sha2 | =0.11.3 | none (defaults off) | SHA-256 of the ASCII `header.payload` signing input (`JoinTokens.cs:160-162`). Alternative: `ring`/`openssl` (native); hand-written (removed). The `ecdsa` path of `p256` unifies `alloc`+`oid` onto this entry (the selected feature set is recorded in the SBOM feature graph). |
| pem | =4.0.0 | `std` (defaults off; `std` is the only meaningful feature set) | PEM block framing (`-----BEGIN PUBLIC KEY-----`) before the DER walk. Alternative: the hand-written marker search this replaces; `p256`'s own `pem` feature (rejected: a P-256-only decode would change the acceptance rules C# has — see below). |
| der | =0.8.3 | `oid` (defaults off; already in the closure via `ecdsa`) | ASN.1 structure walk of the SPKI (SEQUENCE/AlgorithmIdentifier/BIT STRING tags) and curve-OID classification. A full `spki`/`pkcs8` decode was rejected: it refuses the P-384/P-521/secp256k1 SPKI shapes .NET's `ImportFromPem` accepts (and reports a `KeySize` for), and it cannot keep the two .NET exception classes (`ArgumentException` vs `OpenSslCryptographicException`) distinguishable, which the identity oracle pins. |
| base64 | =0.23.1 | `alloc` (defaults off) | base64/base64url codecs matching `Convert.ToBase64String` / `JoinTokens.FromBase64Url`, including the .NET tolerance for non-zero trailing bits (`with_decode_allow_trailing_bits`). The default `simd-unsafe` feature is disabled, so this entry is unsafe-free. Alternative: `base64ct` (also fine; `base64` is the BurntSushi engine the `pem` crate already uses, keeping one codec stack). |

Transitive closure (`cargo tree --locked -e features`, x86-64 target): the
compiled graph holds 77 crates, 37 of them new here: `autocfg`, `base16ct`,
`base64`, `block-buffer`, `cfg-if`, `cmov`, `const-oid`, `cpubits`,
`cpufeatures`, `crypto-bigint`, `crypto-common`, `ctutils`, `der`, `digest`,
`ecdsa`, `elliptic-curve`, `ff`, `getrandom`, `group`, `hmac`,
`hybrid-array`, `libc`, `num-traits`, `p256`, `pem`, `primefield`,
`primeorder`, `rand_core`, `rfc6979`, `sec1`, `sha2`, `signature`, `spki`,
`subtle`, `typenum`, `wnaf`, `zeroize`. The lockfile records 42 additional
package entries, 5 of which are **not compiled** for the pinned target
(`base64ct`, `once_cell`, `pkcs8`, `r-efi`, `serdect` — optional entries the
feature-independent lockfile records; `r-efi` is Windows/EFI-only for
`getrandom`). One serde stack, one codec stack (`base64` shared by `pem`
and the server), no async runtime, no TLS, no second crypto stack.

Build scripts: `getrandom` (platform probe), `num-traits` (build-dependency of
`crypto-bigint`; `autocfg` compiler probes) and `libc` (target probe). None
downloads or compiles native code; all only emit `cfg`.

Unsafe: server code keeps `#![forbid(unsafe_code)]`. Reviewed unsafe inside
the new closure: `crypto-bigint`/`primefield`/`elliptic-curve` (field and
scalar arithmetic carry/Montgomery internals), `subtle`/`zeroize`/`ctutils`/
`cmov` (constant-time helpers), `sha2` (runtime CPU dispatch and the SIMD/asm
backends selected at runtime; on the pinned target the SHA-NI or soft backend
runs), `cpufeatures` (runtime CPU detection), `getrandom`/`libc` (syscall and
FFI declarations). `base64` with `simd-unsafe` off is safe Rust.

Licences: every new crate selects MIT, Apache-2.0 or BSD-3-Clause (`subtle`) —
all inside the existing `deny.toml` allowlist; no allowlist change, no
exception.

Advisories: `cargo deny --locked check` (0.19.0, installed `--locked`) found
the two standing `serde_json` advisories (RUSTSEC-2026-0649 raw-value escape,
RUSTSEC-2026-0650 RawValue nesting-depth bypass) against the RS-H17/H19 pin
`=1.0.154`. Per the advisory fix, the pin moves to `=1.0.157` (the release
that fixes both; `serde_core` stays `=1.0.229`). This is a dependency upgrade
inside this task's allowed files: it carries an explicit ledger row
(`docs/plans/rust-server/ledger/changes.csv`, owner RS-H33b) and the full Rust
gate was re-run after it. No advisory, licence, source or duplicate-version
exception was added or silenced; `cargo deny --locked check` reports
advisories, bans, licenses and sources all OK.

SBOM: the policy's pinned in-repo generator
(`tools/rs-oracle/config/sbom.py`, rs-config-sbom-1) was re-run for this
closure: SPDX-2.3 JSON over 84 locked packages, every active package verified
against `Cargo.lock` checksums, the x86-64 feature graph recorded
(`features.json`) and every registry licence notice copied to `sbom/notices/`.
CI (`.github/workflows/rust.yml`) runs the same generator and archives the
output, so the first external (crypto) dependency ships with its SBOM and
notices.
