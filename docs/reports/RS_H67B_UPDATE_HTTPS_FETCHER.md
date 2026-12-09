# RS-H67B — Rust server port: HTTPS fetcher for signed-update staging

Task: `RS-H67B_BRIEF.md`. Base `5320fccb` (master + RS-H62 poses, RS-H68 apply, merged).
Owner: RS-H67B. Lane: hermes (worktree). Domingo 2026-12-08 decision: `ureq` 3.x + `rustls`
(`ring`) + `webpki-roots`, behind a Cargo feature, used by update staging only.

Started: **2026-12-09 08:39:40 -0500** (from `date`). Report file created 08:39:50.
Ended: **2026-12-09 09:23:12 -0500** (from `date`; ~44 min elapsed, well inside the 3 h cap).

No commits, no pushes, no `git stash` — everything is in the working tree. Parallel lanes
untouched: no edit under `src/session/flight*` / `tools/rs-flight-oracle/` (RS-H56B) or
`src/rules/loss*` / `tools/rs-loss-oracle/` (RS-H51). No C# or client change; RS-H67's
`FeedSource` trait, engine and oracle are unchanged.

## Brief items

| # | Item | Status | Start → end (-0500) | Evidence |
| --- | --- | --- | --- | --- |
| 1 | Fetcher `HttpsFeed` in `update_stage/https*`, feature `update-https` (off by default) | **done** | 08:40 → 08:54 | `src/Allegiance.Server.Rust/src/service/update_stage/https.rs` (new, 426 lines), one `#[cfg(feature = "update-https")] pub mod https;` line in `update_stage.rs`; `cargo check --lib --features update-https` clean; clippy both ways clean (below) |
| 2 | Feature-gated tests: loopback server, staging equality, 404, refused, stall, truncation, redirect chain + cap, URL refusals | **done** | 08:44 → 09:16 | `tests/Allegiance.Server.Rust.Tests/update_https.rs` (new, 726 lines, 10 tests) + `[[test]] required-features` block; `cargo test --locked --features update-https` 3× → 574 passed each, `update_https` 10/10 |
| 3 | Supply-chain review: two `cargo deny` runs, licences, `multiple-versions`, release size with/without the feature | **done** | 08:46 → 09:19 | cargo-deny 0.19.0 in a scratch `CARGO_HOME`; both runs exit 0 and print `advisories ok, bans ok, licenses ok, sources ok`; release sizes below |
| 4 | Ledger and glossary: glossary bullet, `changes.csv` rows, `PENDING`, owner `RS-H67B` | **done** | 08:58 → 09:02 | `GLOSSARY.md` bullet; `classify_changes.py --audit-clean --append` (1 audit row) + 4 task rows, all 5 rows `PENDING`/`RS-H67B`; Python `csv` validation 11 fields; `check-glossary-links.py` OK (1776 paths) |

## What changed

- `src/Allegiance.Server.Rust/src/service/update_stage/https.rs` — **new**: `HttpsFeed`
  (`FeedSource` over `ureq`/`rustls`/`webpki-roots`), the two constructors, the URL/refusal
  rules, the outcome mapping, per-document caps.
- `src/Allegiance.Server.Rust/src/service/update_stage.rs` — one feature-gated `pub mod https;`
  line (3 added lines including its comment).
- `src/Allegiance.Server.Rust/Cargo.toml` — three optional pinned dependencies and the
  `[features] update-https` entry; one `[[test]]` block (`required-features`).
- `src/Allegiance.Server.Rust/Cargo.lock` — 29 added packages (listed in item 3).
- `src/Allegiance.Server.Rust/deny.toml` — two exceptions, each commented (item 3).
- `tests/Allegiance.Server.Rust.Tests/update_https.rs` — **new** feature-gated test target.
- `GLOSSARY.md`, `docs/plans/rust-server/ledger/changes.csv`, this report.

## Item 1 — the fetcher

`https.rs` is the production `FeedSource` the RS-H67 engine calls; it answers only
`fetch_index`/`fetch_manifest`/`fetch_asset` and never decides a staging rule.

| Concern | Decision | Authority |
| --- | --- | --- |
| Name join | `base.trim_end_matches('/')` + `"/" + name.trim_start_matches('/')`; relative names are percent-encoded (spaces/non-ASCII) because `HttpClient`'s `Uri` escapes them and ureq's parser rejects them raw | `UpdateClient.cs:37`, `:41`, `:57`, `:94-96` |
| Status handling | ureq `http_status_as_error` (default) → every 4xx/5xx is the C# `EnsureSuccessStatusCode` exception → `Fetch::NotFound` for an error status, as the `Fetch` doc defines | `UpdateClient.cs:42`, `:58`, `:97` |
| Deadline | `timeout_global(60 s)` — ureq's end-to-end budget spans DNS, connect, TLS, headers, body and redirects, exactly like `HttpClient.Timeout` | `Server.Update.cs:39` |
| HTTPS only | production `new()` refuses anything not `https://`; the agent sets `https_only(true)`, which ureq re-checks on every redirect hop (`run.rs:155`) so a chain cannot downgrade. `loopback()` (tests only) accepts plain HTTP only for `127.0.0.0/8`, `localhost`, `::1` | brief rule |
| Trust roots | `rustls` `ClientConfig` with the `ring` provider and `RootCerts::WebPki` (the compile-time Mozilla bundle from the pinned `webpki-roots`) | Domingo decision |
| Redirects | followed by the same agent (same TLS trust, same deadline), cap `MAX_REDIRECTS = 5` (GitHub Release asset hop); `TooManyRedirects` → `Offline` (a `HttpRequestException` without a status) | brief rule |
| Size caps | index 1 MiB, manifest 16 MiB, asset 512 MiB; an over-cap document is returned as `ShortRead` (`bytes` truncated at the cap, `expected` the declared length) so the engine's size/truncation refusal applies | port hardening (C# has no cap) |
| Truncation | body read in 16 KiB chunks; a peer closing before `Content-Length`, or a declared length the reader never delivers, is `ShortRead { bytes, expected }` with the bytes received so far (the C# next rule is the size check on them) | `UpdateClient.cs:98-100` |
| Proxy | **none**: ureq reads no proxy environment variable on its own (`Proxy::try_from_env` is opt-in). An operator proxy would be an explicit setting when RS-H69/H80 wire the fetcher | decision stated |

Run (final tree, 09:20):

```
$ cargo check --lib --features update-https
    Finished `dev` profile [unoptimized + debuginfo] target(s) in 3.93s
$ cargo check --lib
    Finished `dev` profile [unoptimized + debuginfo] target(s) in 4.69s
```

`rustls` 0.23.48 marks `crypto::ring::default_provider` deprecated only because ring carries
no post-quantum key exchange; the brief pins ring (no cmake/C toolchain), so the call carries
`#[expect(deprecated, reason = "the session pins rustls' ring provider")]`. `#![forbid(unsafe_code)]`
is untouched in the crate and the module.

## Item 2 — tests (`update_https`, feature-gated)

The test target is `required-features = ["update-https"]`, so the default graph never builds it.
The server is a `TcpListener` on `127.0.0.1:0` in the test (std only: nonblocking accept, 5 ms
poll, `Connection: close`, one request per connection; replies: body, over-declared length,
404, 302, stall). No test reaches the internet; the production constructor is exercised only
for URL refusals (no request).

| Test | Brief case | Asserts |
| --- | --- | --- |
| `https_staging_matches_the_directory_feed` | valid staging end to end | `Pending`, same `changed_files`/`bytes_downloaded`, **byte-equal `autoupdate/` snapshot** (staging tree + `staged-manifest.json` + `pending.json`) vs `DirectoryFeed` for the same release, and the same request name sequence |
| `missing_document_is_not_found` | 404 | `Fetch::NotFound`, engine error `feed asset not found: latest.json` |
| `refused_connection_is_offline` | connection refused | `Fetch::Offline`, engine error `feed offline` |
| `stalled_server_hits_the_deadline` | stalled server + shortened timeout | `with_timeout(250 ms)` → `Fetch::Timeout`, engine error `feed check timed out` |
| `truncated_asset_is_a_short_read` | truncated body | `ShortRead { bytes: prefix, expected: declared }`; engine refuses by the manifest size |
| `truncated_manifest_is_refused` | truncated body (manifest) | `ShortRead` with the exact partial manifest bytes and declared length |
| `redirect_chain_is_followed` | redirect chain | two hops incl. a cross-host hop; index received and the whole stage is `Pending` |
| `redirect_cap_is_enforced` | redirect cap | 6-hop chain → `Fetch::Offline` |
| `oversized_document_is_truncated` | per-document cap | 1 MiB+ index → `ShortRead` at 1 MiB with `expected = declared` |
| `production_constructor_refuses_plain_http` | URL refusals | `new()` refuses `http://` (loopback included), `ftp://`, userinfo, query; `loopback()` refuses `10.0.0.5`, accepts `localhost`/`127.0.0.1`/`[::1]` |

Run (3×, `TMPDIR=/tmp`, from `date`-stamped logs):

```
running 10 tests
test production_constructor_refuses_plain_http ... ok
test refused_connection_is_offline ... ok
test oversized_document_is_truncated ... ok
test truncated_manifest_is_refused ... ok
test missing_document_is_not_found ... ok
test truncated_asset_is_a_short_read ... ok
test https_staging_matches_the_directory_feed ... ok
test redirect_cap_is_enforced ... ok
test redirect_chain_is_followed ... ok
test stalled_server_hits_the_deadline ... ok

test result: ok. 10 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 1.51s
```

| Run | Binaries | Tests passed | Failed |
| --- | --- | --- | --- |
| 1 | 96 | 574 | 0 |
| 2 | 96 | 574 | 0 |
| 3 | 96 | 574 | 0 |

(564 are the pre-existing workspace tests; 574 = 564 + the 10 new ones.)

## Item 3 — supply-chain review

`cargo-deny` 0.19.0 was installed into a scratch `CARGO_HOME` under the worktree's
git-excluded `.scratch/` (removed after the runs) and run from `src/Allegiance.Server.Rust`:

```
$ cargo deny --locked check                     # exit 0
advisories ok, bans ok, licenses ok, sources ok
$ cargo deny --locked --all-features check      # exit 0, no diagnostics at all
advisories ok, bans ok, licenses ok, sources ok
```

The default-features run additionally prints one informational `warning[unmatched-skip]` naming
the getrandom skip: that duplicate only exists in the feature graph (`ring` is not compiled
without the feature), so the entry is inert there. It is a warning, not an error, and the check
still reports `bans ok`; the all-features run is diagnostic-free.

**Licences of the new crates** (29 packages added to `Cargo.lock`):

| Crate(s) | Version | Licence | Role |
| --- | --- | --- | --- |
| ureq | 3.6.0 | MIT OR Apache-2.0 | blocking HTTP/1.1 client |
| ureq-proto, http, httparse, bytes, utf8-zero, percent-encoding, log | 0.7.2 / 1.6.0 / 1.10.1 / 1.12.2 / 0.8.1 / 2.3.2 / 0.4.35 | MIT OR Apache-2.0 (bytes: MIT) | ureq's framing, types, header parser, buffers, URI escaping, log facade |
| rustls | 0.23.48 | Apache-2.0 OR ISC OR MIT | TLS |
| ring | 0.17.14 | Apache-2.0 AND ISC | crypto provider (build script compiles C/asm via `cc`; no cmake) |
| rustls-webpki | 0.103.17 | ISC | certificate path validation |
| rustls-pki-types, untrusted | 1.16.0 / 0.9.0 | MIT OR Apache-2.0 / ISC | DER/key types, ring's parser helper |
| webpki-roots | 1.0.12 | **CDLA-Permissive-2.0** | Mozilla CA bundle (data, not code) |
| getrandom | 0.2.17 | MIT OR Apache-2.0 | OS randomness for ring |
| cc, find-msvc-tools, shlex | 1.13.0 / 0.1.17 / 2.0.1 | MIT OR Apache-2.0 | ring's build-script toolchain |
| wasi | 0.11.1 | Apache-2.0 WITH LLVM-exception OR Apache-2.0 OR MIT | non-Unix target shim |
| windows-sys, windows-targets, windows_aarch64_gnullvm, windows_aarch64_msvc, windows_i686_gnu, windows_i686_gnullvm, windows_i686_msvc, windows_x86_64_gnu, windows_x86_64_gnullvm, windows_x86_64_msvc | 0.52.0 / 0.52.6 | MIT OR Apache-2.0 | non-Unix target shims |

**`deny.toml` additions** (each with a one-line comment):

- `CDLA-Permissive-2.0` in the licence allowlist — `webpki-roots` ships Mozilla's CA bundle as
  data. No `confidence-threshold` exception was needed: cargo-deny identified it exactly.
- `[bans] skip = [{ name = "getrandom", version = "=0.2.17" }]` — ring 0.17 needs `getrandom
  0.2`, while `p256`'s `crypto-bigint` (pre-existing graph) already uses `0.4`; no single
  version satisfies both. This is the **only** duplicate in the feature graph; all other new
  packages have a single version.

**Build scripts / toolchain**: `ring`, `rustls`, `httparse` and the pre-existing `getrandom
0.4` carry build scripts; only ring's compiles C/assembler, with `cc`+`shlex` on the host CC.
No `aws-lc-rs`, no cmake, no OpenSSL, no libcurl — the build needs only a C compiler.

**Release binary size** (`cargo build --release --locked`, thin LTO, `codegen-units = 1`):

| Build | `target/release/allegiance-server` | Δ |
| --- | --- | --- |
| default (no feature) | 2,094,688 bytes | — |
| `--features update-https` | 2,095,528 bytes | +840 bytes |

The literal delta is tiny because `src/main.rs` references no `update_stage` code yet — wiring
the fetcher is RS-H69/H80, explicitly out of scope — so thin LTO drops the unreferenced module
and only metadata grows. To size the transport closure itself, the release **test** binaries
that actually link `HttpsFeed` were measured: `update_stage` (directory feed) 3,722,272 bytes
vs `update_https` 10,253,824 bytes → **≈ 6.2 MiB** of linked `ureq`/`rustls`/`ring`/
`webpki-roots` code (unstripped, split debuginfo; the test-code difference is negligible). This
is the footprint the feature adds once RS-H69/H80 links the fetcher.

## Item 4 — ledger and glossary

- `python3 tools/rs-oracle/classify_changes.py --from 5320fccb --to WORKTREE --audit-clean
  --append --out docs/plans/rust-server/ledger/changes.csv` → `rows=1` (the classifier's audit
  row; all 7 changed files are outside the frozen watched set). Its owner was rewritten from
  the default `RS-H01 catch-up` to `RS-H67B`, as required.
- Four task rows appended (fetcher, tests, supply chain, docs). All five rows: commit column
  `PENDING`, owner column (7th) `RS-H67B`, 11 fields, comma fields quoted.
- Validation (Python `csv`): the last five rows read

```
PENDING | RS-H67B | none | outstanding              (classifier audit row)
PENDING | RS-H67B | RS-H67B/fetcher | classified
PENDING | RS-H67B | RS-H67B/tests | classified
PENDING | RS-H67B | RS-H67B/supply-chain | classified
PENDING | RS-H67B | RS-H67B/docs | classified
547 rows; all 11 fields; grep -c $'\r' = 0 (LF only)
```
- `GLOSSARY.md`: one RS-H67B bullet (module, feature, trust model, rules, tests, receipt) and
  a pointer in the RS-H67 bullet. `tools/check-glossary-links.py` → `OK (1776 distinct paths)`.

## Verification

| Gate | Result |
| --- | --- |
| `cargo fmt --all --check` | clean, exit 0 (09:18) |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean, exit 0 (09:18; `Finished dev profile` in 8.81 s) |
| `cargo clippy --workspace --all-targets --all-features --locked -- -D warnings` | clean, exit 0 (09:18; `Finished dev profile` in 9.17 s) |
| `cargo test --workspace --locked` 3× (`TMPDIR=/tmp`) | 95 binaries, 564 passed, 0 failed — 3/3 |
| `cargo test --locked --features update-https` 3× (`TMPDIR=/tmp`) | 96 binaries, 574 passed, 0 failed — 3/3 |
| `cargo deny --locked check` / `--all-features check` | both green (item 3) |
| `tools/rs-update-oracle/check.py` (strict, 09:16:44 → 09:17:15) | clean: `C# == Rust: 13 blocks / 153 rows byte-equal (golden matched)`; both negative controls caught (`skipped-signature` at `wrong-key/status`, `accepted-hash-mismatch` at `hash-mismatch/status`) |
| `tools/rs-apply-oracle/check.py` (strict, 09:17:18 → 09:17:47) | clean: `C# == Rust: 33 blocks / 634 rows byte-equal (golden matched)`; 8 interrupted boots left a runnable server; both negative controls caught |

Out of scope and untouched: wiring into `main`/config (RS-H69/H80), lobby HTTP (RS-H64), RS-H67's
engine/oracle, any C#/client change, extra suites, a production server.
