# RS-H26 ordered ingress oracle

Calls the **unchanged production C# `ServerHost`** through public transport APIs
and reflection. It does not transcribe the scheduler, reservation rules or
predecoder. No C# production seam was added. Rust uses `net::ingress` directly;
this tool and the Rust example never start a production backend.

```sh
# Run from the repository root with dotnet and pinned Cargo on PATH.
# Use writable package caches when the existing caches are read-only.
python3 tools/rs-ingress-oracle/check.py
# Intentional fixture creation/update, reviewed against independent C#:
python3 tools/rs-ingress-oracle/make_scripts.py
python3 tools/rs-ingress-oracle/check.py --write
# Report-only Release timing, five fresh processes per cell:
python3 tools/rs-ingress-oracle/bench.py \
  --output docs/reports/RS_H26_INGRESS_PERFORMANCE.json
```

Both scripts own `/tmp/allegiance-test-tiers.lock`; **never wrap them in flock**.
The checker builds both endpoints unless `--no-build` is supplied. The benchmark
builds Release endpoints and the existing H23 Linux/glibc allocation meter.
Neither benchmark nor public fixture regeneration needs artwork.

## Tape provenance and canonical observations

`make_scripts.py` reconstructs the P1101 six-drain action tape directly from
`tests/Allegiance.Core.Tests/Transport/P1101IngressTests.cs`: the four literal
captured PING packets, peer arrival order 3/1/2, a join and leave per peer,
four packets per peer, budget 4 and share 2, six drains. This is a public
**action tape**, not an ALJ reader or Rust journal integration. The original
P1101 six expected delivery strings are independently asserted by the checker.
RS-H05's existing pending/complete seams exercise late-ready. The existing
`InboundJournal.TestRecordTap` at `RecTickBegin` supplies the deterministic C#
boundary observer: snapshot count and ready-through are already frozen when
it completes a decoder or adds an arrival. Rust's `drain_with_boundary` observes
the same point. All journal output stays in `Stream.Null` on the C# side.

There are 13 scenarios in **both decoder modes**. Canonical UTF-8 JSON sorts
object keys ordinally, uses two-space indentation, and ends in one newline.
Each action observes admission/refusal, per-peer bytes/event slots and their
remaining limits, shared FIFO count, carried lane order and cumulative counters.
Every drain also records delivered order, exact packet bytes, prepared status,
framing/header/codec error class and message, charges **at handler entry**, total
remaining budget, per-peer used/remaining fair share, nesting depth and failures.
Frames that are not ready expose their length/readiness rather than bytes:
the Rust decoder exclusively owns that body until publication. Its exact bytes
are compared on delivery. Diagnostic JSON and snapshots allocate outside the
production measurement path.

Cases include 0–3-byte direct-host input, the legal 4-byte empty FedPacket,
minimum messages, short message headers, valid-CRC malformed PING, byte/event
rollback, failure followed by a valid packet, enqueue during a handler, nested
drain, late-ready before and after the cutoff, 513 simultaneous departures,
zero/negative budgets, peer IDs 0 and uint32-max, and never-insert release.
Direct-host short inputs intentionally bypass TCP: H25 independently rejects
bodies shorter than four bytes before ingress.

Two real loopbacks per mode compare C# TcpTransport → ServerHost to Rust H25's
borrowed packet callback → ingress. Both use unchanged `Bot.Connect` and
`Bot.SendLogonRequest` with disposable synthetic proof fields. The join occupies
position 0 and the exact 1160-byte LOGONREQ occupies position 1 in drain 1. The
reader scratch may be reused immediately after the Rust callback returns.

The checker compiles **actual source mutants** in disposable scratch workspaces:
reversing the rotating-start predicate, and rolling back payload bytes without
the event overhead. It compares them to the independent goldens and names the
first affected drain, peer and field. The real source tree, wire lane and
lockfile are never mutated. Source/input/golden/control hashes are pinned in
`fixtures/ingress/manifest.json`; `--write` is never used for routine checks.

## API and lifetime rules

`Ingress<P>` is a single tick owner; clone `Producer<P>` for IO threads. Admission
and publication use a short std mutex; decoding and handlers never hold it.
`P` contains state-independent validated values or errors; H34 supplies
handler-specific codecs. The proof uses existing H08/H10 Frame, PING and
LOGONREQ codecs, without editing wire sources. The ingress does not run game
handlers or convert packet errors into admission refusals.

`receive_owned` transfers the exact Vec allocation. `receive_borrowed` reserves
payload + 96 bytes and one event slot before renting/copying a body. Rejected
borrowed input performs no copy or allocation after accounting is warm. The
4 MiB/2048 per-peer admission defaults and 8192/256 drain defaults are C#'s.
There is no new global drop threshold: aggregate retention follows per-peer
admission, including departed peers whose work is still carried. H25 separately
caps live connections; the global **drain** budget bounds work.

A pending ticket must be completed exactly once to unblock its peer lane. The
explicit RS-H05 pending seam bypasses publication membership just as C#
`TestQueuePendingReceive` does; ordinary predecoded receives require an open
joined publication. A leave does not discard its lane or a pending body.
The ordered leave handler calls `remove_peer_accounting`, as C# ReleasePeer
does; later releases never recreate a retired account.

Selection rotates fairly, then sorts the frozen batch by peer/FIFO. A handler's
new arrival waits until the next drain; an explicit nested drain freezes its own
batch and can handle that arrival. Accounting is released before invoking the
handler. Result errors and unwinding panics are isolated per event; body and
prepared-result ownership end after the handler returns, including on failure.
Abort panics/OOM are not recoverable exceptions.

Queues, body vectors, slot indices and batches grow at real high-water peaks,
then reuse that storage. Empty lane scratch follows C#'s 512 queues × 32 slots
and 8192 selected-slot limits per batch. Rust caches a distinct batch per
observed nesting depth to avoid repeated nested scratch allocation; live batch
ownership and delivery semantics match C#. Rust's body pool deliberately retains capacity,
not live commands; `storage()` distinguishes the two. Idle bodies are bounded
by observed simultaneous body ownership, including owned-only producer streams;
the pool never grows with total historical events. A caller can retire excess
body capacity with `trim_body_pool` at a safe match boundary, without discarding
live events or imposing an admission cap. Joins/new peaks and diagnostics are
outside the zero steady-state allocation claim. H24's `Step("drain")` and
`Step("pausedDrain")` hook are the later owner integration points; no runnable
backend is introduced here.

## Measurement scope

One valid 20-byte PING per peer per tick, 1 or 256 peers, predecode on/off;
1000 warm ticks followed by 100000 or 2000 measured ticks. Rust uses pinned
Release thin LTO/system allocation. C# uses Release with tiered compilation
disabled and a compiled production-Drain delegate bound before timing.
The ingress producer and tick run serially in this microbenchmark. It includes
borrowed admission, optional predecode, selection, empty callback and recycling;
it excludes IO, joins, logging, JSON, journal, world mutation and contention.
Rust validates Frame/PING into a small owned result. C# retains its normal
InboundPacket/InboundMessage/boxed PING allocations. This measures ingress,
not full-server throughput or a scheduler-tail guarantee.

`ingress_alloc.rs` separately sensitizes a counting allocator and asserts zero
warmed requests in all four cells. The production crate keeps
`#![forbid(unsafe_code)]`; only that test-only forwarding allocator uses unsafe.
The Release meter is external and has its own 4096-byte sensitivity control.
