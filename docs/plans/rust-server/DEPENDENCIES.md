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
