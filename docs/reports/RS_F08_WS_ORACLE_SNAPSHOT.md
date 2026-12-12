# RS-F08 — deterministic counter sync in the WebSocket oracle (gate flake)

- Task: RS-F08, Pi lane. Base: `base/rs-f08` = `8f4c02bb RS-F05: reproducible integration replay (C# send-order capture, sync point, own status/pose pair)`.
- Worktree: `wt-rs-f08`, branch `hermes/rs-f08` (changes left uncommitted in the working tree).
- Start: 2026-12-11T17:10:56-05:00. End: 2026-12-11T19:47:12-05:00 (last proof run; total 2 h 36 min, under the 3 h cap).
- Scope: `tools/rs-ws-oracle/` only, plus the additive ledger/glossary/flake rows and this report. No production
  source, no dependency, no comparison change, and no golden value changed.

## Brief items

| Item | State | Actual run evidence |
|---|---|---|
| 1. Reproduce and confirm the snapshot-timing cause (repeated strict runs + bounded parallel oracle load + `WSD_TRACE=1`) | done | 7 of 10 pre-fix strict runs failed, all on a `send` row of the upgrade suite, plus a traced failure showing the C# snapshot before Kestrel processed the request (below) |
| 2. Deterministic fix: real sync point + bounded loud timeout, C# and Rust sides | done | `tools/rs-ws-oracle/Program.cs`: every op waits for an observed server-side event (12 s bound, throws with step/op/counters); the RS-H31 peer `recv` (`Peer.cs`, same class of flake found while proving item 4) got the same treatment; Rust drivers need none (single-threaded owners, cited below) |
| 3. Negative control: fixed driver still catches a real counter difference | done | compiled control `attempt-charged-twice` (extra upgrade-source attempt charge, wire bytes identical) → strict fails on `[1].source.attempts` |
| 4. Proof: 20 consecutive strict runs, 10 of them under bounded parallel load, all exit 0 | done | 20/20 exit 0 (18:30:23-19:47:12 UTC-5), runs 11-20 beside 3 concurrent oracle workers; goldens byte-identical; table below |
| 5. Ledger rows (`PENDING`, owner `RS-F08` on every row incl. audit), LF, 11 fields; additive glossary bullet | done | `docs/plans/rust-server/ledger/changes.csv` (727 rows, all 11 fields, 0 CR), glossary link check OK |

## 1. Reproduction and cause

### Strict `check.py` runs before the fix (`--no-build`)

| Log | When (UTC-5) | Result |
|---|---|---|
| `.scratch/rs-f08/repro-run1.log` | 17:24:42 | FAIL `next-id-overflow.script.json: [1].source.attempts` ({step 1, connection 1, op send}) |
| `.scratch/rs-f08/repro-run2.log` | 17:24:43 | FAIL `accept-basic.script.json: [1].source.attempts` (same row) |
| `.scratch/rs-f08/repro-run3.log` | 17:26:09 | FAIL `accept-basic.script.json: [1].source.attempts` (same row) |
| `.scratch/rs-f08/repro-run4.log` | 17:26:10 | FAIL `accept-basic.script.json: [1].source.attempts` (same row) |
| `.scratch/rs-f08/repro-run5.log` | 17:26:11 | FAIL `accept-basic.script.json: [1].source.attempts` (same row) |
| `.scratch/rs-f08/repro-run6.log` | 17:28:22 | FAIL `header-limits.script.json: [1].physical.live` ({step 1, connection 1, op send}) |
| `.scratch/rs-f08/prefix-trace-1..3.log` | 17:31:06-17:33:58 | all scripts byte-equal (only the expected manifest-drift error after the checker edit) |
| `.scratch/rs-f08/prefix-trace-4.log` | 17:34:22 | FAIL `physical-exempt.script.json: [1].source.attempts` ({step 1, connection 1, op send}) |

7/10 pre-fix runs failed; every failure is the first `send` row that completes a request head, exactly the field the
RS-H39 entry recorded (C# 0 vs Rust 1 for `source.attempts`). The `header-limits` case shows the same race on
`physical.live`: the refusal's physical lease had not been released yet.

### Traced cause (`WSD_TRACE=1`, pre-fix driver)

`prefix-trace-4.log` (physical-exempt, the failing run above) — the C# snapshot on the `send` row ran before Kestrel had
processed the request; the very next `response` row shows the counter it should already have seen, and the Rust row for
the same step has it:

```text
trace step=0 conn=1 op=connect outcome=accepted ... p={Attempts=1, Live=1, Pending=1, Sources=1} s={Attempts=0, Live=0, Pending=0, Sources=0}
trace step=1 conn=1 op=send    outcome=sent     ... p={Attempts=1, Live=1, Pending=1, Sources=1} s={Attempts=0, Live=0, Pending=0, Sources=0}   <- sampled before processing
trace step=2 conn=1 op=response outcome=accepted status=101 ... p={Attempts=1, Live=1, Pending=0, Sources=1} s={Attempts=1, Live=1, Pending=0, Sources=1}
```

The old snapshot code (`Program.cs` before this change) took one snapshot, slept 20 ms, and stopped after two equal
reads; nothing tied that read to the server having consumed the written bytes. On a busy host the 20 ms window closes
before Kestrel's thread pool runs `HandleRequest` (`WebSocketServerTransport.cs:121-149`), so the row records the
pre-request counters while the Rust owner (single-threaded `accept_ready`/`read_ready`) already recorded the
post-request ones. The cause recorded in `docs/TEST_FLAKES.md` RS-H39 is therefore **confirmed**, and the trigger is
the host's ambient bursts, not the script: 60 isolated driver runs at load 22 (`-P 8`, `.scratch/rs-f08/trace/`) all
passed, while strict runs under the same load failed.

### Rust side

`src/Allegiance.Server.Rust/examples/ws_upgrade.rs` (`Driver::turn`/`settle`) is a single-threaded owner: it calls
`accept_ready`/`read_ready`, applies every event, and only then reads `physical_counters()`/`source_counters()`, so its
counters are complete when sampled. No Rust change is needed (and none was made).

## 2. The fix

`tools/rs-ws-oracle/Program.cs` replaces the "two equal samples" window with a per-op event barrier. Every wait is
bounded (`BarrierMs` = 12 s) and throws `TimeoutException` naming the step, connection, op, the missing event and the
counters it saw — the run fails loudly instead of sampling early. No field, tolerance or comparison was touched.

| Op | Event waited for | Why that event is the final state |
|---|---|---|
| `connect` | physical admission `live` increment (or the refusal's socket close) | `TryAttempt`/`TryEnter` run in the connection middleware before `next(connection)` (`WebSocketServerTransport.cs:80-91`) |
| `send` that completes a request head | the response head, peeked with `SocketFlags.Peek` (never consumed), then `101` → the `OnPeerJoined` callback; other status → the physical lease release | both leases are promoted before the join callback (`:142-163`); a refusal releases the physical lease when the pipeline unwinds and Kestrel closes (`:126-130`, `Connection: close`) |
| `send` of a partial head (no blank line yet) | nothing | a partial head charges no attempt and takes no lease |
| `response` | join callback for a `101` (unchanged) | as above; a refusal's release was already observed by its `send` |
| `close` | `OnPeerLeft`, then the source lease release, then the physical lease release | `OnPeerLeft` precedes the `using` lease disposal (`:166-174`), the source lease is disposed on return from `HandleRequest`, the physical lease when the middleware's `await next` returns (`:84`) |
| `stall` | for handshakes whose configured deadline expired during the stall, the aborts' lease releases | the deadline aborts the connection (`:86-87`), releasing the physical lease |

Partial-head sends add no wait because nothing changed server-side; a completed head always produces a response
(101, a refusal, or a Kestrel parser status), so the barrier never depends on a delay. `close` waits for the lease
releases in the order `HandleRequest`/the middleware perform them. The failure message and `WSD_TRACE=1` now end each
line with `sync=<event(s)>`, e.g. `sync=response(101)+join(4+2ms)`.

`tools/rs-ws-oracle/check.py` now runs the C# driver with `WSD_TRACE=1`, keeps the trace off the dump, and appends the
last traced steps to a mismatch message (so a future gate failure names the sampled counters); it also gained a third
compiled control (item 3). Both are harness-only: the comparison, the goldens and the manifest fixtures are unchanged.

## 3. Negative controls (fixed driver)

Each control compiles a real source mutant in a disposable `.scratch` copy of the crate (never the tree):

```text
negative control origin-case-insensitive: refusal-cases [38].status
negative control source-lease-not-released: accept-basic [3].source.live
negative control attempt-charged-twice:   accept-basic [1].source.attempts
```

`attempt-charged-twice` is the counter-only control: one extra upgrade-source attempt charge keeps every wire byte
identical and moves only `source.attempts` — the flake's exact field and row — and strict still fails on it
(`.scratch/rs-f08/write4.log`), so the fix did not blind the harness to counter differences.

## 3b. The RS-H31 peer suite: the same class of flake, found by the proof

The first 20-run attempt (started 2026-12-11T17:50:45-05:00) lost run 6 at
`frame-violations.script.json: [6].outcome` (step 6, connection 2, `recv`) — the peer suite, not the counters. A
bounded parallel probe of the peer pair (6 concurrent workers replaying the real C#+Rust pair,
`.scratch/rs-f08/peer-load*.log`) reproduced it in 12 of 84 pairs, always on the `recv` rows of
`frame-violations` connections 2-5 (`closed`/`outcome`: C# `True`/`closed` vs Rust `False`/`read`); the same probe
sequentially was 0/25. Same disease, same host bursts: `recv` read for a fixed 150 ms window and stopped only on EOF
or the socket timeout.

`tools/rs-ws-oracle/Peer.cs` now does two harness-only things, both event-based, no field or tolerance changed:

- `recv` waits (bounded 12 s, loud) for the step's server side: bytes on the socket, the frame's delivery to the site
  (the answer is "nothing"), the peer's retirement/`Closed` flag, or a gated writer (`BeforeWriteForTesting`, which
  cannot write during the step). The delivery baseline is taken when the `frame` op writes, not at `recv`, so a message
  that arrives during the `frame` op still counts.
- the read loop stops as soon as a complete server close frame is in the received bytes: the transport's later FIN is
  not step output, so it can no longer flip `closed` from `False` to `True`.

No recorded value changed: all 18 peer scripts are C#==Rust==golden (`git status` lists no golden), and 4 concurrent
full sweeps (72 script pairs, ~1,350 rows, `.scratch/rs-f08/peer-sweep-[1-4].log`) are clean.

**Residual (production, out of scope):** under heavy peer concurrency (6 concurrent pairs) 3 of 84 `frame-violations`
pairs still differ (down from 12 of 84 before the harness fix) — C# reports `closed=True`/`outcome=closed`, Rust
`read`. That is not sampling: the production transport's protocol-error path aborts the socket
(`WebSocketServerTransport.Close` → `peer.Socket.Abort()`) while Kestrel's own 1002 close frame may still be queued, so
the server's wire output itself is occasionally different. Fixing it needs a production change (e.g. flush the close
frame before aborting), which this task forbids; it is recorded here for Claude. The proof's load does not reach that
concurrency level by itself.

## 4. Proof

`--write` ran five times, each immediately after a full equality pass, because both manifests pin the driver/checker
source hashes: once after the `Program.cs`/`check.py` fix, three times while settling the third control's anchor (each
preceded by a full equality pass), once for `Peer.cs`, and it also records the control's receipt
(`negativeControls`). **No golden changed in any `--write`** —
after every run `git status` listed the two manifests only, and the manifest diffs contain only those hashes plus the
`attempt-charged-twice` entry; all 36 fixture (script+golden) hashes in
`tests/Allegiance.Server.Rust.Tests/fixtures/ws-upgrade/manifest.json` are unchanged, as are the peer fixtures.

20 consecutive strict `python3 tools/rs-ws-oracle/check.py` runs (build included, as the gate runs it), 18:30:23
through 19:47:12, all 20 exit 0: runs 11-20 ran alongside a bounded parallel load of the oracle itself — 3 concurrent
workers (`xargs -P 3`) replaying the real C#+Rust `accept-basic` pair 2400 times (~250 s, ended by itself). Logs:
`.scratch/rs-f08/strict-NN.log`, summary `.scratch/rs-f08/proof-summary.txt`, script `.scratch/rs-f08/run-proof.sh`.
The mutant builds run with `CARGO_HOME=.scratch/cargo-home` (kept locally, git-ignored: `check.py` compiles the mutants
offline).

| Run | Exit | Window (UTC-5) | loadavg 1/5/15 | Oracle load |
|---|---|---|---|---|
| 01 | 0 | 18:30:23-18:33:21 | 34.34 27.64 21.24 | no |
| 02 | 0 | 18:33:21-18:36:03 | 23.57 26.78 21.98 | no |
| 03 | 0 | 18:36:03-18:38:47 | 12.06 21.48 20.81 | no |
| 04 | 0 | 18:38:47-18:41:19 | 17.08 20.20 20.43 | no |
| 05 | 0 | 18:41:19-18:43:51 | 13.35 16.91 19.10 | no |
| 06 | 0 | 18:43:51-18:46:25 | 10.47 14.83 18.00 | no |
| 07 | 0 | 18:46:25-18:49:07 | 14.59 15.98 18.00 | no |
| 08 | 0 | 18:49:07-18:51:48 | 10.95 13.90 16.89 | no |
| 09 | 0 | 18:51:48-18:54:25 | 16.69 14.88 16.78 | no |
| 10 | 0 | 18:54:25-18:56:56 | 18.65 14.94 16.41 | no |
| 11 | 0 | 18:56:56-19:02:00 | 9.69 14.86 16.30 | yes, 3 workers |
| 12 | 0 | 19:02:00-19:06:47 | 15.50 15.75 16.28 | yes, 3 workers |
| 13 | 0 | 19:06:47-19:11:39 | 21.87 19.03 17.50 | yes, 3 workers |
| 14 | 0 | 19:11:39-19:17:22 | 30.36 29.35 22.76 | yes, 3 workers |
| 15 | 0 | 19:17:22-19:23:04 | 36.25 32.94 26.27 | yes, 3 workers |
| 16 | 0 | 19:23:04-19:28:08 | 15.74 21.87 23.26 | yes, 3 workers |
| 17 | 0 | 19:28:08-19:33:08 | 14.33 19.73 22.22 | yes, 3 workers |
| 18 | 0 | 19:33:08-19:37:43 | 10.76 16.00 20.15 | yes, 3 workers |
| 19 | 0 | 19:37:43-19:42:20 | 11.11 13.42 18.03 | yes, 3 workers |
| 20 | 0 | 19:42:20-19:47:12 | 14.14 14.70 17.34 | yes, 3 workers |

All 20 runs printed `H30 independent WebSocket upgrade oracle clean` and
`H31 independent WebSocket framing/queue oracle clean`, with all five compiled negative controls caught.

## 5. Ledger, glossary, flake ledger

- `docs/plans/rust-server/ledger/changes.csv`: two `PENDING` rows, owner (7th field) `RS-F08` on both (the substance row and
  the classifier's audit row), LF only, 727 rows all with 11 fields (Python `csv`), 0 CR. The audit row is
  `classify_changes.py --from base/rs-f08 --to WORKTREE --audit-clean`'s output ("no watched path changed (10 file(s)
  outside the watched set)") with the owner set to `RS-F08`, as the brief requires.
- `GLOSSARY.md`: one additive bullet, *WebSocket oracle counter sync (RS-F08)*, after RS-H31;
  `python3 tools/check-glossary-links.py` → OK (1949 distinct paths).
- `docs/TEST_FLAKES.md`: the RS-H39 entry is marked **resolved by RS-F08** with the traced confirmation (history kept), and
  a new additive entry records the RS-H31 peer `recv` sampling flake found by the proof, its harness fix and the residual
  production race.

## Verification

| Gate | Command | Result |
|---|---|---|
| Oracle build | `dotnet build tools/rs-ws-oracle/rs-ws-oracle.csproj -p:NuGetAudit=false --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` | Build succeeded, 0 warnings, 0 errors (also rebuilt inside all 20 proof runs) |
| Strict oracle (item 4) | `python3 tools/rs-ws-oracle/check.py` | 20/20 exit 0 (table above) |
| Negative controls | inside `check.py` | 3 upgrade + 2 peer compiled mutants, each caught on a named field |
| Recorded values | 18 upgrade + 18 peer scripts | C#==Rust==golden every run; no golden file modified (`git status`) |
| Ledger | Python `csv` audit | 727 rows, 11 fields each, owner `RS-F08` on both new rows, 0 CR |
| Glossary links | `python3 tools/check-glossary-links.py` | OK |

## Not done / deviations (stated plainly)

- `tools/build-tools.sh` and a whole-solution build were **not** run: no `src/`, `tests/` or solution project changed (only
  `tools/rs-ws-oracle/`, docs and GLOSSARY), the oracle project builds 0/0, and `check.py` rebuilds it and compiles three
  Rust mutants in every proof run. The 3 h cap was already tight with the 20-run proof; the lane light gate's
  `build-tools.sh` would add ~70 unrelated tool builds on a loaded host.
- A whole-solution `dotnet build` was likewise skipped for the same reason.
- `python3 tools/rs-oracle/classify_changes.py --check` exits 1 on a **pre-existing** row (`f88420d6...`, 7 days old,
  "no watched path changed (17 file(s) ...)"); the two RS-F08 rows are `PENDING` and the checker skips undatable commits.
- The peer suite's residual production race (protocol-error abort vs Kestrel's queued close frame, 3 of 84 pairs at 6-way
  peer concurrency) is **not fixed**: it needs a production change, which the brief forbids. Recorded for Claude above.
