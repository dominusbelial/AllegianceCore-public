# RS-H60 — Rust publisher: frozen snapshot bytes, ordered publication, retry, leases

Session 60 of 82. Base `c6664b9e`. Owner lane: lane-mac. Started **2026-12-08 05:54:53 -0500**.
Report created first and kept current. Time cap 5 h. Parallel lanes (RS-H43 codex, RS-H55 hermes)
untouched; only RS-H60 homes edited (`src/Allegiance.Server.Rust/src/broadcast/publisher*`,
`tools/rs-publisher-oracle/`, own `[[test]]`/`[[example]]` blocks, the one `pub mod publisher;`
line in `broadcast.rs`, glossary/ledger/parity additive edits). No commits, pushes or stashes.

## Brief items

| Item | Status | Evidence | Start (-0500) | End (-0500) |
|---|---|---|---|---|
| 1. Publisher (`broadcast/publisher*`) | done | `src/broadcast/publisher.rs` (one additive `pub mod publisher;` line in `broadcast.rs`, doc comment kept); 12 behaviour + 1 allocation tests pass 3× alone; zero steady-state allocation proven below | 05:57 | 06:35 |
| 2. Differential oracle (`tools/rs-publisher-oracle/`) | done | `python3 tools/rs-publisher-oracle/check.py`: 9 scripts, ordered offer/completion traces byte-equal (C# production publisher == Rust == golden); pending-stream-index on/off identical; below | 06:35 | 07:05 |
| 3. Real session (RS-H53/H54 harness) | done | `python3 tools/rs-publisher-oracle/live.py`: unchanged clients log on and join; the Rust publisher feeds their sockets for 2 ticks; the frames equal the C# server's for the same script (below) | 07:05 | 07:15 |
| 4. Negative controls | done | reused-lease-before-completion and swapped-publication-order mutants caught and named by step/tick/recipient/field (check.py output below) | 07:05 | 07:05 |
| 5. Performance note | done | Rust release vs C# (reflection-driven) at 1 and 200 recipients; allocations (below) | 07:16 | 07:22 |
| 6. *(reserved)* | n/a | the brief reserves this item | — | — |
| 7. Ledger and glossary | done | glossary bullet (link check OK, 1694 paths); 6 `changes.csv` rows via `classify_changes.py --from c6664b9e --to WORKTREE --audit-clean`, commit `PENDING`, owner (7th field) `RS-H60` on every row incl. the audit row; 451 rows validated with Python `csv` (11 fields each, LF only); parity `docs/parity/rs-h60-publication.csv` 12 rows validated by `scripts/parity-scorecard.py` | 07:22 | 07:47 |

## What landed

`src/Allegiance.Server.Rust/src/broadcast/publisher.rs` — a port of the C# publisher design
(`src/Allegiance.Server/BroadcastSnapshot.cs`, `BroadcastPool.cs`, `PooledPosePacket.cs`, and the
builder lifecycle of `Server.BroadcastSnapshot.cs`). The frozen snapshot is a **C#-port policy**:
native Allegiance sends per message with explicit flush flags (`FedSrv/FedSrv.CPP:501`
`SendMessages(conn, FM_GUARANTEED, FM_FLUSH)`; side-group sends at `FedSrv/FedSrv.CPP:2316`;
`FedSrv/fsside.cpp` queues per message) — native has no snapshot/publisher split, so every rule
below cites the C# oracle.

Ported rules (C# cites):

- **Frozen per-tick bytes** — deliveries reference immutable packets; pooled pose leases seal
  their wire CRC lazily at first encode (`PooledPosePacket.cs:35-45`), frozen packets own their
  bytes (`BroadcastSnapshot.cs:37-45`). Identical encoded events within one snapshot share one
  packet by buffer identity (`_encodedEventPackets`, `Server.BroadcastSnapshot.cs:222-236`;
  C# keys the memo by array reference — Rust keys by `Arc` pointer identity).
- **Ordered publication per recipient** — offers run in capture order on the publisher thread
  (`BroadcastSnapshot.cs:262-277`); key-zero traffic is ordered and never stale.
- **Submit-time coalescing** — one active + at most one pending snapshot; guaranteed and
  same-tick streams survive, later-tick unsuperseded keyed streams are shed with
  `DroppedStreamFrames` counted (P608/P788c, `BroadcastSnapshot.cs:113-162`).
- **Freshness gate + pending stream index** — per-delivery, outside every lock: a keyed delivery
  is stale when a pending snapshot more than one tick newer supersedes it
  (`BroadcastSnapshot.cs:264-276`); the `(peer, key)` index (opt-in,
  `Server.BroadcastSnapshot.cs:50-55`) replaces the linear scan and is cleared on acquisition
  (`BroadcastSnapshot.cs:260`) — the on/off arms produce identical traces (below).
- **Builder abort** — `begin` refuses a second open build (`Server.BroadcastSnapshot.cs:145`);
  an aborted builder publishes nothing and keeps its container/leases checked out (C# leaks the
  same way).
- **Send failure and retry** — a sink failure is contained per delivery (the frame is dropped
  for this snapshot; the pipeline continues and the next attempt for the same stream succeeds —
  the failed frame itself is never retried, `BroadcastSnapshot.cs:270-273`).
- **Post-publish actions in C#'s order** — run after every delivery was handed to the transport,
  in capture order, each contained (LOGOFF close-after-echo, `BroadcastSnapshot.cs:61-66,
  278-282`).
- **Buffer ownership and lease reuse** — bucketed LIFO lease pools mirror
  `PooledPosePacket.Rent`'s bucket math and `BroadcastPool`'s stack semantics; a double release
  is contained, never doubled ("two leases on the same buffer", `BroadcastSnapshot.cs:190-196`).
  The differential found a real bug here: a shared event packet occurring twice in one snapshot
  was freed twice, aliasing two later builds — fixed and regression-tested
  (`shared_event_occurrences_return_one_slot_and_later_builds_do_not_alias`).
- **Counters** — coalesced/dropped/published/containers/failures mirror
  `BroadcastSnapshot.cs:96-99`; the C# timing/`PublishAllocatedBytes` counters are not ported
  (the allocation claim is proven by a counting allocator instead).

Port mechanics (behaviour-identical): the publisher runs on its own `broadcast-publish` thread
(`Mutex`/`Condvar`, no async runtime); offers hand the sink a range of one reusable scratch slab
(C# offers pooled-buffer slices outside locks — the bytes, order, lane, key and guarantee on the
wire are identical); the C# `Parallel.For` encode phase is serial in Rust (encoding is memoized,
so its order is unobservable). `#![forbid(unsafe_code)]` untouched; **no dependency added**.

Item 1 run output (`cargo test --locked --test publisher --test publisher_alloc`, three identical
runs with `TMPDIR=/tmp`):

```
test result: ok. 12 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out
test result: ok. 1 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out
```

Zero steady-state allocation (`publisher_alloc.rs`): after warm-up, 200 full
begin/queue/complete/flush cycles (one pooled lease + two frozen packets per cycle) allocate
**0** bytes; a live-allocator sensitivity control precedes the window.

## Item 2 — differential (ordered offer/completion traces)

`tools/rs-publisher-oracle/` drives the **unchanged production `BroadcastPublisher`** through
reflection (the builder lifecycle ops emulate the Server side of
`BeginBroadcastSnapshot`/`CompleteBroadcastSnapshot`; no C# source was modified — the oracle's
csproj references the assemblies only). The Rust arm (`tools/rs-publisher-oracle/main.rs`,
registered as `[[example]] publisher_oracle`) runs the same tapes against
`broadcast::publisher`. Per step both arms print the same canonical trace: ordered offers
(recipient, stream key, guarantee, category, bytes as raw hex, lease ordinal by observed buffer
identity, op ordinal), post-publish markers, pending tick, free-lease buckets and the counters.

`python3 tools/rs-publisher-oracle/check.py` (strict, goldens saved from the C# arm with
`--write`):

```
aborted-builder.script: 3 trace lines byte-equal (C# == rust == golden)
guaranteed-kept.script: 5 trace lines byte-equal (C# == rust == golden)
lease-reuse.script: 7 trace lines byte-equal (C# == rust == golden)
ordered-interleave.script: 11 trace lines byte-equal (C# == rust == golden)
post-publish-order.script: 5 trace lines byte-equal (C# == rust == golden)
send-failure-retry.script: 4 trace lines byte-equal (C# == rust == golden)
slow-send-index-off.script: 4 trace lines byte-equal (C# == rust == golden)
slow-send-spanning-tick.script: 4 trace lines byte-equal (C# == rust == golden)
two-ticks-same-key.script: 5 trace lines byte-equal (C# == rust == golden)
pending stream index on/off: identical traces
negative control lease-reuse-before-completion: caught at step 12 (tick 3) recipient 1 field bytes: ...
negative control swapped-publication-order: caught at step 7 (tick 1) recipient 2 field bytes: ...
H60 independent publisher oracle clean (9 scripts, ordered offer/completion traces)
```

The brief's cases, all present: two ticks with the same snapshot key
(`two-ticks-same-key`: the sink stalls inside the first offer while tick 2 parks and tick 2′
coalesces into it — `coalesced=1 dropped=1`), ordered interleave of several recipients
(`ordered-interleave`), aborted builder (`aborted-builder`: nothing published, the next `begin`
refuses with the C# message), slow send spanning a tick (`slow-send-spanning-tick`: the stale
keyed delivery is shed at its freshness gate, key-zero traffic is never stale), lease reuse after
completion (`lease-reuse`: one slab leased, returned and re-leased across three ticks — lease
ordinal 1 every time, CRC-sealed bytes equal), send failure then retry
(`send-failure-retry`: the failed frame is dropped, the pipeline continues, the next attempt for
the same stream succeeds).

## Item 3 — real session (unchanged clients)

`tools/rs-publisher-oracle/live.py`: the unchanged `Allegiance.Core.Transport.TcpTransport`
client logs on and joins in both arms. Rust arm: `examples/join_serve` (RS-H53 harness, extended
additively with the optional `broadcast_script` fixture block) feeds the scripted literal PING(35)
frames through the Rust publisher once the peer's burst reached ENTER_GAME — one snapshot per sim
tick, offered into the same RS-H27 writer the join burst uses. C# arm: the unchanged C# server
boots with its production publisher attached and the same frames are injected through its real
`BroadcastPublisher` (Rent/queue/Submit by reflection), one snapshot per tick, each frame awaited
before the next (a slow, ordered feed). The frames are generated once by the C# arm, so both arms
feed the very same literal bytes; the world fixture is the unchanged RS-H53 probe's dump.

```
publisher-fed frames byte-equal: 2 frames over 2 ticks (PING fmid [35, 35])
evidence: .scratch/rs-h60-live
```

The RS-H53 live harness still passes unchanged with the extended `join_serve`
(`python3 tools/rs-join-oracle/live.py`: 376 frames / 20 ids byte-equal).

## Item 4 — negative controls

Real source mutants compiled in a disposable `.scratch` copy of the crate (the tree is never
mutated); `check.py` fails if either escapes:

- **reused lease before completion** (`lease-reuse-before-completion`): the offer loop returns
  the lease while the snapshot is still active and the double-release containment is removed —
  caught at step 12 (tick 3), recipient 1, field `bytes` (the outstanding buffer was handed out
  again and overwritten).
- **swapped publication order** (`swapped-publication-order`): multi-delivery snapshots publish
  in reverse — caught at step 7 (tick 1), recipient 2, field `bytes` (the first offer was the
  lease delivery instead of the ordered head).

## Item 5 — performance note (report only)

Same shape in both arms (one snapshot per tick, N frozen 24-byte deliveries, alternating lanes;
100-tick warm-up; 300 measured ticks; the whole build+submit+flush tick is the measured window):

| Recipients | Rust (release) | C# (production publisher, reflection-driven Rent/Submit/Flush per tick) |
|---|---|---|
| 1 | 3.1 µs/tick (3139 ns/delivery) | 7.4–10.1 µs/tick |
| 200 | 20.0 µs/tick (100 ns/delivery) | 229–258 µs/tick |

Allocations: Rust **0** in the steady window (counting allocator, `publisher_bench`); C#
caller-side 1080 B/tick at 1 recipient and ~198 KB/tick at 200 — the builder's per-delivery
`byte[]` clones, which C# production allocates too. `SnapshotContainersCreated` stays at its
high-water in both arms during the measured runs (container pool reuse); the C# publisher-thread
allocations are not observable from the harness — the Rust counting allocator proves zero there.
The C# numbers include per-tick reflection dispatch (the oracle reaches the internal API by
reflection, as every rs-*-oracle does); the Rust arm uses the direct API.

## Item 7 — ledger and glossary

- **Glossary**: the RS-H60 bullet follows the RS-H54 bullet in the Rust-port section
  (`GLOSSARY.md`); `tools/check-glossary-links.py` OK (1694 distinct paths).
- **Ledger**: `tools/rs-oracle/classify_changes.py --from c6664b9e --to WORKTREE --audit-clean`
  (the new files are outside the frozen watched set, so the classifier emits its audit row);
  five descriptive rows were appended in the RS-H53 pattern beside it. Every row's commit column
  is `PENDING` and its owner column (7th field) is `RS-H60`, the audit row included; fields with
  commas are double-quoted; Python `csv` validated all 451 rows (11 fields each) and the owner
  column; LF only.
- **Parity**: `docs/parity/rs-h60-publication.csv` — 12 rows (test-only reachability), each
  citing the native send/flush origin (`FedSrv/FedSrv.CPP:501,2316`) and the C# oracle rule;
  `scripts/parity-scorecard.py` validates 12/12 implemented.

No C# seam was added (the oracle reaches the internal publisher API by reflection, as every
rs-*-oracle does), so the "C# seam classes 3×" gate does not apply; `src/Allegiance.Server/` is
untouched. `scripts/publish-guard.sh` checks commits (`base..head`) — with no commits it is a
no-op; the equivalent content scans were run manually over every added file (no secrets,
personal emails, `/home/<user>` paths, private IPs or private game data; evidence stays under
`.scratch/...`).

## Verification

Rust gate (all run with `TMPDIR=/tmp`):

- `cargo fmt --check` — clean.
- `cargo clippy --workspace --all-targets --locked -- -D warnings` — clean.
- `cargo test --workspace --locked` — 5 full runs (the gate's 3 plus two extra), 76 suites ok,
  0 failures every run; the two new targets also pass 3× alone each.
- `cargo deny --locked check` — available: `advisories ok, bans ok, licenses ok, sources ok`.
- `#![forbid(unsafe_code)]` untouched (the only unsafe is the counting test allocator, in test
  targets, following `writer_alloc.rs`).

.NET gate:

- `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` — **0 Warning(s), 0 Error(s)**
  (the NuGetAudit flag is used, as the brief allows).
- `tools/build-tools.sh` — all 192 tool projects built (incl. `rs-publisher-oracle`).
- Oracle suite — every existing check plus the new one (39 runs; the single FAIL was a stdout
  regression inside my own oracle tooling introduced after the goldens were saved — fixed, and
  the strict re-run below is clean):

```
igc-check 139s   igc-h24 119s   cvh 10s      bundles 4s      schema 1s
tcp 19s          ingress 26s    output 33s   udp 25s         udp-schedule 27s
ws 104s          motion 32s     stage 20s    broadphase 14s  crypto-vectors 8s
directory-check 27s  directory-live 20s  narrowphase 17s  contacts 14s
equipment 32s    fire 45s       economy 43s  expendable 48s  treasure 35s
identity-write 161s  identity-check 146s  identity-live 13s
logon-write 29s  logon-check 28s  logon-live 3s
join-write 26s   join-check 24s  join-live 2s
team-write 29s   team-check 26s  team-live 1s
publisher-check (strict re-run after the fix): 9 scripts byte-equal + index on/off
  identical + both negative controls caught and named — clean
publisher-live: 2 frames over 2 ticks byte-equal — clean
```

The identity/logon/join/team `check.py --write` refreshes reproduced their goldens exactly (no
`git status` change in those directories) — no oracle pin was stale on this base, so none was
refreshed-and-changed. The .NET test tier lock (`/tmp/allegiance-test-tiers.lock`) was never
held by another process during this session; no C# tests were run (no C# seam was added), and
no `check.py` was ever wrapped in flock.

## Closing

All seven items done (item 6 reserved). Started 05:54:53, finished 08:16 -0500 (2 h 21 m, inside
the 5 h cap). Everything left in the working tree: no commits, pushes or stashes. The only tree
mutations outside RS-H60 homes are the additive shared-file edits (one `pub mod publisher;` line,
Cargo.toml `[[test]]`/`[[example]]` blocks, glossary bullet, ledger rows, parity rows, this
report) and the extended `examples/join_serve.rs` (additive `broadcast_script` support; the
RS-H53 live harness re-runs clean on top of it).