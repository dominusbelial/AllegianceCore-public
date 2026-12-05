# ALJ1 framing smoke

From `src/Allegiance.Server.Rust/`:

```sh
cargo run --locked -p rs-journal -- journal-dump <tape.alj>
```

The reader borrows the header and payload slices without copying. Only the
CLI's initial file read and count map allocate. It accepts format versions 1
and 2, preserves flags, skips opaque unknown kinds and honors Stop (0x00ff).
Truncated headers, lengths, kinds or payloads return an error; a trailing
partial record is rejected. A file cut exactly between records is valid
framing, because ALJ1 has no mandatory EOF record. Payload contents are out of
scope except the eight-byte Stop marker. Exit codes: 0 success, 2 usage,
3 file/format error. The CLI prints only complete counts after validation.

Run the independent live oracle check from the repository root after building
the Rust release and C# journal tool:

```sh
python3 tools/rs-journal/check-smoke.py
```

To regenerate the public fixture, first run the C# `record` command documented
in `tests/Allegiance.Server.Rust.Tests/fixtures/README.md`, then run
`python3 tools/rs-journal/public-fixture.py <original.alj> <public.alj>`.
Only the synthetic PeerJoin source strings are replaced, with documentation
addresses; the oracle tool and its admission/selection records stay unchanged.
