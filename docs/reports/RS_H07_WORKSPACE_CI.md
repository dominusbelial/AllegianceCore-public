# RS-H07 — Cargo workspace and CI

Status: **complete**. All required implementation and verification gates passed.
Base and unchanged HEAD: `9d73c09eb1d2dcc5a22fdaf8e0feb31c2ebd6f25`.
Session start: **2026-12-05T08:58:21-05:00**, captured with `date --iso-8601=seconds`.
Session end: **2026-12-05T09:16:35-05:00**, captured with `date --iso-8601=seconds` (under 18 minutes; four-hour cap).

No commits, pushes or stash operations. No C# server/Core/client source or
protected oracle/journal/tape path was edited. No game, wire, transport or sim
rule was ported, so no new native parity row is applicable. Docker, Compose,
backend selection and deployment remain RS-H80 work.

## Brief items

| Item | Status | Evidence |
| --- | --- | --- |
| 1. Workspace | done | Edition 2024 workspace; pinned 1.95.0 + components/target; release profile; safe crate roots; ten empty documented architecture modules. |
| 2. Tests location | done | `tests/Allegiance.Server.Rust.Tests/`: explicit `journal_framing` and `journal_cli` Cargo targets; five tests pass in each of three fresh processes. |
| 3. Dependency and license policy | done | Zero external crates. `deny.toml`, `DEPENDENCIES.md`, Cargo.lock; cargo-deny 0.19.0 passes advisories/bans/licenses/sources. |
| 4. Journal CLI smoke | done | `tools/rs-journal/`: borrowed header/payload slices, checked framing, unknown kinds, Stop handling and errors as values. C# synthetic fixture and live dump comparison: 47 records. |
| 5. Build integration | done | SDK project registered in the solution; explicit CargoBuild/CargoTest pass; ordinary solution builds pass with and without Cargo, 0 warnings/errors. |
| 6. Rust CI | done | Separate `.github/workflows/rust.yml`, pinned toolchain from file, locked checks/build/test/smoke/deny; actionlint 1.7.7 passes. Existing workflows unchanged. |
| 7. Receipts and reproducibility | done | Compiler, Cargo, host features, sizes and SHA-256 in receipts.json. Independent clean-index clone snapshots reproduce at a canonical path; qualifications below. |
| 8. Glossary and ledger | done | Glossary link check passes; four owner RS-H07 draft rows. Unchanged classifier run against the WIP index snapshot without creating a commit. |

## Item clock receipts

Captured from `date --iso-8601=seconds` at recorded item checkpoints; tasks overlap.
These markers measure the recorded intervals, not exclusive CPU time.

| Item | Start | End | Later verification checkpoint |
| --- | --- | --- | --- |
| 1 | 2026-12-05T09:00:18-05:00 | 2026-12-05T09:00:35-05:00 | — |
| 2 | 2026-12-05T09:00:18-05:00 | 2026-12-05T09:03:48-05:00 | — |
| 3 | 2026-12-05T09:00:18-05:00 | 2026-12-05T09:05:37-05:00 | — |
| 4 | 2026-12-05T09:00:18-05:00 | 2026-12-05T09:05:37-05:00 | — |
| 5 | 2026-12-05T09:00:35-05:00 | 2026-12-05T09:07:38-05:00 | 2026-12-05T09:10:44-05:00 |
| 6 | 2026-12-05T09:03:48-05:00 | 2026-12-05T09:05:37-05:00 | — |
| 7 | 2026-12-05T09:05:37-05:00 | 2026-12-05T09:09:54-05:00 | — |
| 8 | 2026-12-05T09:05:37-05:00 | 2026-12-05T09:08:13-05:00 | 2026-12-05T09:10:44-05:00 |

## Implementation and fixture

The workspace manifest is `src/Allegiance.Server.Rust/Cargo.toml`. Its two default
members are the server scaffold and the local `tools/rs-journal` crate. Ordinary
`cargo test --locked` therefore executes both registered integration targets.
The library exposes empty `wire`, `transport`, `sim`, `broadcast`, `collision`,
`visibility`, `world`, `tick`, `config` and `data` boundaries. All crate roots and
integration targets forbid unsafe code. Release uses opt-level 3, thin LTO, one
codegen unit, no incremental compilation, unwind panics, line tables and packed
separate `.dwp` symbols. The executable is `allegiance-server`; installation under
the C# apphost name belongs to RS-H80.

The diagnostic reader follows the port-only ALJ1 contract in
`tools/rs-oracle/journal/README.md` and C# `journal-replay/Replay.cs:65-96,195-201`.
It accepts v1/v2, preserves flags and borrows the oracle SHA/config digest/payloads.
No payload codec or simulation logic was introduced. Unknown record kinds remain
opaque; Stop ends iteration. Every truncated header/record boundary returns a
format error with an offset; EOF exactly between records remains valid because
ALJ1 has no required final record. The tests exercise every byte truncation,
hostile lengths, bad magic/version/digest, unknown kinds, Stop and CLI exit codes.

Fixture generation (from repository root):

```sh
dotnet run --project tools/rs-oracle/journal-replay.csproj -- record .scratch/rs-h07/synthetic-original.alj
python3 tools/rs-journal/public-fixture.py .scratch/rs-h07/synthetic-original.alj tests/Allegiance.Server.Rust.Tests/fixtures/synthetic.alj
```

The unchanged generator uses synthetic private source addresses. The public fixture
replaces only PeerJoin source strings with reserved documentation addresses and
updates their lengths. The sanitized tape passes the unchanged C# replay:
9 segments, 20 arrivals, 20 selected checks, 26 carry checks, 14 charge checks,
0 refusals and 3 empty drains. No private address or private corpus byte is shipped.

The sanitized file is **2,660 bytes**, with SHA-256
`30213d7287b9b0f6fcee76db34f9a43fbc986e56fd070855f568e3af7a7034fb`.
Its adjacent README, SHA256SUMS, counts.txt and oracle-dump.json record provenance.
C# dump reports 20 arrivals and 9 segments. With the generator's three joins and
three leaves this independently gives 14 packets; each segment supplies one
TickBegin, Drain and TickEnd. Rust reports respectively 3/3/14/9/9/9, totaling 47.
`check-smoke.py` checks these per-kind counts against a fresh C# dump and the frozen
receipt, including format, flags and total. The fixed-fixture derivation is explicit;
this is not a general payload/replay differential harness.

## Verification

Commands below use the workspace directory for Cargo and the repository root for .NET.

| Check | Result |
| --- | --- |
| `cargo fmt --check` | Pass |
| `cargo clippy --all-targets --locked -- -D warnings` | Pass, zero warnings |
| `cargo test --locked`, three fresh invocations | Pass each: 5 integration tests, 0 failures/skips |
| `cargo build --release --locked` | Pass, both default members |
| `python3 tools/rs-journal/check-smoke.py` | Pass, 47 records against fresh unchanged C# dump |
| `cargo deny --locked check` (0.19.0) | advisories/bans/licenses/sources all OK |
| `dotnet build AllegianceCore.slnx`, with Cargo | Pass, 0 warnings/errors |
| Same build, all PATH directories containing Cargo removed | Pass, 0 warnings/errors; `command -v cargo` absent |
| SDK project `-t:CargoBuild` and `-t:CargoTest` | Pass, 0 warnings/errors |
| `tools/build-tools.sh` | Pass: all 165 tool projects built; process exit 0, zero warnings/errors |
| RS-H02/RS-H03 Core test filter, once | Pass: 23 tests, 0 failures/skips, 179 ms test duration |
| actionlint 1.7.7 on Rust workflow | Pass |
| `python3 tools/check-glossary-links.py` | Pass, 1,375 distinct paths |
| Fixture + implementation checksum manifests | Pass |
| Whitespace and public hygiene | Pass: 40 candidate files; no secrets, personal emails, absolute home paths, private addresses or trailing whitespace |

The Core test filter was
`FullyQualifiedName~RSH02|FullyQualifiedName~RSH03`, with `--no-build --no-restore`.
The shared `/tmp/allegiance-test-tiers.lock` was acquired before the test process.
The brief explicitly waives the full .NET Fast suite for this source-free change;
no training or HUD behavior changed.

Measured ordinary managed builds (wall clock from Bash `time`):

| Build | Seconds | Warnings/errors |
| --- | ---: | --- |
| Baseline before SDK registration, cold local build | 163.379 | 0/0 |
| Baseline warmed | 9.008 | 0/0 |
| Registered SDK project, Cargo available | 5.528 | 0/0 |
| Registered SDK project, Cargo absent from PATH | 7.506 | 0/0 |

No slowdown was observed. These shared-host timings are not a controlled microbenchmark.
The ordinary Build target starts no Cargo process and does no Rust download or compile;
it emits a clear skip message, also on hosts without Cargo.

## Host and dependency receipts

Rust was already installed. Commands added `$HOME/.cargo/bin` to PATH, kept
`RUSTUP_HOME=$HOME/.rustup` read-only and used
`CARGO_HOME=$PWD/.scratch/cargo-home`. Registry downloads and the cargo-deny
installation stayed inside the worktree. Initial .NET restore failed on read-only
shared NuGet cache/audit paths. Copying the existing package cache into
`.scratch/nuget-packages` and setting `NUGET_PACKAGES` and
`NUGET_HTTP_CACHE_PATH` to worktree scratch directories fixed it. Missing packages
were restored there. NuGet audit was **not disabled**. All build output stayed local;
no shared client-lane output directory was used.

```
rustc 1.95.0 (59807616e 2026-04-14)
binary: rustc
commit-hash: 59807616e1fa2540724bfbac14d7976d7e4a3860
commit-date: 2026-04-14
host: x86_64-unknown-linux-gnu
release: 1.95.0
LLVM version: 22.1.2
cargo 1.95.0 (f2d3ce0bd 2026-03-21)
cargo-deny 0.19.0
```

Host: x86_64, AMD Ryzen 9 9955HX, 32 exposed logical CPUs. Linker/sysroot receipts:
GCC 14.2.0 (Debian 14.2.0-19), GNU ld 2.44, glibc 2.41 (Debian 2.41-12+deb13u4).
The local .NET SDK is 10.0.404; CI retains the repository's 10.0.403 pin.
Portable rustc target cfg enables fxsr/sse/sse2 only. Host-native cfg additionally
exposes AVX2, BMI1/2, FMA, AVX-512 and other flags, fully listed in
[receipts.json](RS_H07_WORKSPACE_CI_assets/receipts.json). No native CPU flag was
used in the release. This does not certify a deployment's x86-64-v3 or FP behavior.

There are no registry dependencies in Cargo.lock. The policy documents explicit
feature review, unsafe/build-script review, permitted licenses, locked sources,
notices and SBOM requirements before external crates ship. CI retains Cargo's
locked package inventory; the source/fixture checksum manifest is
[SHA256SUMS](RS_H07_WORKSPACE_CI_assets/SHA256SUMS). Cargo-deny's unused license
allowances are intentionally allowed because the required policy includes licenses
not present in the current MIT-only local graph. No advisory/source ban is suppressed.

Working-tree release binaries (unstripped, separate `.dwp` companions):

| Binary | Bytes | SHA-256 |
| --- | ---: | --- |
| allegiance-server | 831,096 | `6058b37adc7cf274d73785f497f10485e2ef84ab2f6ff8dd654f3c7f05c64ab8` |
| rs-journal | 890,936 | `88de17bfd569c87f03650876bda28102ccd34781c76f589240b2a3aaf0fb7920` |

## Reproducibility

Two independent shared local clones started at the clean base HEAD. The authorized
WIP overlay was staged in the first clone and exported as immutable tree
`ca760cfcfc8a8951cb5be9438597734166426e4c`; the second clone checked out that exact
index tree with `git read-tree --reset -u`. Both passed `git diff-files --quiet` and
produced the same `git write-tree` identity before building. No WIP commit object or
WIP branch was created. HEAD remains the base, with the WIP staged: this is a **clean
index/source snapshot**, not a clean committed WIP HEAD. It is the snapshot substitute
used to honor the no-commits lane. Subsequent report/ledger/SDK-description/ignore
edits do not change the Rust release inputs captured by that tree.

Each clone built `cargo build --release --locked` with its own empty target output.
Initial builds at distinct paths differ:

| Binary | Clone A SHA-256 | Clone B SHA-256 |
| --- | --- | --- |
| allegiance-server | `2011f1c325168ef147b36ea25e83e033d31fe96b0bdb271a6beb09ac2906e253` | `fadd3408f7ec209256160020e01cdb192dcc9fd3ba6b6a35fa631e59b8c98d75` |
| rs-journal | `0f2ba1efb4e62169ce1a7a3935d0ef21146d95ee1a20a6213872b487c94201e7` | `701dfebf83ee0dd90cc3c5468682a7c987236b9bc1e9a001bec7fbc62dc9e053` |

`strings`/`readelf` show absolute DWARF object paths and different ELF build IDs.
Path remapping alone made the server match but left Cargo's external workspace
member metadata different for the CLI. The proven fix is a canonical source **and
output** path, as in a pinned build container. Both independent clones were moved,
one at a time, to the same scratch canonical directory; `cargo clean` removed prior
output before each locked release build. The unchanged profile then reproduced
both binaries byte for byte:

| Binary | Clone A bytes | Clone B bytes | Both SHA-256 |
| --- | ---: | ---: | --- |
| allegiance-server | 831,320 | 831,320 | `d1457c6fb73a6a56817d9ffa943b63b66bb19d8c4fe880a95441330004505e71` |
| rs-journal | 891,216 | 891,216 | `5bce4008d347bd24a170bb9bc128f79d0fc84c645c75140e9425767fc4a69c07` |

These receipts cover the same local compiler/linker/sysroot. They do not claim
arbitrary-path or cross-host binary identity. RS-H80 must pin image/linker/sysroot
and canonical build paths before shipping; no Dockerfile is introduced here.

## Ledger and scope audit

The frozen classifier only accepts commit ranges. A direct
`classify_changes.py --from 9d73c09e --to HEAD --audit-clean` produces zero rows,
because this lane leaves HEAD unchanged. For the requested WIP classification,
a local scratch Git adapter mapped `rev-list base..WIP` to one synthetic revision
label, `diff-tree --name-status WIP` to `git diff --cached --name-status base`, and
its hunk queries to `git diff --cached -U0 base`. It created no commit and changed
neither the classifier nor its manifests. The unchanged classifier then ran:

```sh
python3 tools/rs-oracle/classify_changes.py   --repo .scratch/rs-h07/repro-a --from 9d73c09e --to WIP --audit-clean   --out .scratch/rs-h07/ledger-draft.csv
```

It found **37 changed paths outside the frozen watched set and no watched change**
in that snapshot. A final audit also confirms all 40 implementation paths remain
outside the watched set. The audit draft was assigned owner RS-H07, and three explicit
operations rows document workspace/build integration, diagnostic CLI/tests, and
CI/dependency policy. All four ledger rows remain outstanding for reviewer
classification/verification; `commit=WIP` and implemented SHA are intentionally
unresolved. The eventual integrating commit must replace that placeholder; this
lane must not create it. No C# behavior drift is claimed or silently acknowledged.

Only the solution registration, glossary and ledger are modified existing files.
All Rust, CI, policy, fixture and receipt files are new. Report/receipt evidence is less than 25 KB; fixture/provenance adds only a few KB,
well below the 2 MB cap. The provided `RS-H07_BRIEF.md` is left untouched and excluded from the
implementation snapshot and public hygiene candidate set.
