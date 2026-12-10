# RS-H71 budget instrumentation — report

Base **`d9f06800 ledger: commit SHA for RS-H69A+C`** (`git log --oneline -1 base/rs-h71`).
hermes lane. Started **2026-12-10T06:42:24-05:00** (`date -Is`); end
**2026-12-10T08:20:52-05:00**. No commits, pushes or stash; every change is in the
working tree. The C# oracle is read only; native code is untouched (no native
counter exists for this plane).

## Brief items

Item starts include the common brief/source review at 06:42:24. End checkpoints
are the moments the named run passed (command output / file timestamps); work
overlapped, so they are not sequential.

| Item | Status | Start / end local (2026-12-10) | Actual run evidence |
|---|---|---|---|
| 1 `perf` counters | done | 06:42:24 / 07:04:24 | Tick/stage scopes (`TickWork` boundary, exclusive + inclusive, nested charged once), counters, queues, pose ages, `/proc` + cgroup v2 CPU/RSS, player-seconds (`playersPerBusyCore`), per-thread CPU (`[threads] sim=…ms`) and per-thread allocation behind `perf-count-alloc`. **8/8 `perf` tests ×3** and **2/2 `perf_alloc` tests ×3** pass; the disabled path proves **0 allocations over 100 000 ticks** and never samples the clock; 100 enabled steady ticks also allocate 0. |
| 2 C# window formats | done | 06:42:24 / 07:10:15 | `[tickprof] window 5s ticks=100 [synthetic-20hz] tick-wall mean=8.80ms p95=9.12ms max=9.12ms` and `[gcprof] … gc gen0=0 gen1=0 gen2=0 alloc=… heapAfterGc=…MB worstPause=0.00ms` reuse `service::metrics` number/profiler formats; P600 CSV starts with `service::metrics::profiler::CSV_HEADER`; samples CSV header is C#'s 10 columns. **The unchanged `scripts/allegiance-index.py` reads the Rust log and samples CSV**: `windows 12/12, quality 1.0, median p95 9.12ms, AIX 800.0`. Field map below. |
| 3 Synthetic exit test | done | 06:42:24 / 07:01:40 | Deterministic 20 Hz plan (injected clock, no sleeps, no busy loops) at `tests/Allegiance.Server.Rust.Tests/fixtures/perf/synthetic-plan.json`: 12 windows × 100 ticks, known per-stage exclusive costs. `validate.py` reports **PASS plan reproduced exactly** (`0 failures`): every window's mean/p95/max and every `[stage]` exclusive/inclusive mean equal the plan, and exclusive+unattributed = tick wall (8.45 + 0.35 = 8.80 ms). Byte-exact goldens in `tools/rs-perf-oracle/goldens/synthetic/`. |
| 4 Parser validation | done | 06:42:24 / 07:41:30 | One parser (`tools/rs-perf-oracle/parse.py`) reads the C# V0 logs and Rust output. Field-by-field equal to `allegiance-index.py`: **b123 AIX 503.284 (503), median p95 24.21 ms**, windows 1275/1256/1197; **b124 AIX 434.975 (435), median p95 30.28 ms**, windows 1106/1086/1000. Committed 40-window/21-row reviewed V0 excerpt always cross-checked on a fresh checkout. `check.py --write` then strict from a deleted `.scratch` passes; negative control catches and names the double-counted nested scope. |
| 5 Ledger and glossary | done | 06:42:24 / 07:17:26 | Glossary bullet under the Rust server port section (`tools/check-glossary-links.py`: **1866 distinct paths OK**). Ledger: **5 classified rows + the classifier audit row**, commit `PENDING`, owner `RS-H71` in every added row, **620 data rows × 11 fields** validated with Python `csv`, commas quoted, LF only. Parity `docs/parity/rs-h71-perf.csv`: **6 rows × 9 fields**, all `implemented`/`test-only`, LF only. |

## What was built

- `src/Allegiance.Server.Rust/src/perf.rs` + `src/perf/{scope,counters,linux,samples,window,alloc}.rs`,
  declared by the single line `pub mod perf;` in `src/lib.rs`. The process API the
  later wiring session calls: `Perf::new/disabled`, `begin_tick`, `stage`
  (RAII), `end_tick`, `flush`, `counter`, `queue`, `pose_age`, `players`,
  `transport`, `register_thread`, `drain_samples`, `last_tick_ms`.
- C# boundaries ported: `TickWork` (pass cost, cadence sleep excluded,
  `Server.Lifecycle.cs:1796-1826`), `EnterTick`/`Enter`/`EndTick`/`Report`
  (`TickProfiler.cs:224-347,451-548`), per-tick folding and descending-mean
  bucket order (`:312-321,481-491`), `[gcprof]` field order
  (`:509-514`), P600 CSV rows (`:489-491`), P863 "sample before formatting"
  (`:455-458`), `ForceReport` (`:351-355`).
- Additive Rust-only lines (documented in `perf::window` and
  `docs/parity/rs-h71-perf.csv`): `[stage]` (exclusive/inclusive per scope),
  `[budget]` (uptime CPU/RSS/cgroup/throttle, player-seconds,
  players-per-busy-core, unattributed mean, `absent=[…]`), `[allocprof]`
  (window allocator delta + published per-thread totals), `[queues]`,
  `[pose-age]`, `[counters]`, `[threads]`.
- No new dependency. `Cargo.toml` adds one feature (`perf-count-alloc`) and the
  owned `[[test]] perf`, `[[test]] perf_alloc` (required-feature) and
  `[[example]] perf_synthetic` blocks. The crate keeps
  `#![cfg_attr(not(feature = "perf-count-alloc"), forbid(unsafe_code))]`, so
  the default build still forbids unsafe; the only unsafe in the crate is the
  feature-gated four-call `GlobalAlloc` forwarding shim (`SAFETY` comments in
  `perf/alloc.rs`).
- Oracle `tools/rs-perf-oracle/`: `parse.py` (independent parser + AIX core),
  `validate.py` (plan semantics + negative-control detection), `plan.rs`
  (deterministic 20 Hz harness), `synthetic.rs` (driver/example), `check.py`,
  `goldens/synthetic/{stdout.log,profile.csv,samples.csv}`,
  `goldens/v0-excerpt.json`, `manifest.json` (pins only this lane's files).

## Field map: C# fields Rust cannot produce

`perf::window::FIELD_MAP` (also a `[gcprof]`-order-preserving mapping):

| C# field | Rust reports |
|---|---|
| `[gcprof] gc gen0/gen1/gen2` | Rust has no managed GC → always `0`; real allocator activity is the `[allocprof]` line. |
| `[gcprof] pause` / `worstPause` | No managed pause → `0.0ms`; scheduler stalls stay with the cadence owner (`[tidi]`/`[overrun]`). |
| `[gcprof] heapAfterGc` | No GC heap → process `VmRSS` (from `/proc/self/status`), `absent` when unavailable. |
| `[gcprof] alloc` | Counting-allocator window delta when `perf-count-alloc` is installed; `absent` otherwise (never a fabricated zero). |
| P600 CSV `window_start_unix,window_seconds,count,…` | Identical to C# (host UTC clock, raw per-tick durations). |
| 10 s samples `tx_bytes/rx_bytes` | Host-owned cumulative transport totals supplied through `Perf::transport`. |

## Verification (actual output)

- `cargo fmt --all -- --check` → `FMT OK`.
- `cargo clippy --workspace --all-targets --locked -- -D warnings` → clean;
  same with `--features perf-count-alloc` → clean.
- `cargo test --workspace --locked` **3×** with `TMPDIR=/tmp` → 3/3 runs all
  `test result: ok`, zero `FAILED` (includes `perf` 8/8 and, with the feature,
  `perf_alloc` 2/2). `perf` and `perf_alloc` also ran **3× alone** each: 8/8 and
  2/2 every time.
- `cargo test --workspace --locked --features perf-count-alloc` → all green.
- `dotnet build AllegianceCore.slnx --disable-build-servers -nodeReuse:false
  -p:UseSharedCompilation=false -p:NuGetAudit=false` → **Build succeeded, 0
  Warning(s), 0 Error(s)** (`NuGetAudit=false` used; no C# file changed).
- `tools/build-tools.sh` → **213/217 tool projects build 0 warnings/0 errors**;
  the four failures (`p1065-battle-proof`, `p1066-scene-proof`,
  `p1067-watch-proof`, `p1069-scene-proof`) are the live NuGet advisory
  **NU1903** on `Microsoft.Extensions.Validation` 10.0.10 pulled through the
  unchanged `src/Allegiance.ClientCore.Game.Browser` project — re-running just
  those four with `-p:NuGetAudit=false` → `Build succeeded` each. Pre-existing,
  unrelated to this change (no C#/package edit). The lane's AOT publish and fast
  tier are conditional on `src/Allegiance.Server`/`Core` changing; neither did.
- `python3 tools/rs-metrics-oracle/check.py --parsers --negative-controls`
  (unchanged) → `PASS 23 tapes; byte-exact …; no shared-file pins`.
- `python3 tools/rs-perf-oracle/check.py --write` then strict after
  `rm -rf .scratch/rs-h71/perf-oracle` with `--negative-controls` →
  `PASS synthetic plan + 3 golden artifacts + V0 excerpt field-by-field + owned
  manifest; no shared-file pins`. Log: `.scratch/rs-h71/perf-oracle-final.log`.
- `cargo deny --locked check` → **not installed on this host** (checked
  `command -v cargo-deny`); cannot run it. No dependency was added, so
  `deny.toml` policy is unchanged.
- `tools/check-glossary-links.py` → `GLOSSARY.md link check OK (1866 distinct
  paths checked)`.

V0 cross-check (strict run, full baseline mounted at `~/rs-inputs/v0`: the two
`b12{3,4}-prof-2026-12-10.log` logs with the offset-timestamped
`2026-12-10.tz.csv` sampler rows — the naive copy carries no zone and cannot
align to the UTC log windows):

```
V0 b123: AIX 503.284 (503), median p95 24.21ms, windows 1275/1256/1197: field-by-field equal
V0 b124: AIX 434.975 (435), median p95 30.28ms, windows 1106/1086/1000: field-by-field equal
negative control caught: window 0 stage step:update/sector exclusive mean: 3.0 != known 1.5 (double-counted nested scope)
```

Committed excerpt (`tests/Allegiance.Server.Rust.Tests/fixtures/perf/v0-excerpt.log`,
`v0-excerpt.csv`, 40 windows + 21 sample rows copied from b123 and reviewed: no
hostnames, IPs or paths; only `[tickprof]`/`[gcprof]`/`[tidi]`/`[overrun]`/
`[gameover-timing]` lines and the sampler columns) yields AIX 451.744, median
p95 33.11 ms in both implementations, pinned in
`tools/rs-perf-oracle/goldens/v0-excerpt.json`.

## Limits and what remains

- Wiring `perf` into the process (`server*`, `main.rs`) is out of scope for this
  session (RS-H69D/E owns those files); the API above is ready for it.
- `cargo deny` is unavailable here (reporting, not a failure of the change).
- `perf-count-alloc` window byte totals depend on argument-path allocation, so
  that arm is validated structurally (mode `counting`, non-zero allocs/bytes,
  per-thread slots, all other lines identical to the default run), not by a
  byte golden. The default (feature-off) goldens are byte-exact.
- No rig/200v200 run was made (out of scope); `[budget]` numbers come from the
  synthetic `/proc` tree in the oracle and from the committed fixtures.
- `perf` emits no `[slowtick]` capture: P619 slow-tick capture remains
  `service::metrics`'s (RS-H66) and is intentionally not duplicated.
