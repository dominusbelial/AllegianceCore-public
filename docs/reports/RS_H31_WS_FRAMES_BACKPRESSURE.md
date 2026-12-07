# RS-H31 — WebSocket frames and backpressure (receive assembly, send queue, close)

Hermes lane; base `e24ddc87`; frozen C# oracle `85ec8623`. No commits, pushes or
stashes; changes remain in the working tree. Report file created at
**2026-12-07T02:44:24Z**; workstream clocks below are `date -u` bounds, not
sequential durations (streams overlap).

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Receive (`net/ws_peer`) | done | 2026-12-07T02:44:24Z | 2026-12-07T04:06:05Z | `src/Allegiance.Server.Rust/src/net/ws_peer.rs`; 11 socket tests in `tests/Allegiance.Server.Rust.Tests/ws_peer.rs`; alloc proof `ws_peer_alloc.rs` (0 requests) |
| 2. Send queue (`WebSocketSendQueue` model) | done | 2026-12-07T02:52:00Z | 2026-12-07T04:06:05Z | same module (`SendQueue`, `QueueReceipts`); `replace-pending`/`replace-inflight`/`queue-shed`/`queue-hard-cap`/`guaranteed-age` goldens |
| 3. Scripted differential | done | 2026-12-07T03:00:00Z | 2026-12-07T04:26:00Z | `python3 tools/rs-ws-oracle/check.py --write`: 16 scripts / 120 rows byte-equal, transcript below |
| 4. Unchanged client logon | done | 2026-12-07T03:10:00Z | 2026-12-07T03:32:54Z | `unchanged C# WebSocketTransport: LOGONREQ 1166 B -> LOGONACK 33 B byte-equal`; manifest `unchangedClient` block |
| 5. Negative controls | done | 2026-12-07T03:20:00Z | 2026-12-07T04:26:00Z | two compiled mutants named (`inflight-replaceable` → `[3].receipts.queuedEntries`, `fragment-deadline-idle` → `[3].outcome`), transcript below |
| 6. Performance note | done | 2026-12-07T03:45:00Z | 2026-12-07T04:03:06Z | `docs/reports/RS_H31_WS_PERFORMANCE.json`; 1 peer and 256 peers, Rust vs C# |
| 7. Ledger and glossary | done | 2026-12-07T04:00:00Z | 2026-12-07T04:12:00Z | glossary bullet; 10 `changes.csv` rows owner RS-H31 with `PENDING`; parity `docs/parity/rs-h31-ws-peer.csv` |
| Verification | done | 2026-12-07T04:05:00Z | 2026-12-07T04:29:12Z | table below (fmt, clippy, tests 3×, dotnet, tools, all oracle checks) |

## What landed

`src/Allegiance.Server.Rust/src/net/ws_peer.rs` is the post-upgrade half of
`WebSocketServerTransport.cs:189-307` (`ReadLoop`, `WriteLoop`, `MonitorPeer`,
`Close`) plus `WebSocketSendQueue.cs:5-75`:

- **Receive.** Masked client frames only, FIN/continuation, binary-only messages,
  ping/pong answered immediately outside the queue, close frames recorded with
  their code and retired without a server frame. Assembly rents one staging buffer
  and one assembly buffer per peer from a per-peer pool (`RECEIVE_CHUNK` = 4 KiB
  reads), so a declared length is never allocated (`WebSocketServerTransport.cs:190-196`)
  and a cap-sized final fragment fits (one overflow byte, `:212`).
- **Caps and deadlines.** Pre-logon cap (`preLogonMaxMessageBytes`) until the peer
  authenticates, then `min(inboundMessageCap, serverInboundMaxFrame)`
  (`:197-198,224`). While no fragment is in progress the idle timeout applies; inside
  a message `min(fragmentProgressTimeout, messageTimeout - elapsed)` (`:203-205`),
  and the deadline cause is `fragment` or `idle` exactly (`:205,221`).
- **Refusals.** A text message ends the peer with `ProtocolError` and no frame; a
  continuation without a start, a reserved opcode, an RSV bit or a fragmented
  control frame is a managed-stack violation: one `1002` close frame, then
  `ReadErrorOrEof` (`:223-225`). Fragment count (`maxFragments`) and declared
  length are checked in C#'s order.
- **Send queue.** FIFO, key 0 always ordered and guaranteed; a keyed frame still
  queued is replaced in place with its age preserved (`EgressEvent.Coalesced`), a
  frame already taken is out of the keyed index so a later one appends
  (`WebSocketSendQueue.cs:11-44`). Byte/entry caps shed only non-guaranteed unsent
  entries oldest-first; a guaranteed flood over a cap retires the peer with
  `QueueHardCap` (`:27-38`). Guaranteed age is sampled from the oldest guaranteed
  `Since` (`:61-70`) and expiry retires with `NoWriteProgress`.
- **Close.** Flush-then-close drains the queue, writes one `NormalClosure` (1000)
  frame and is not egress accounting (C# `CloseOutputAsync(NormalClosure, "")` at
  `:256` is outside `_written`, `:265`); the peer retires at
  `Stop.CancelAfter(min(2 s, sendTimeout))`. Cancellation clears the queue and
  releases the pooled buffers.
- **Receipts.** `QueueReceipts` carries the same counters/high-water as C#
  (`ordered`, `stream`, `queuedBytes`, `queueBytesHighWater`, `queuedEntries`,
  `queueEntriesHighWater`, `coalesced[4]`, `shed[4]`, `drops`, `droppedBytes`,
  `disconnects`) so the differential compares them field for field.

`src/Allegiance.Server.Rust/src/net/ws_upgrade.rs` gained three additive items so
the upgrade owner can hand its socket over without dropping the admission charges:
`Upgraded`, `Server::detach(token)` and `Server::release_upgraded(&mut Upgraded)`.
`net.rs` gained `pub mod ws_peer;` (the module index is never pinned in a manifest).

Decision order, receive: closed state → deadlines (idle/fragment/message) →
pre-logon authentication expiry → close frame → non-binary/fragment count/length
cap → delivery. Send: closed/flush state → flush deadline → shed/coalesce/caps →
in-flight completion → take next → write.

## Scripted differential (item 3)

`tools/rs-ws-oracle/check.py` regenerates every script twice — once through the
unchanged production `WebSocketServerTransport` + `WebSocketSendQueue` and once
through `ws_peer` over real loopback sockets — and compares canonical JSON rows
byte for byte. Scripts are byte-split at arbitrary points; each row carries
delivered messages, outbound frames, queue receipts, close code/reason and
deadline outcomes. The 16 scripts cover fragmented input, oversize message, slow
fragment deadline, whole-message deadline, ping/pong during a fragmented message,
pending vs in-flight keyed replace, guaranteed age expiry, close after flush, peer
close, cancel and the five frame violations.

Run (`python3 tools/rs-ws-oracle/check.py --write`, exit 0):

```text
Waiting for shared .NET test lock (peer)
authenticated-cap.script: 5 rows byte-equal
cancel.script: 6 rows byte-equal
flush-close.script: 8 rows byte-equal
fragment-count.script: 6 rows byte-equal
fragment-deadline.script: 5 rows byte-equal
fragments-ping-pong.script: 6 rows byte-equal
frame-violations.script: 20 rows byte-equal
guaranteed-age.script: 8 rows byte-equal
message-deadline.script: 5 rows byte-equal
peer-close.script: 4 rows byte-equal
ping-dribble-fragments.script: 8 rows byte-equal
prelogon-boundary.script: 6 rows byte-equal
queue-hard-cap.script: 7 rows byte-equal
queue-shed.script: 9 rows byte-equal
replace-inflight.script: 8 rows byte-equal
replace-pending.script: 9 rows byte-equal
H31 independent WebSocket framing/queue oracle clean
```

16 scripts, 120 canonical rows, every row byte-equal (the written goldens are in
`tests/Allegiance.Server.Rust.Tests/fixtures/ws-peer/`). The same run re-checks
the RS-H30 upgrade suite unchanged: 18 scripts, all byte-equal, H30 clean.

## Unchanged client logon (item 4)

The unchanged C# `Allegiance.Core.Transport.WebSocketTransport` client connects
through the RS-H30 upgrade, sends a real `LOGONREQ` and reads the Rust-built
`LOGONACK` through the Rust send queue; the oracle runs the same client against the
production C# server and compares both the server receipts and the client bytes.

Run output (same `check.py` run):

```text
unchanged C# WebSocketTransport: LOGONREQ 1166 B -> LOGONACK 33 B byte-equal (120 scripted rows)
```

The manifest records the decoded client result and the reply bytes:
`requestBytes: 1166`, `replyBytes: 33`,
`replyHex: 2100020014000d004e61bc002a0001000700000072732d6833312d70696c6f7400`,
decoded `{fmid: 2, characterName: "rs-h31-pilot", timeServer: 12345678, shipId: 42,
fValidated: true, fRetry: false, cookie: 7}` (`fixtures/ws-peer/manifest.json`,
`unchangedClient`).

## Negative controls (item 5)

Two compiled mutants in disposable scratch crate copies (the RS-H30 pattern):

| Control | Anchor | Mutation | Caught at |
| --- | --- | --- | --- |
| `inflight-replaceable` | `self.inflight = Some(frame);` in `SendQueue::take` | re-indexes a taken frame as a replaceable ghost | `replace-inflight` step 3 (`hold`), field `[3].receipts.queuedEntries` |
| `fragment-deadline-idle` | the fragment deadline arm in `Peer::receive_turn` | uses the idle timeout inside a fragment | `fragment-deadline` step 3 (`recv`), field `[3].outcome` |

Run output (same `check.py` run):

```text
negative control inflight-replaceable: replace-inflight {'step': 3, 'connection': 1, 'op': 'hold'} field [3].receipts.queuedEntries
negative control fragment-deadline-idle: fragment-deadline {'step': 3, 'connection': 1, 'op': 'recv'} field [3].outcome
```

Each mutant is a real source edit in a scratch copy (`mutant_crate`/`peer_mutant_crate`
copy `src` + `examples`, drop the workspace and dev-only members, apply the anchor
replacement, and build the example offline); the run is failed if the mutant output
does not DIFF from the golden at the named step and field, or if it diffs anywhere
else first.

## Performance note (item 6)

Report-only; same region on both sides — one masked 512-byte frame in
(parse/assemble/deliver) plus one 512-byte reply out (queue/write) over loopback,
round robin. Medians of 3 samples, `DOTNET_TieredCompilation=0`, Rust release
build. `tools/rs-ws-oracle/bench_peer.py` → `docs/reports/RS_H31_WS_PERFORMANCE.json`.

| Peers | Messages | Rust median | Rust p99 | C# median | C# p99 | C# managed bytes/message |
| --- | --- | --- | --- | --- | --- | --- |
| 1 | 4,000 | 2,735 ns | 3,858 ns | 8,786 ns | 13,506 ns | 1,744 |
| 256 | 51,200 | 3,005 ns | 4,498 ns | 9,318 ns | 13,806 ns | 1,744 |

Rust steady-state allocation requests in the same region are **0** (asserted by
`ws_peer_alloc`, which also runs a sensitivity control that must allocate); the C#
figure is `GC.GetTotalAllocatedBytes` over the timed loop per message. These are
loopback round trips, not a speed threshold and not a production claim.

## Verification

| Check | Result |
| --- | --- |
| `cargo fmt --all -- --check` | pass |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | pass (0 warnings) |
| `cargo test --workspace --locked`, 3× with `TMPDIR=/tmp` | **225 passed / 0 failed** each run, 43 suites, 3/3 |
| `ws_peer` socket tests 3× alone | 11/11 each run |
| `ws_peer_alloc` allocation proof | 1/1 (0 requests in the warmed region) |
| Crate lib unit tests (`cargo test --lib`, includes the 14 in `ws_peer.rs`) | 44/44 |
| `cargo deny --locked check` | unavailable (`cargo-deny` is not installed); no dependency, feature or lockfile change |
| `dotnet build AllegianceCore.slnx` (`-p:NuGetAudit=false`) | 0 warnings / 0 errors |
| `tools/build-tools.sh` | green |
| Bundle / IGC H18–H24 / CVH / schema / H25 / H26 / H27 / H28 / H30 checks | pass: bundle 908 vectors / 19 payload files; IGC H22 794 streams, H24 9 scripts; CVH OK (skipped=2); schema 4 files; H25 loopback; H26 ingress; H27 output/mux; H28 91 scripts / 614 steps; H30 upgrade scripts all byte-equal |
| H31 strict regeneration | 16 scripts / 120 rows byte-equal, unchanged client and both mutants pass |
| Glossary links / parity scorecard / content scan | pass: 1568 distinct GLOSSARY paths; `rs-h31-ws-peer.csv` 10/10 rows implemented, all test-only, 0 headline credit; no secrets/emails/home paths/private media in the added files |

All .NET oracle runs took the shared `/tmp/allegiance-test-tiers.lock`; oracle
`check.py` scripts were never wrapped in `flock`. `#![forbid(unsafe_code)]` stays
in the crate; only the allocation test binary uses a counting global allocator.

## Ledger and hygiene

The glossary bullet and 10 test-only parity rows validate; no row earns production
gameplay credit (HTTP/WS is C# policy, not a native rule). Nine ledger rows use
commit **PENDING**, task owner **RS-H31**, empty implemented SHA and pending Claude
review; the tenth is the classifier audit row, also assigned RS-H31. The required
classifier command (no Git index mutation):

```sh
python3 tools/rs-oracle/classify_changes.py --from e24ddc87 --to WORKTREE --audit-clean
```

Public evidence is well below 2 MB (16 scripts, 16 goldens and the manifest total
298,859 B). No secrets, personal emails, absolute home paths, private IPs or
private game data are added; the proof payloads are synthetic and the native
corpus is read-only. `src/Allegiance.Server/`, `src/Allegiance.Core/`, client code,
wire/schema lane paths, UDP lane paths and journal/checkpoint/diff/state/tape paths
are untouched. The supplied brief is unchanged and untracked. HEAD remains
**e24ddc87a**, with no staged changes, commits, pushes or stashes.

Actual classifier result:

```text
PENDING,no watched path changed (51 file(s) outside the watched set),none,n/a (the diff intersects no contract path),n/a,none,RS-H01 catch-up,next review (<=2 working days),,,outstanding
```

(the audit row is entered in `changes.csv` with task owner **RS-H31** as the brief
requires).

Final clock **2026-12-07T04:29:12Z** (UTC from `date`).
