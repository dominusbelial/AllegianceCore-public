# RS-H27 TCP output and mux oracle

This one-off proof calls unchanged production `TcpTransport.PeerSender` and
`ServerTransportMux` via public APIs and their existing reflection/fake-send
surfaces. No C# production seam, client, wire source, journal or handler changes.
The C# source hash is pinned; relative to frozen `85ec8623`, TcpTransport's only
change is the pre-existing RS-H05b listener-free boot seam, which is not used.
ServerTransportMux is byte-identical to the frozen source.

```sh
# Run from repository root, with dotnet and pinned Cargo on PATH.
# Use task-local writable NuGet/Cargo caches where system caches are read-only.
python3 tools/rs-output-oracle/check.py
# Explicit reviewed fixture construction, never routine drift checking:
python3 tools/rs-output-oracle/make_scripts.py
python3 tools/rs-output-oracle/check.py --write
# Report-only measurements, five fresh processes per cell:
python3 tools/rs-output-oracle/bench.py \
  --output docs/reports/RS_H27_OUTPUT_PERFORMANCE.json
```

The checker and benchmark **own `/tmp/allegiance-test-tiers.lock`**. Never wrap
them in flock. Check builds Debug endpoints; benchmark builds Release endpoints.
No private artwork is required by H27. Core/Bot remain normal project references;
this is a tools project, not a new service, port, app or production backend.

## Independent action observations

The 102 public scripts have no expected values in their generator. The checker
regenerates goldens from real C# queue/mux methods, requires canonical UTF-8 JSON
byte equality with Rust, then checks saved goldens and source/input/control
hashes. Object keys use ordinal sorting, two-space indentation and terminal LF.
Each of 772 rows includes step, connection, bytes offered and written per call,
gather segment lengths, ordered/keyed/park queue order and exact frame bytes,
queued/in-flight/outstanding bytes, partial offset, offered/written totals,
coalesced count, queue byte/entry high-water, flush flag and disconnect reason.
Routing calls and lifecycle/receive events carry full-width inner and outer IDs.
Diagnostic snapshots/JSON allocate outside the steady writer path.

Every byte boundary of a nine-byte framed body, blocked/zero/partial writes,
keyed replacement before/after promotion, ordered priority, committed batch
priority, flush with partial data, flush expiry/empty flush, errors/timeouts,
soft overflow, no-progress/human grace, hard cap, stream shedding, guaranteed
replacement and reliable parking are included in both modes and batch settings.
The mux tapes collide identical uint32-max IDs on two listeners, include ID zero
and high-bit IDs, duplicate one listener's inner ID, retire/rejoin, route stale
IDs, and exhaust the outer uint32 cursor. Duplicate-inner joins reproduce C#'s
cursor consumption before Dictionary.Add fails; exhaustion closes ProtocolError.

C#'s wall clock is not virtualized. Stale/no-progress and overflow scripts set
existing private clock baselines far beyond their real thresholds. Flush expiry
waits past a 100 ms test setting. Canonical rows contain no wall timestamps or
ages. Rust separately tests exact inclusive liveness boundaries and the flush
limit using its injected clock. C# queue age logic is not reimplemented here.

All 100 applicable tapes also use real loopback pairs and one-byte readers.
The adapter limits a successful socket write to N bytes; blocked/error/timeout
outcomes are explicitly injected, not claimed as natural OS events. The normal
Rust socket adapter also reaches **natural EAGAIN** on a 16 MiB stream, yields
to a healthy neighbor, then resumes while a throttled reader checks every byte.
The independent scripted comparisons give exact offsets without relying on OS
buffer sizes. Real kernel pressure offsets are deliberately not golden values.

The unchanged Bot receive proof uses normal C# and Rust socket writers, not the
scripted fake sink. A transparent one-byte proxy forwards the Bot greeting and
captures all 92 server-outbound bytes: LOGONACK plus two PING packets encoded by
the independent C# codecs. Both endpoint streams equal the same framed literal
bytes in all four mode/batch cells. The Bot's existing WaitForAck decodes the
expected name, ship, cookie and validation fields. Its normal automatic side
request is merely forwarded; no game handler is installed or changed.

The negative controls compile actual source mutants in disposable scratch
workspaces. A swapped lane priority changes step 5 / connection 1 / offered
bytes; a wrong partial offset changes step 1 / connection 1 / in-flight bytes.
Neither the working source, wire lane nor lockfile is mutated in place.

## Ownership and API

`Writer` has one consumer; clone its `Sender` for simulation/producer threads.
Enqueue has no IO. `drain` calls the sink without holding the queue mutex; each
segment has a retained immutable `Frame` lease. A producer can enqueue, replace
or close concurrently. Pending entries alone coalesce; in-flight and gathered
entries have already released their keys. Pool frames remain immutable until
all recipients and the socket callback release their leases. Concurrent close
cannot return or overwrite a live socket buffer. Safe Rust is retained throughout
the production crate; only the test counting allocator uses unsafe forwarding.

`FramePool` stores reusable slabs and rents only slabs with no external leases.
Warm frame/node/key/batch high-water storage is reused. `storage()` distinguishes
live leases and retained capacity; `trim_idle()` retires only idle slabs at a
safe boundary. Fan-out retains one framed slab across recipients without a
per-target copy. C# mux has no fan-out API and EnqueueData currently copies into
per-peer pools; the proof compares the resulting individual routed sends.

`Writer::into_tcp` binds and configures the socket once, with the C# 250 ms
pool send option or the legacy per-write timeout. Pool `TcpWriter::write` uses nonblocking `write_vectored`; legacy uses blocking
`write_all` with the per-write timeout. Batch-on is effective only in pool mode,
as in C# TcpTransport.cs:916. Gathers take at most 32 entries / 16 KiB including
the remaining head; an oversized head never pulls extra frames. Committed batch
entries precede new pending lanes. Would-block/zero keeps the offset. Unknown
progress timeout closes SendTimeout; hard failure closes SendError. The bound TCP adapter shuts down its socket and releases queue ownership on
Dead or owner drop. A custom sink owner must act on Dead and call Sender.close;
the integrating owner publishes the H25 leave through H26. `close_after_flush` rejects new offers immediately; `poll_time`
services its absolute fallback deadline on the IO owner. It never blocks the
tick. Enqueue alone checks C#'s timed overflow/no-progress rules.

This is the output library and proof pump, with no fixed worker thread service,
readiness runtime, production listener startup or running backend. A caller can
partition sole writer ownership among its IO workers; wire handlers and tick
publication remain later consumers. Mux requires serialized membership changes;
its opaque routes preserve C# identity and retired-ID behavior.

## Performance scope

Eight ordered 20-byte bodies per peer per logical batch, 1 or 256 peers,
both modes, batch off/on. Each fresh process warms 1000 ticks. Rust frames once
and leases the bytes through mux fan-out. C# uses actual mux lookup and the
production per-peer EnqueueData pooling/copy. Production C# drain methods are
bound to compiled delegates outside timing. Fake known-byte completion excludes
kernel IO, readiness polling, reflection, JSON, admissions and thread scheduling.
The microbenchmark is not a full-server or contended worker throughput claim.

The separate untimed loopback pass counts **actual socket API calls** for each
eight-frame batch; a synchronized reader prevents pressure. It is not strace
or a count of all process syscalls. Pool batching uses one write call versus
eight without batching; legacy ignores batch-on and uses eight calls. Kernel
IO time is excluded from the reported per-frame queue/completion cost.

The unchanged Linux/glibc preload meter brackets Rust's measured region and
requires a separate 4096-byte sensitivity control. C# reports thread-local managed
requested bytes. `writer_alloc` independently asserts zero warmed requests with
an allocation counter over both modes, both batching settings and 1/256 peers,
including keyed replacement and shared fan-out. New peaks, joins, thread/runtime
startup, diagnostics, kernel buffers, RSS and explicit pool trimming are outside
these steady-state claims. Timings are report-only, with no speed threshold.
