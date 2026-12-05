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
