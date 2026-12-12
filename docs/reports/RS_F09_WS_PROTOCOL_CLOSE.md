# RS-F09 — the C# WebSocket transport drops its 1002 close frame on protocol errors

- Task: RS-F09, Pi lane. Base: `base/rs-f09` = `bc35723db RS-F08: rs-ws-oracle event-based sync points (counter-snapshot
  race)` (quoted from `git log --oneline -1 base/rs-f09`).
- Worktree `wt-rs-f09`, branch `hermes/rs-f09`; changes left uncommitted in the working tree. No commit, no push, no
  `git stash`; `src/Allegiance.Server.Rust/` and `tools/rs-ws-oracle/*.cs|*.py` untouched.
- Start: 2026-12-11T23:07:56-05:00. End: 2026-12-12T01:38:00-05:00 (2 h 30 min, under the 3 h cap).
- Scope: `src/Allegiance.Server/Transport/WebSocketServerTransport.cs` (fix), one regression test under
  `tests/Allegiance.Core.Tests/Transport/`, the two ws-oracle manifests through `check.py --write`, additive ledger/
  glossary/flake rows and this report. No dependency added; no golden, no recorded value changed.

## Brief items

| Item | State | Actual run evidence |
|---|---|---|
| 1. Reproduce the C# frame drop with bounded-parallel replays and name the teardown path with `file:line`; confirm/refute the RS-F08 hypothesis | done | Reproduced in `.scratch/rs-f09/trace-*.log` runs: base transport **267/800** replays lost the frame under an 8-way probe and the same script under `xargs`-style 8-way `dotnet … peer` replay; the teardown is Kestrel's request-end `Http1OutputProducer.Dispose()` → `_pipeWriter.Abort()`, **not** the transport's `Close` → `Abort` (disabling that abort left the loss: 24/400). Hypothesis refuted in its named path, confirmed in its shape (§1). |
| 2. Fix: 1002 reaches the wire before teardown on every protocol-error path, bounded by the existing close/send timeout; no other reason/counter/`OnPeerLeft` change; race-free explanation | done | `WebSocketServerTransport.cs`: the handler now defers the hard teardown until the peer ends the connection (`AwaitPeerClose`, bounded by `min(2 s, sendTimeoutSeconds)` = the existing flush deadline). Probe after the fix: **800/800** frames delivered (was 267/800). Other reasons and the transport-owned `Close(ProtocolError)` paths keep aborting immediately (goldens pin "no frame" there). §2. |
| 3. Regression test under `tests/Allegiance.Core.Tests/Transport/`; 20× bounded-parallel loop passes on the fix and fails ≥1× reverted | done | `RSF09WebSocketProtocolCloseTests`: fix **20/20 pass** (`.scratch/rs-f09/test-20x.log`, 127–172 ms each); reverted (base source, rebuilt) **6/6 fail**, the failure naming `20/24 connections ended without the 1002 close frame` (`.scratch/rs-f09/test-reverted.log`, `-detail.log`). |
| 4. `check.py --write` once (manifest repin only), then 20 consecutive strict runs, ≥10 beside a bounded parallel C# peer-replay load, all exit 0; plus 24-per-side isolation replay (C# 0/24, Rust 0/24) | done | `--write` changed the two ws manifests only (`git diff --stat`: 2 files, one hash line each; no golden). Strict: **20/20 exit 0**, runs 11–20 beside 4 concurrent C# peer replays. Isolation after the fix: C# **0/24** differs, Rust **0/24** differs. §4. |
| 5. Repin every other oracle/manifest that pins the file; leave the frozen manifest alone and say so | done | `ws-peer/manifest.json` and `ws-upgrade/manifest.json` repinned by `check.py --write` (both strict checks pass inside all 20 runs). `tools/rs-oracle/manifest/manifest.json` **intentionally unchanged** (RS-H01 frozen digest set at oracle SHA `85ec8623`); `docs/plans/rust-server/rs2/{source-citations.csv,surface-inventory.json}` are the same RS-H01 receipt, not live pins (§5). |
| 6. Ledger rows (`--from base/rs-f09 --to WORKTREE --audit-clean`, `PENDING`, owner `RS-F09` on every row, LF, 11 fields), additive glossary bullet, `TEST_FLAKES.md` entry marked resolved by RS-F09 | done | `changes.csv`: 2 rows, 737 total, every row 11 fields (Python `csv`), 0 CR, owner `RS-F09` on both (substance + the non-watched audit row; the classifier itself emits only the watched-path row because the transport change is a watched path). Glossary bullet + flake entry (§6). |

## 1. Reproduction and the real teardown path

### Reproduction (base transport, before the fix)

`frame-violations` is the script that fails in the gate; steps 6 (connection 2) and 18 (connection 5) are the `recv`
rows whose `outcome` flips from `read` to `closed`.

- A raw-TCP probe driving the real `WebSocketServerTransport` in-process (`.scratch/rs-f09/probe/`, scratch only) with
  8 concurrent connections, the exact oracle bytes (`09 80 12 34 56 78`, then the oracle's 25 ms window): **26/400,
  34/400, 32/400** misses across runs at load 9–41. A python client against the same server also missed
  (**31/400**, `ConnectionResetError`, zero bytes), so the loss is server-side, not a .NET-client read artifact.
- The same script through the real oracle binary, 8 concurrent `dotnet tools/rs-ws-oracle/bin/Debug/net10.0/
  rs-ws-oracle.dll peer frame-violations.script.json` runs each compared byte-for-byte with the golden, showed the
  same `[18].outcome` `read`→`closed` divergence; with the base transport and the probe rebuilt from it the miss rate
  reached **267/800**.
- Every miss has `wire=` (zero bytes) and the client sees the reset/EOF: the frame never reached the peer.

### Instrumented teardown (temporary `RSF09_TRACE`, removed)

Traces in `.scratch/rs-f09/trace-400*.log` (400 connections, 8-way):

```text
rsf09 … readloop-exit id=3 ex=WebSocketException state=Aborted close=
rsf09 … close id=2 reason=ReadErrorOrEof flush=False state=Aborted close=
rsf09 … aborted id=2 state=Aborted
```

`ManagedWebSocket.CloseWithReceiveErrorAndThrowAsync` (runtime source,
`System.Net.WebSockets/ManagedWebSocket.cs`) writes and flushes the RFC 6455 `1002` close frame, then throws
`WebSocketException(ExceptionFaulted)`; the transport's `catch` is silent and the handler's `finally` tears down. The
state at the catch is `Aborted` because the runtime's own receive catch calls `OnAborted()`, so the state does not say
whether a frame is pending.

What actually discards the frame is **Kestrel's request-end teardown**, not the transport's `Abort()`:

- `Http1Connection.OnRequestProcessingEnded` (`aspnetcore main`, `src/Servers/Kestrel/Core/src/Internal/Http/
  Http1Connection.cs:116-132`) runs when the handler returns and calls `_http1Output.Dispose()`.
- `Http1OutputProducer.Dispose` (`…/Http1OutputProducer.cs:416-444`) calls `_pipeWriter.Abort()` on the transport output
  pipe; anything Kestrel's send loop has not written yet is dropped.

Evidence that the transport's `Close` → `peer.Socket.Abort()` (`WebSocketServerTransport.cs:317-318` after this change)
is *not* the cause: with that call skipped (temporary env gate) the loss persisted at **24/400**. Evidence that no
flush in the Kestrel path can order it: an explicit flush of the transport output pipe (`IConnectionTransportFeature`)
gave **46/400**, completing that pipe **38/400**, and `IHttpResponseBodyFeature.CompleteAsync()` **92/400** — all still
lossy. A 1 ms stay of the handler before returning gave **0/400**, i.e. the frame is queued and only the teardown order
is wrong. The RS-F08 §3b hypothesis is therefore **refuted in its named path** (`Close` → `Socket.Abort()`) and
**confirmed in shape**: a teardown path aborts the socket-side output before the queued frame is on the wire.

## 2. The fix

`src/Allegiance.Server/Transport/WebSocketServerTransport.cs` (37 insertions, 3 deletions):

- `ReadLoop`'s catch marks the peer when the runtime rejected a frame itself
  (`WebSocketException { WebSocketErrorCode: WebSocketError.Faulted }` → `peer.ProtocolClosePending`). Nothing else
  changes there.
- `Close` still sets `Closed`, closes the queue, applies the reason (including the flush→`Shutdown` rewrite), counts
  `DisconnectReason` once and records the egress cause — exactly as before — but for that marked peer it returns
  without `peer.Socket.Abort()`, so the handler keeps the request alive.
- `HandleRequest`'s finally, after `Close`, awaits `AwaitPeerClose(peer, context.RequestAborted)` and only then drains
  the writer/monitor and calls `OnPeerLeft` in the existing order.
- `AwaitPeerClose` waits for the peer's end of stream (`RequestAborted`, which Kestrel cancels when the peer's
  connection ends) and then aborts; the wait is bounded by `min(2 s, sendTimeoutSeconds)`, the same close deadline the
  flush path uses (`WebSocketServerTransport.cs:337`), so a dead peer cannot hold the connection.

Transport-owned protocol errors (`Close(peer, ProtocolError)` for a text message, fragment count/cap or a fragment
deadline) are *not* marked: they are silent refusals in the recorded contract (`frames: []` in `fragment-count`,
`authenticated-cap`, `frame-violations` step 3) and keep aborting immediately. The brief's "1002 must reach the wire"
therefore applies to the paths that actually write one: the runtime-detected violations. `frame-violations` steps 2–5
(and the other managed-stack scripts) are the ones whose goldens already expect the frame.

### Why the fix is race-free, not just less likely

The frame and the teardown are ordered by an event, not by a sleep or a probability:

1. The handler's return is the only trigger of the abort that discards output (`Http1OutputProducer.Dispose` →
   `_pipeWriter.Abort()`, above). While the handler is alive, Kestrel's send loop owns the pipe.
2. The handler now returns only after `RequestAborted` fires — i.e. after the peer's TCP session ends (FIN/RST). A
   peer that follows RFC 6455 §7.1.1/FIN ordering ends the connection only after it has read the server's close frame,
   so teardown cannot overtake the frame on a connection whose outcome is observable. For a peer that never reads at
   all, the same teardown is bounded by the close deadline; nobody observes the frame there.
3. Nothing is timed: the wait completes on the peer event, and the deadline is only the dead-peer fail-safe the brief
   asks for. Probe: 800/800 vs 267/800 base; regression test 20/20 vs 0/24-frames reverted.

No other disconnect reason behaves differently: the wait is entered only for `Faulted`, the disconnect counter is
still taken once in `Close` (`ProtocolError` for the transport's own refusals, `ReadErrorOrEof` for the managed-stack
ones, as every golden records), and `OnPeerLeft` is still the last callback.

## 3. Regression test

`tests/Allegiance.Core.Tests/Transport/RSF09WebSocketProtocolCloseTests.cs`: 24 connections, 8-way bounded parallel,
each sends the oracle's fragmented-control violation on a real loopback socket and must read a complete `opcode 8,
payload 03ea` frame before the stream ends (a client that waits for EOF would wait for the close deadline instead).

| Source | Runs | Result |
|---|---|---|
| fix | 20 | **20/20 pass**, 127–172 ms each (`.scratch/rs-f09/test-20x.log`) |
| reverted (`git show base/rs-f09:…` restored, rebuilt) | 6 | **6/6 fail**; message `20/24 connections ended without the 1002 close frame: #0 eof=False wire=; …` (`.scratch/rs-f09/test-reverted.log`, `.scratch/rs-f09/test-reverted-detail.log`) |

## 4. Oracle proof

`python3 tools/rs-ws-oracle/check.py --write` (23:54:01) exited 0 and printed both clean banners plus the five compiled
negative controls. `git status --short` then listed only:

```text
 M src/Allegiance.Server/Transport/WebSocketServerTransport.cs
 M tests/Allegiance.Server.Rust.Tests/fixtures/ws-peer/manifest.json
 M tests/Allegiance.Server.Rust.Tests/fixtures/ws-upgrade/manifest.json
?? tests/Allegiance.Core.Tests/Transport/RSF09WebSocketProtocolCloseTests.cs
```

`git diff --stat` for the fixtures: 2 files changed, 1 line each — the transport source hash
`e3e1d017…` → `75e6d814…`. **No golden file changed** (all 18 peer + 18 upgrade script/golden hashes identical).

20 consecutive strict runs, each rebuilding the oracle driver and the Rust examples (`check.py`, no `--no-build`), all
`exit=0`, both clean banners and all five compiled negative controls present (`clean-lines=2`). Runs 11–20 ran beside
the bounded load: 4 concurrent loops of `dotnet … rs-ws-oracle.dll peer frame-violations.script.json` (real loopback
replays, no busy loop), stopped when each run ended. Times are the worktree's local clock (UTC-5); load is
`/proc/loadavg` at run start.

| Run | Exit | Window | loadavg 1 min | C# peer-replay load |
|---|---|---|---|---|
| 01 | 0 | 23:57:36-00:00:37 | 23.26 | no |
| 02 | 0 | 00:00:37-00:03:48 | 11.05 | no |
| 03 | 0 | 00:03:48-00:06:49 | 16.98 | no |
| 04 | 0 | 00:06:49-00:09:29 | 19.40 | no |
| 05 | 0 | 00:09:29-00:12:08 | 16.87 | no |
| 06 | 0 | 00:12:08-00:14:33 | 11.30 | no |
| 07 | 0 | 00:14:33-00:16:56 | 10.55 | no |
| 08 | 0 | 00:16:56-00:19:26 | 7.76 | no |
| 09 | 0 | 00:19:26-00:22:19 | 13.51 | no |
| 10 | 0 | 00:22:19-00:25:21 | 16.75 | no |
| 11 | 0 | 00:25:21-00:28:20 | 14.87 | yes, 4 workers |
| 12 | 0 | 00:28:21-00:31:04 | 17.21 | yes, 4 workers |
| 13 | 0 | 00:31:05-00:33:46 | 12.93 | yes, 4 workers |
| 14 | 0 | 00:33:47-00:36:32 | 10.46 | yes, 4 workers |
| 15 | 0 | 00:36:33-00:39:34 | 10.42 | yes, 4 workers |
| 16 | 0 | 00:39:34-00:42:25 | 15.13 | yes, 4 workers |
| 17 | 0 | 00:42:25-00:45:16 | 16.22 | yes, 4 workers |
| 18 | 0 | 00:45:17-00:48:16 | 18.00 | yes, 4 workers |
| 19 | 0 | 00:48:16-00:51:08 | 10.29 | yes, 4 workers |
| 20 | 0 | 00:51:09-00:53:58 | 14.92 | yes, 4 workers |

All 20 printed `H30 independent WebSocket upgrade oracle clean` and `H31 independent WebSocket framing/queue oracle
clean`; every script (18 upgrade + 18 peer) was C# == Rust == golden in every run, and no recorded value changed.

Isolation replay after the fix (24 runs per side, 4-way parallel, each dump compared byte for byte with the golden,
`.scratch/rs-f09/replay-fix/`): **C# 24/24 byte-equal (0 differ), Rust 24/24 byte-equal (0 differ)**. Before the fix
the same C# replay diverged at `[18].outcome` (`read`→`closed`) as in §1.

## 5. Pins

- `tests/Allegiance.Server.Rust.Tests/fixtures/ws-peer/manifest.json` and `…/ws-upgrade/manifest.json` pin this file;
  both were repinned through `check.py --write`, and the strict check of both passes in every proof run (the peer
  manifest's own check is the last phase of `check.py`).
- `tools/rs-oracle/manifest/manifest.json` **intentionally unchanged**: it is RS-H01's frozen digest set at oracle SHA
  `85ec8623`, not a live pin. It still records the base hash `e3e1d017…` for this file.
- `docs/plans/rust-server/rs2/source-citations.csv` and `…/surface-inventory.json` are the same RS-H01 receipt
  (`build_manifest.py --sha 85ec8623`, area hashes/counts at that commit), not live pins; they were left unchanged and
  no tool has a `--write` that updates them against the live tree.
- No other manifest/golden pins the path (`tools/rs-oracle/tapes/SITES.md` and `docs/parity/*.csv` cite line numbers in
  prose only; `tests/Allegiance.ClientCore.Tests/P1116OfflineSkirmishTests.cs` lists the file name, not a hash).

## 6. Ledger, glossary, flake ledger

- `docs/plans/rust-server/ledger/changes.csv`: 2 `PENDING` rows, owner (7th field) `RS-F09` on both — the classifier's
  watched-path row for the transport (`classify_changes.py --from base/rs-f09 --to WORKTREE --audit-clean`, classified)
  and the audit row for the files outside the watched set. 737 rows, every row 11 fields (Python `csv`), 0 CR.
- `GLOSSARY.md`: one additive bullet, *WebSocket 1002 close-frame teardown (RS-F09)*, after RS-F08;
  `tools/check-glossary-links.py` OK.
- `docs/TEST_FLAKES.md`: new entry *RS-F09 — WebSocket protocol-error close frame dropped by the request-end teardown*,
  marked resolved by RS-F09, with the reproduction and proof pointers.

## Verification

| Gate | Command | Result |
|---|---|---|
| Solution build | `dotnet build AllegianceCore.slnx -p:NuGetAudit=false --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false` | Build succeeded, **0 Warning(s), 0 Error(s)** (52.9 s) |
| AOT publish (server changed) | `dotnet publish src/Allegiance.Server/Allegiance.Server.csproj -c Release -r linux-x64 --self-contained -p:PublishAot=true -o .scratch/rs-f09/aot` | Publish succeeded; `IL2026/IL3050` count **0** |
| Transport tests (brief) | `dotnet test tests/Allegiance.Core.Tests --filter FullyQualifiedName~Transport` | **435/435 passed**, 0 failed (1 m 44 s, `.scratch/rs-f09/transport-filter.log`) |
| New regression test ×20 | `dotnet test … --filter FullyQualifiedName~RSF09` (built once, `--no-build` loop) | **20/20 pass** on the fix; **6/6 fail** reverted (§3) |
| Oracle strict ×20 | `python3 tools/rs-ws-oracle/check.py` (18 upgrade + 18 peer scripts, 5 compiled controls) | **20/20 exit 0** (§4) |
| Isolation replay | 24 per side, 4-way, byte-for-byte vs golden | C# **0/24** differ, Rust **0/24** differ |
| `tools/build-tools.sh` | `bash tools/build-tools.sh` | 215/219 built; 4 fail on **pre-existing** `NU1903` (NuGet audit: `Microsoft.Extensions.Validation 10.0.10`, added by P1131, untouched here) — those 4 build 0/0 with `-p:NuGetAudit=false` |
| Fast tier | `tools/run-tests.sh --tier fast --no-build` (after the solution build with `-p:NuGetAudit=false`; the runner's own build step stops on the same pre-existing `NU1903`) | **red, pre-existing only**: 17,690 executed, 17,685 passed; the new `RSF09` test passed in the sweep (65 ms). Failing cases are all ledgered host conditions, re-run alone 3× here: `P477E2eMiningRateDevLiveTests.Completing_dev_145_raises_real_mining_accrual` **3/3 pass** (load flake, `docs/TEST_FLAKES.md` 2026-10-28), `P1091HudOverlapTests…` Classic+Modern **failed 3/3** (software-GL hash pair, RS-H69E/P1096 ledger), `ThreePeerSeededSessionTests.SeedThreePeers_TwoSameSide_OneCrossSide_DeterministicVisibility` **2 pass / 1 fail** (ledgered logon-drain flake), `JetTargetLockTests.Draw_with_a_locked_leading_ordered_target_allocates_nothing` passed alone 3/3 (ledgered allocation case); 6 timing overruns (13.2–21.8 s vs the 13.03 s calibrated limit), the same timing family RS-H69E recorded. `summary.json` at `TestResults/tiers-20261212T062318.135352Z/fast/summary.json`, log `.scratch/rs-f09/fast-tier.log`, isolation `.scratch/rs-f09/fast-isolation.log` |


## Not done / deviations

- `tools/build-tools.sh` fails 4 of 219 projects on a **pre-existing** NuGet-audit error (`NU1903`,
  `Microsoft.Extensions.Validation 10.0.10`, introduced by P1131 in `src/Allegiance.ClientCore.Game.Browser` /
  `Allegiance.ClientCore.Browser` + the browser tests), unrelated to this change; the same audit makes the
  `run-tests.sh` build step stop, so the tier run used `--no-build` after a `-p:NuGetAudit=false` solution build (the
  property the brief allows). All four projects build 0/0 with the audit off.
- No test other than the new one was touched; any failed case in the fast tier is recorded with its own status and, if
  it is a known flake, named from `docs/TEST_FLAKES.md`.
- The two RS-H01 receipts (`tools/rs-oracle/manifest/manifest.json`, `rs2/*`) were not regenerated (fixed oracle SHA;
  §5).
- Peers that violate the protocol and then never close keep the connection for up to `min(2 s, sendTimeoutSeconds)`
  instead of aborting instantly; that is the bounded fail-safe the brief asks for, and it applies only to the
  runtime-detected violations.
