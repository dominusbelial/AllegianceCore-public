# Rust server integration targets

Cargo registers `journal_framing.rs` from
`src/Allegiance.Server.Rust/Cargo.toml`. Later port sessions add integration
targets here, keeping their fixtures beside the tests and outside production
modules. Run `cargo test --locked` from the workspace directory.

`fixtures/README.md` records the C# fixture generator, public-address
sanitization, SHA-256 and the independently captured oracle dump. Rust tests
check the per-kind counts and CLI failures. `tools/rs-journal/check-smoke.py`
also compares the CLI against a fresh C# `journal-replay dump --json` in CI.
This is framing coverage only; it makes no replay/gameplay parity claim.

RS-H18 registers `igc_tables.rs`: exact committed C# row bytes for plain and
encrypted cores, independent C# pattern/refusal cases, zero-copy framing,
signed dense-index lookup, typed masks and float-bit sensitivity. The companion
`test_igc_oracle.py` runs through `tools/rs-igc-oracle/check.py`, regenerates public
goldens and compares mounted private table manifests. Missing private inputs
produce an explicit unittest skip. See `tools/rs-igc-oracle/README.md` for the
offline canonical dump and load/allocation benchmark recipes.
