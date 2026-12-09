# RS-H67 — Rust server port: stage signed updates

Task: `RS-H67_BRIEF.md`. Repo `AllegianceCore`, base **c5842e9e** (master + RS-H46A/B,
serde 1.0.230). Session 67 of 82, hermes lane. No commits, no pushes, no `git stash` —
everything is in the working tree.

Started: **2026-12-08 23:02:10 -0500**. Ended: **2026-12-09 00:28:18 -0500** (from `date`; 1 h 26 m
against the 5 h cap).

Lanes untouched: no edit under `src/rules/production*` (RS-H49), `src/session/flight*`
(RS-H56), `src/Allegiance.Server.Rust/src/{wire*,net*,transport*}`, `src/service/{directory,identity}*`,
`src/sim/*`, `src/collision/*`, `src/session/*`, `src/rules/*`, `src/visibility/*`,
`src/broadcast/*`, the other `tools/rs-*-oracle/` dirs, `src/Allegiance.Server/`,
`src/Allegiance.Update/` (read only), `src/Allegiance.Core/` or client code. Shared files
(`GLOSSARY.md`, `changes.csv`) got additive rows only. No new dependency.

## Brief items

| # | Item | Status | Start → end (-0500) | Evidence |
| --- | --- | --- | --- | --- |
| 1 | Update staging (`service/update_stage*`): feed index/manifest parsing, target/channel + version selection, signature with the update trust key, per-file size/hash, staging layout + pending marker, partial cleanup, offline/timeout, game-over trigger | **done** | 23:10 → 00:02 | `cargo test --test update_stage` 25/25 ×3 alone; oracle byte-equal on 13 blocks (item 2); `clippy -D warnings` clean |
| 2 | Differential: C# driver (`UpdateManifestBuilder` + `UpdateClient` over a local feed) vs Rust driver on synthetic releases; outcome, log lines and staged tree per case | **done** | 23:40 → 00:04 | `tools/rs-update-oracle/check.py --write` then strict: **13 blocks / 153 rows byte-equal**, golden matched, `reserialize` proves the codec |
| 3 | Game-over gate: nothing fetches/stages during a match; a synthetic game-over runs exactly one check; repeats do not double-stage | **done** | 23:33 → 00:01 | `tests::nothing_checks_or_stages_during_a_match`, `a_synthetic_game_over_runs_exactly_one_check_and_repeats_do_not_double_stage`, `a_disabled_or_incomplete_updates_section_never_checks` |
| 4 | Negative controls: a build with the signature check skipped and a build accepting a hash mismatch are caught and named (case, field) | **done** | 23:55 → 00:04 | `skipped-signature` caught at `wrong-key` field `status` (`Failed` vs `Pending`); `accepted-hash-mismatch` at `hash-mismatch` field `status` |
| 5 | `tests/Allegiance.Update.Tests` 3× alone (all classes), zero failures/skips | **done** | 23:46:13 → 23:46:19 | 3 runs: `Passed! Failed: 0, Passed: 55, Skipped: 0, Total: 55`; each run |
| 6 | Ledger + glossary: glossary bullet; `changes.csv` rows (`--from c5842e9e --to WORKTREE --audit-clean`, `PENDING` commit, owner `RS-H67` incl. the audit row, quoted commas, 11 fields); parity CSV (LF only) | **done** | 23:44 → 00:22 | 6 rows appended (513 total, Python `csv` check: every row 11 fields, owner `RS-H67`, commit `PENDING`, 0 CR); glossary link check OK (1752 paths); parity scorecard validates 14 rows |

## What changed

- `src/Allegiance.Server.Rust/src/service/update_stage.rs` — module docs, re-exports (50 lines);
  one additive `pub mod update_stage;` line in `src/service.rs`.
- `src/Allegiance.Server.Rust/src/service/update_stage/` — `feed.rs` (feed model + a
  System.Text.Json-compatible codec, `System.Version` gate, path guard, SHA-256, modes),
  `state.rs` (state paths, atomic writes, pending marker, local-tree hash),
  `staging.rs` (`check_and_stage`, the `FeedSource` trait/`Fetch` outcomes, signature verify),
  `dirfeed.rs` (directory feed + scripted faults + request accounting),
  `trigger.rs` (`UpdateSettings`/`is_configured`, `GameOverGate`, the one entry point).
- `tests/Allegiance.Server.Rust.Tests/update_stage.rs` — 25 module tests.
- `tools/rs-update-oracle/` — `rs-update-oracle.csproj`, `Program.cs` (C# driver),
  `main.rs` (Rust driver), `check.py` (`--write`/strict + compiled negative controls),
  `README.md`.
- `src/Allegiance.Server.Rust/Cargo.toml` — only two owned blocks (`[[test]] update_stage`,
  `[[example]] update_stage_oracle`); no dependency added.
- `GLOSSARY.md` (one bullet), `docs/plans/rust-server/ledger/changes.csv` (6 rows),
  `docs/parity/rs-h67-update-stage.csv` (14 LF rows), this report.

## Item 1 — the staging module

Rules ported in the C# order (`src/Allegiance.Update/UpdateClient.cs`), each with its native
shape:

| Rule | Native cite | Rust |
|---|---|---|
| fetch the feed index and require the manifest reference + signature | `lobby/client.cpp:272-281`, `lobby/messageslc.h:45-52` (the `AUTO_UPDATE_INFO` analogue) | `staging::fetch_index` (`:41-46`) |
| version gate: strictly newer only, unparsable refused | same trigger, modernised to versions | `feed::ReleaseVersion` + `staging::run` (`:51-54`) |
| manifest signature over the exact bytes (ECDSA P-256/SHA-256), manifest version must equal the index | none (native verified nothing — era constraint) | `staging::verify_signature` on the RS-H33b reviewed crates (`:57-66`) |
| P976 tombstone: a discarded version is not staged again | C# P976 | `staging::run` (`:68-76`) |
| delta: hash the local tree, download only changed/missing, size + SHA-256 per file | `clintlib/AutoDownload.cpp:225-282`, `:993+`, `:249-263` | `state::hash_local_tree` + the delta loop (`:79-109`) |
| staging tree, verified manifest snapshot, pending marker (atomic writes) | `clintlib/AutoDownload.cpp:225-240` (working dir + restart flag) | `state.rs` (`:110-135`) |
| obsolete queue from the installed manifest only | C# P976 | the obsolete selection (`:114-135`) |
| `packs/`, `hd/` never ride the feed; path guard rejects escape/absolute/`..`/invalid names | `n/a` (packaging rule, P601) | `feed::is_excluded`, `feed::normalize_feed_path` |

Byte-compatibility: the staged `staged-manifest.json` and `pending.json` are re-serialized in
exactly System.Text.Json's shape (record order, camelCase, `assetName: null` written,
`DateTimeOffset` with trimmed 7-digit fraction and `+00:00`), proven by the oracle's
`staged-manifest` / `reserialize` fields and the byte-identical `pending` line.

**Target/channel.** The C# feed contract has no channel field: one feed root per release line
(`latest.json` → one manifest), selected by the opt-in `updates` section
(`ServerUpdateGate.IsConfigured`). The port keeps that selection (`UpdateSettings` /
`is_configured` mirrors it) and treats the index→manifest binding (`manifest` name + the
`manifest.Version == index.Version` rule, `UpdateClient.cs:64-66`) as the release-target check —
the differential's `wrong-target` case. Inventing a channel field would add bytes C# does not
understand, so it was not done; that is stated as a decision, not silently added.

**Partial downloads.** The C# order is kept: the staging root is deleted and recreated at the
start of every staging run, a failure leaves the already-written files and never writes a
marker, and the retry rebuilds from scratch. The oracle's `interrupted-retry` case shows the
partial tree after run 1 and the clean, complete tree after run 2, on both sides.

**Transport.** Fetching sits behind `staging::FeedSource` (`fetch_index`, `fetch_manifest`,
`fetch_asset`) with the typed `Fetch` vocabulary `Data / NotFound / Offline / Timeout /
ShortRead{bytes}`. `DirectoryFeed` implements it for tests and the oracle (request counters +
scripted faults). Timeouts are injected outcomes — nothing sleeps or uses a clock.

### Production HTTPS fetcher — options for Domingo (not implemented)

No HTTP/TLS dependency was added. The realistic choices for the production fetcher, all of
which would be a reviewed dependency change (RS-H33b pattern) and a `deny.toml`/license review:

| Option | What it pulls in | Trust/TLS model | Notes |
|---|---|---|---|
| `ureq` 3.x (blocking) | ~15–20 crates: ureq, rustls, ring/aws-lc, webpki-roots, log | rustls; roots from the compile-time Mozilla bundle (`webpki-roots`) or the platform store | Smallest credible client (est. ~1–2 MB binary growth), synchronous, no async runtime; must handle GitHub-Release redirects |
| `reqwest` (blocking feature) | ~60–80 crates: reqwest, hyper, tokio, http/tower, rustls or native-tls | rustls (roots as above) or OpenSSL via `native-tls` | Most familiar API; pulls a full async stack even in blocking mode; largest footprint (est. several MB) |
| `rustls` + hand-written HTTP/1.1 | rustls, ring/aws-lc, webpki-roots (+ `der`/`pem`, already present) | rustls, roots as above | Smallest dependency closure but we own request framing, redirects, chunked decoding and timeouts; highest review cost |
| `curl` crate | curl, curl-sys (build script + libcurl) | system libcurl backend (OpenSSL/GnuTLS/Schannel) | One crate but a C dependency and FFI — clashes with the crate's `#![forbid(unsafe_code)]`; host TLS policy |
| `openssl` crate | openssl, openssl-sys | host OpenSSL | Same FFI/build-script objections; needed only if the host store must be authoritative |

Open questions for the decision: (1) roots — compile-time `webpki-roots` (deterministic, needs
a dependency bump per CA change) vs `rustls-platform-verifier` (OS store, extra crates); (2)
redirects — GitHub Release assets redirect cross-host, so the fetcher must either follow
redirects with the same trust or the feed must be served from one host; (3) proxies/offline
operators (an explicit `HTTPS_PROXY`/no-proxy knob); (4) the 60 s total timeout and per-document
size caps the typed outcomes already expect. The update **signature** stays the integrity root;
TLS only protects transport, so the fetcher never needs client credentials.

## Game-over trigger

`trigger::GameOverGate` is the one entry point that performs I/O:
`begin_match()` (RS-H52's schedule), `end_match()` (its `DeclareGameOver` teardown) and
`on_game_over(settings, feed, app_root, log)` — the synthetic game-over event. It refuses
while a match is still flagged (`GateSkip::MatchInProgress`, zero requests), refuses an
incomplete `updates` section (`NotConfigured`), and latches after a `Pending` stage so repeat
game-overs do not download or stage the same release again (`AlreadyStaged`); the latch is
released when the applier changed the installed version.

**Follow-up (RS-H52):** call `gate.end_match()` and then `gate.on_game_over(...)` from the
finished-match handler, immediately after the GAME_OVER publication, exactly where
`Server.Update.cs:31-56` schedules `ScheduleServerUpdateCheckAtGameOver`. That call site is the
only unfinished integration point.

## Item 2 — the differential

`tools/rs-update-oracle/Program.cs` (C#) builds every case with `UpdateManifestBuilder` /
`UpdateSignature` (per-run throwaway P-256 key), writes the feed, the initial app tree, the
verification key and a `case.json` (installed version + fault plan); it then stages over a local
`HttpListener` feed with the unchanged `UpdateClient`. `main.rs` stages the same directory feed
through `service::update_stage`. Both emit `field|value` blocks (status/version/changed/bytes/
error, the client log lines, the exact `pending.json`, the `staged-manifest.json` and
`reserialize` hashes, and every file under the app root with its SHA-256 and Unix mode).

| Case | C# == Rust result |
|---|---|
| `valid` | Pending, 2 changed / 33 bytes; `keep.txt` never requested; `launch.sh` staged 0755 |
| `wrong-target` | Failed: `feed manifest version '3.0.0' does not match the index '2.0.0'` |
| `wrong-key` | Failed: `feed manifest failed its signature verification` |
| `signature-tampered` | same refusal (a manifest byte flipped after signing) |
| `up-to-date` / `older` | UpToDate, nothing created |
| `hash-mismatch` | Failed: `bin/game.dll: downloaded bytes failed their SHA-256 verification` |
| `size-mismatch` | Failed: `bin/game.dll: downloaded 9 bytes, manifest says 16` |
| `offline` / `timeout` | Failed: `feed offline` / `feed check timed out` (transport text normalized) |
| `interrupted-retry` | run 1 Failed at the size rule with the partial tree, run 2 Pending with the complete tree |
| `cross-read` | Pending, 3 files via flat `pre-` asset names, 0755 preserved; the manifest was built by the C# `Build` over a real tree |

Run: `C# == Rust: 13 blocks / 153 rows byte-equal (golden written)` then the strict rerun
`(golden matched)`. Only transport error text is normalized (a socket message has no parity
meaning); every protocol message is compared verbatim and the whole tree byte for byte.
Evidence: `tools/rs-update-oracle/golden.dump` (moved from the workspace at merge so strict mode works on a fresh checkout) and `.scratch/rs-h67-workspace/manifest.json`
(schema `rs-h67-update-stage/1`, 10 pinned owned sources, the two control receipts).

## Item 3 — the gate tests

`nothing_checks_or_stages_during_a_match`: `begin_match`, two game-over notifications refused,
`feed.requests()` empty, no `autoupdate/` directory, log empty.
`a_synthetic_game_over_runs_exactly_one_check_and_repeats_do_not_double_stage`: `end_match` +
`on_game_over` stages once (both C# log lines compared), a repeat returns `AlreadyStaged`, still
one request; after `installed.json` changes the next game-over reports `UpToDate` and releases
the latch. `a_disabled_or_incomplete_updates_section_never_checks`: absent/blank/disabled
sections make zero requests.

## Item 4 — negative controls

`check.py` compiles two real source mutants in a disposable copy of the crate (never the tree):

```
negative control skipped-signature: caught at == case wrong-key run 1 field status (expected 'Failed', got 'Pending')
negative control accepted-hash-mismatch: caught at == case hash-mismatch run 1 field status (expected 'Failed', got 'Pending')
```

## Verification

| Command | Result |
|---|---|
| `cargo fmt --check` | clean |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean (0 warnings) |
| `cargo test --workspace --locked` 3× (`TMPDIR=/tmp`) | `test result: ok` on every target, run 1–3 |
| `cargo deny --locked check` | **not available** on this host (no `cargo-deny` binary; `cargo`/`clippy`/`fmt` only) |
| `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` | Build succeeded, **0 Warning(s), 0 Error(s)** |
| `tools/build-tools.sh` | green (`tools/` projects outside the solution) |
| `tests/Allegiance.Update.Tests` 3× alone | `Failed: 0, Passed: 55, Skipped: 0` every run |
| `tools/rs-update-oracle/check.py --write` / strict | 13 blocks / 153 rows byte-equal; strict golden matched; 2 controls caught |
| `tools/rs-identity-oracle/check.py --write` then strict, `live.py` | clean, no golden drift |
| `tools/rs-crypto-vectors/check.py` | clean (C# == Rust == Wycheproof) |
| `tools/rs-oracle/schema/check.py` | clean |
| `tools/check-glossary-links.py` | OK (1752 paths) |
| `scripts/parity-scorecard.py docs/parity/rs-h67-update-stage.csv` | 14 rows valid (all test-only reachability, 18 weight) |
| `tools/run-tests.sh --tier fast` (one run, plain — see below) | **red, not mine**: 6 failures in untouched suites (`Allegiance.Update.Tests` 55/55 passed inside the same run; `Allegiance.ClientCore.*`/`Allegiance.Core.Tests` failures are the ledgered P1091 software-GL RGBA signature and the ledgered allocation/live flake families — `docs/TEST_FLAKES.md:138,170,362`), plus 6 "SLOW FAST" timing offenders, all six ledgered in `docs/TEST_FLAKES.md:87-92` |

Fast-tier triage: the tier ran for 660 s under concurrent lanes. Every failing test is in a
suite this task does not touch (client HUD, allocation counters, live mining receipts); the
file set changed is `service/update_stage*`, its test target and a `tools/` project, so those
failures cannot come from this change, and `Allegiance.Update.Tests` (the suite the brief
names) passed 55/55 inside the tier and 3× alone. The first attempt at this run was wrapped in
`flock` and self-deadlocked (the tier runner takes `/tmp/allegiance-test-tiers.lock` itself);
it was killed and re-run plain, as the lane rules require.

One earlier `cargo test --workspace` run (23:45) is red: a clippy-driven refactor of the
`DateTimeOffset` date validation introduced a guard-fallthrough bug that broke manifest
parsing; the module tests caught it immediately, it was fixed (plain `if` on separator vs
digit) and the gate was re-run — the 3× result above is the post-fix run.

`#![forbid(unsafe_code)]` still holds; no unsafe block was added. No HTTP/TLS/clock/thread is
used by the module.

## Not done / follow-ups

- **RS-H68** applies and recovers a staged update; it consumes `autoupdate/pending.json`,
  `autoupdate/staged-manifest.json` and `autoupdate/staging` exactly as written here.
- **RS-H52** must call `GameOverGate::end_match()` + `on_game_over(...)` at the finished match
  (the only place an update check may start).
- The **production HTTPS fetcher** is a decision for Domingo (options above); the trait is the
  seam it plugs into.
- Docker/service switch is RS-H80; no production server was run.
