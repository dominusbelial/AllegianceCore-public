# Synthetic ALJ1 fixture (RS-H07)

Generated from base `9d73c09eb1d2dcc5a22fdaf8e0feb31c2ebd6f25` by the unchanged
C# RS-H02 recorder, then sanitized for public repository hygiene:

```sh
dotnet run --project tools/rs-oracle/journal-replay.csproj -- record .scratch/rs-h07/synthetic-original.alj
python3 tools/rs-journal/public-fixture.py .scratch/rs-h07/synthetic-original.alj tests/Allegiance.Server.Rust.Tests/fixtures/synthetic.alj
dotnet run --no-build --project tools/rs-oracle/journal-replay.csproj -- dump tests/Allegiance.Server.Rust.Tests/fixtures/synthetic.alj --json
dotnet run --no-build --project tools/rs-oracle/journal-replay.csproj -- verify tests/Allegiance.Server.Rust.Tests/fixtures/synthetic.alj
```

Only PeerJoin source strings change, to reserved documentation IPv4/IPv6
addresses. Length fields are recomputed. No source on another lane is edited.
The sanitized file passes C# replay. It contains no account, credential,
artwork, private IP or private corpus input. The oracle header identifies the
C# build; regeneration on a different commit can change that header and hash.

`SHA256SUMS` is the SHA-256 receipt (run `sha256sum -c SHA256SUMS` here).
`oracle-dump.json` is the unchanged C# `dump --json` output. The generator's
three peers create three joins and three leaves; dump's 20 arrivals therefore
mean 14 packets. Its nine segments each contain one TickBegin, Drain and
TickEnd: 3 + 3 + 14 + 9 + 9 + 9 = 47 records. These independently derived
per-kind counts are stored in `counts.txt`. A fresh C# dump is compared to the
release Rust CLI by `tools/rs-journal/check-smoke.py` in CI.
