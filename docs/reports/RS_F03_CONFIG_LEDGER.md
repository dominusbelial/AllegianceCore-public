# RS-F03 config ledger catch-up and drift guard

Codex lane. Start: **2026-12-11T08:46:46Z** (`date -u`). End: **2026-12-11T09:36:31Z** (`date -u`).
No commits, pushes or stash; changes remain in the working tree.

Base (`git log --oneline -1 base/rs-f03`):
`a6ec5118 RS-H69H (partial): host purchase/peer economy, automation slice`.

## Brief items

| Item | Status | Actual run evidence |
| --- | --- | --- |
| 1. Drift guard before fix | done | Base schema/ledger: checker exit 1 naming `ServerConfig.quickPlayBalance`; history query identifies P1132 `410e5a0e` |
| 2. Append ledger catch-up; derive counts | done | Base CSV byte prefix preserved; one appended row; 354 unique and complete manifest/ledger IDs; integration test passes |
| 3. Data-driven runtime status and quick-play consumer | not done | Seven CLI exceptions and quick-play status are data-driven; acceptance and existing fixture consumer test passes, but resolved ServerConfig-to-join wiring needs an exception to the brief's source-edit restriction |
| 4. Config oracle, Rust tests, negative control | done | Final write + strict: 109 fixtures; integration target: 9 passed; config lib: 1 passed; bootstrap lib filter: 0 tests; scratch deletion: exit 1 naming quick-play |
| 5. Discover, refresh and strictly check pins | done | Full process `--write` and strict both exit 0 / `PROCESS_ORACLE_PASS`; exactly one bootstrap digest changed; process goldens byte-identical |
| 6. Classify changes; validate CSV rows | done | Classifier emits audit row; summary + audit appended, commit `PENDING`, field 7 `RS-F03`; all 678 changes.csv records have 11 fields |

## Drift guard and missing members

The first checker run used the unchanged base schema and ledger, before any
ledger catch-up or manifest refresh:

```text
$ python3 tools/rs-oracle/config/check.py
schema/ledger drift:
missing ledger property: ServerConfig.quickPlayBalance (path quickPlayBalance)
exit=1
```

Every missing member (exactly one):

| Member / path | C# declaration | Adding C# commit |
| --- | --- | --- |
| `ServerConfig.QuickPlayBalance` / `quickPlayBalance` | `src/Allegiance.Server/ServerConfig.cs:1401` | `410e5a0e` (P1132) |

Actual history query:

```text
$ git log --oneline --reverse -S QuickPlayBalance -- src/Allegiance.Server/ServerConfig.cs
410e5a0e P1132: browser quick-play link (/?play=1): guest + first joinable session, optional fewest-humans side balance (default off, on in the public perpetual preset), default hull purchase and auto-undock; two-browser proof
```

The guard shares `build_manifest.py`'s nested owner/path mapping and compares
all writable reflected DTO members against property ledger rows in both
directions. Duplicate properties and unmapped schema types also fail. It runs
before any .NET invocation and again against the freshly reflected C# schema,
before writing any golden. Python and Rust derive ledger counts and compare
complete, unique ID sets; no frozen count remains in either check.

Python byte comparison with `git show base/rs-f03:.../config.csv` confirmed the
entire base file is preserved and one 11-field row is appended. The resulting
manifest has 354 settings.

## Runtime status and scope boundary

The sibling `tools/rs-oracle/config/supported.json` is the data file allowed by
item 3. `build_manifest.py` reads its IDs and consumer citations, rejects unknown
IDs or empty citations, and generates `supported` status. Bootstrap now uses
`ResolvedConfig.refused_settings()` without a second `supported_id` match.
Program's CLI grammar and the three inert locator environment rows retain their
existing statuses. No other setting was promoted.

The following Rust consumers were opened and independently checked:

| Supported IDs | Consumer |
| --- | --- |
| `ServerConfig.ApplyCli.--port` | `src/Allegiance.Server.Rust/src/server/bootstrap.rs:325` reads port; `src/Allegiance.Server.Rust/src/server/io.rs:100` binds it |
| `ServerConfig.ApplyCli.--rate`, `--ups`, `--updatespersec` | `src/Allegiance.Server.Rust/src/server/bootstrap.rs:326` reads rate; `src/Allegiance.Server.Rust/src/server/process.rs:826` creates tick owner |
| `ServerConfig.ApplyCli.--reconnect` | `src/Allegiance.Server.Rust/src/server/process.rs:92` sets resume grace enabled |
| `ServerConfig.ApplyCli.--reconnectgrace`, `--reconnectgraceseconds` | `src/Allegiance.Server.Rust/src/server/process.rs:93` reads grace seconds |
| `ServerConfig.QuickPlayBalance` | `src/Allegiance.Server.Rust/src/server/bootstrap.rs:168` copies the explicit fixture flag into `join.quick_play_balance`; `src/Allegiance.Server.Rust/src/session/join/engine.rs:79` owns the field |

The new integration test separately verifies resolved ServerConfig acceptance
and the existing explicit fixture projection, for both false and true. It supplies
`config.quickPlayBalance` to that fixture and observes `boot.join.quick_play_balance`.

**Unfinished boundary:** the existing assignment at bootstrap line 168 reads the
fixture's `config` object, not resolved `ServerConfig` values. Ordinary bootstrap
also leaves the join field at its default. No side-selection use of that field
was found beyond its declaration/default. Therefore this report does not claim
that the real server setting reaches the join engine or that side balancing is
implemented. The brief permits bootstrap edits **“only the manifest status
handling and the `supported_id` list.”** A clarification was requested before
changing those additional assignments and has not been answered. The concrete
candidate is `.scratch/rs-f03/quick-play-wiring.patch`: resolve the fixture flag
with the server value as fallback, preserve explicit fixture overrides, and copy
the server value in ordinary bootstrap. That patch is not applied or validated.

Manifest comparison against the base confirms that exactly the seven former
CLI exceptions changed existing status; the only new ID is quick-play. A full
comparison of refusal rows (including path, activation, sensitivity and reason)
passed:

```text
baseline refusals after existing 7 CLI exceptions: 342
manifest-driven refusals: 342
complete refusal rows (paths, activations, sensitivity, reasons): identical
```

The refusal implementation itself is unchanged; its stale count comment was
updated. Existing refusal tests also pass, including individual activation of
every refused row and the binary's ordinary Games rejection.

## Config proof runs

All runs use `TMPDIR=/tmp`; cargo uses its installed bin directory on `PATH` and
`CARGO_HOME=/tmp/rs-h69-cargo`. .NET uses
`NUGET_HTTP_CACHE_PATH=/tmp/rs-f03-nuget-http`. The config checker leases
`/tmp/allegiance-test-tiers.lock` for each .NET invocation; no checker is wrapped
in `flock`.

```text
$ python3 tools/rs-oracle/config/build_manifest.py
exit=0
$ python3 tools/rs-oracle/config/check.py --write
Build succeeded. 0 Warning(s), 0 Error(s).
config oracle: 109 fixtures, schema, manifest and SHA-256 receipts match
exit=0
$ python3 tools/rs-oracle/config/check.py
Build succeeded. 0 Warning(s), 0 Error(s).
config oracle: 109 fixtures, schema, manifest and SHA-256 receipts match
exit=0
$ cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --test config_compat
test result: ok. 9 passed; 0 failed
exit=0
$ cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --lib config::
config::manifest_tests::every_refused_row_is_checked_including_nested_arrays ... ok
test result: ok. 1 passed; 0 failed
exit=0
$ cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --lib server::bootstrap
test result: ok. 0 passed; 0 failed; 65 filtered out
exit=0
```

There are no bootstrap-local lib tests in this base; the integration test boots
its real fixture entry point. Each of the two new tests also passed three runs
alone with `--test config_compat <name> -- --exact`:
`supported_status_is_driven_by_reviewed_consumer_data` and
`quick_play_balance_is_accepted_and_fixture_flag_reaches_join`.

Among config goldens, only manifest/checksum receipts changed; all C# fixture outputs and reflected
schema bytes remain identical. The initial successful config refresh/strict run
was repeated after final review corrected the resume consumer citation from
line 99/101 to lines 92/93; this required a second successful receipt refresh.
Initial environment issues were resolved: cargo was absent from the shell PATH;
NuGet's first build failed with a read-only cache, and its escalation request
returned `approval request failed`. Moving only the cache to writable `/tmp`
allowed the required build without dependency or project changes.

Logs are under `.scratch/rs-f03/`: `base-guard.log`, `config-write-final.log`,
`config-strict-final.log`, `config-compat.log`, `lib-config.log`,
`lib-bootstrap.log`, `new-tests-3x.log`, `refusal-equivalence.log`.

## Negative controls

A scratch copy retained the strict checker/schema and deleted only the new row:

```text
$ python3 .scratch/rs-f03/missing-row/tools/rs-oracle/config/check.py
schema/ledger drift:
missing ledger property: ServerConfig.quickPlayBalance (path quickPlayBalance)
exit=1
```

Direct calls to the same guard with altered in-memory copies also passed these
assertions (no .NET runs):

```text
missing ledger property: GameConfig.maxPlayersPerTeam (path games[].maxPlayersPerTeam)
missing ledger property: AutoNextMatchConfig.enabled (path liveSettings.autoNextMatch.enabled)
ledger property absent from schema: ServerConfig.removedSetting (path removedSetting)
```

The scratch deletion output is in `.scratch/rs-f03/negative-missing.log`.

## Pins and process oracle

Exact-path searches covered `config.rs`, `bootstrap.rs`, `config_compat.rs` and
all config-tool paths across fixture manifests and `tools/`. Recursive JSON
inspection confirmed exactly one external source pin:
`tools/rs-process-oracle/manifest.json` → `src/Allegiance.Server.Rust/src/server/bootstrap.rs`.
The config oracle's own `SHA256SUMS` was regenerated through its checker.

Process refresh and full strict rerun both completed successfully:

```text
$ python3 tools/rs-process-oracle/check.py --write
PROCESS_SESSION_FLIGHT_PASS seconds=130 transports=TCP+WS paired=C# fixture-only
PROCESS_ORACLE_PASS transports=3 separate+mixed TCP/WS same-seat services/drain clocks=2 briefings=10 provisioning=2 research-transports=3 research-consumers=3 process-controls=3 live-world=75 live-controls=30 launchers=32 launcher-controls=6 session-flight=TCP+WS/130s session-world=16 economy=40 production=20 automation=12
exit=0
```

```text
$ python3 tools/rs-process-oracle/check.py
PROCESS_SESSION_FLIGHT_PASS seconds=130 transports=TCP+WS paired=C# fixture-only
PROCESS_ORACLE_PASS transports=3 separate+mixed TCP/WS same-seat services/drain clocks=2 briefings=10 provisioning=2 research-transports=3 research-consumers=3 process-controls=3 live-world=75 live-controls=30 launchers=32 launcher-controls=6 session-flight=TCP+WS/130s session-world=16 economy=40 production=20 automation=12
exit=0
```

Strict mode waited for the shared .NET tier lease, then passed every proof and
control without shortening the two 130-second flight arms.

A Python comparison with the base source manifest confirmed that only the
bootstrap digest changed and that it matches the current file's SHA-256. Every
process golden file is byte-identical to the pre-run backup. Logs:
`.scratch/rs-f03/process-write.log`, `process-strict.log`.

The process checker uses its documented `--write` and unmodified strict mode,
without skipping controls or shortening flight sessions. Its own leases protect
.NET exchanges; a scratch-only `dotnet build` launcher leases builds too and
executes non-build runtimes directly to preserve signal ownership. An initial
launcher used a child and failed the C# signal-drain check; that scratch launcher
was corrected. The next attempt reached provisioning and identified an unbuilt
`tools/rs-clients/.../rs-clients.dll`; building that documented dependency passed
with 0 warnings/errors, then the whole checker was restarted. No other oracle's
source, C# production code or client code was edited.

## Changes ledger and scope

```text
$ python3 tools/rs-oracle/classify_changes.py --from base/rs-f03 --to WORKTREE --audit-clean --out .scratch/rs-f03/classified.csv
rows=1 -> .scratch/rs-f03/classified.csv
```

The watched C# crosswalk has no affected path, so the tool emits an audit row
(`no watched path changed (15 file(s) outside the watched set)` after the pin refresh).
Appended it with owner `RS-F03`, plus a human-classified config-contract summary.
Both have commit `PENDING`, owner in field 7, and no implemented SHA. Python `csv`
confirmed all 678 changes.csv records have 11 fields and the base byte prefix is
preserved; the newly appended config row also has 11 fields. Base config record
85 already has 13 fields from unquoted commas in its journal notes; it is
preserved under the append-only rule.

The tracked diff contains only allowed files; Cargo.toml/Cargo.lock are unchanged.
No dependencies, commits, pushes, stash, broad test suites, training or perf runs.
`git diff --check` passes. The glossary addition names the guard and support data.

Final independent verification passed:

```text
config.csv: base bytes preserved; 1 appended 11-field row
changes.csv: base bytes preserved; 2 appended 11-field rows; PENDING / field 7 RS-F03
354 unique/complete ledger and manifest ids verified
Config SHA256SUMS: every receipt matches current files
Process source manifest: exactly one bootstrap digest changed and matches SHA-256
Process golden bytes unchanged
Tracked diff scope verified; Cargo manifest/lock unchanged
Report has no absolute home paths
git diff --check: exit=0
```

Items 1, 2, 4, 5 and 6 are complete. Item 3's genuine ServerConfig-to-join proof
remains blocked on the explicitly requested scope exception described above.

## Review note (Claude, 2026-12-11)

- Item 3 closed in the merge with the lane's own candidate patch (`.scratch/rs-f03/quick-play-wiring.patch`):
  `Bootstrap::resolved` now sets `join.quick_play_balance` from the resolved ServerConfig, and the fixture path
  falls back to it. Without that patch, a production server would accept `quickPlayBalance: true` and ignore it.
  `config_compat.rs` now also asserts the production path (`Bootstrap::resolved(...).join.quick_play_balance`).
- The `shared:config.rs` check failure is a doc-comment wording change ("353" → "every config ledger row"), which the
  brief permitted.
- The `tools/rs-process-oracle/manifest.json` conflict with RS-H69E took the RS-H69E side; it is regenerated after
  the `bootstrap.rs` change.
