# RS-H29 scheduling, traversal and fallback proof

This extends RS-H28 without changing the original oracle or any production C#
source. The separate proof project generates renamed copies **at every build**
from the live UDP partials, STUN, NAT client and transport factory. Exact
instrumentation anchors fail closed. The twelve primary C# inputs were compared
byte for byte with oracle `85ec8623`. Native intent is limited to guaranteed vs
nonsequential delivery / 500 ms (`_Utility/Messages.cpp:558-563`), ignored send
HRESULT (`:666-674`), and full-width IDs (`Inc/messagecore.h:45`). ADU2, NAT,
congestion, pacing and fallback policy are C# port infrastructure.

```sh
python3 tools/rs-udp-oracle/schedule/check.py --write  # deliberate fixture/source refresh
python3 tools/rs-udp-oracle/schedule/check.py         # strict independent regeneration
python3 tools/rs-udp-oracle/schedule/bench.py --output docs/reports/RS_H29_UDP_PERFORMANCE.json
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --test udp_schedule --test udp_schedule_alloc
```

The Rust toolchain must be on PATH. Use a writable Cargo/NuGet/HTTP cache when
running in a restricted checkout. Checkers and benchmarks own the shared
`/tmp/allegiance-test-tiers.lock`; never wrap a `check.py` in flock. The schema
checker accepts a separately locking `--dotnet` executable.

`--development` compares scripts only and does not certify sockets, mutants or
the source manifest. `--no-build` uses existing binaries. A strict check compares
the complete regenerated C# and Rust canonical bytes and the saved golden,
then source/input/control hashes. There is no tolerance or hash-only substitute
for that three-way byte comparison. Goldens use deterministic gzip (`mtime=0`)
to keep public evidence below 2 MB. Rust's in-process tests compare the SHA-256
of the same complete canonical bytes with the separately saved golden digest.

## Instrumentation and canonical state

Only external clocks, entropy, socket send outcomes, drop observations, worker
execution and async delay/timeout completion are tapped. The hooks preserve the
original RawSend counter/ACK/last-send body. A failed scripted send throws the
same SocketException handled by that body. Original DiscoverAsync/PunchAsync,
STUN parsing, RTT, ACK, Tick, NextFrame, Transmit, PeerNextDue, deadline heap and
telemetry bodies supply the expected values. The worker hook prevents an
instrumented test socket from creating a concurrent receive worker; real peers
below use the referenced **unchanged** Core implementation.

The NAT orchestration proof invokes the original NatTraversalClient against a
synthetic HTTP response handler and the production-copy UDP socket. Literal
loopback DNS resolution, same-socket discovery, probe receipt and the post-probe
join result form external completion barriers. No external lobby is contacted.
The join tap supplies only the external connection result, leaving the original
fallback catch and port selection intact. Actual UDP and TCP joining are also
proven independently against unchanged clients. HTTP/DNS/socket execution stays
on the IO owner; the Rust DirectPath consumes their results rather than running
blocking IO on a simulation tick.

Each row names logical step and peer and dumps attempted datagram bytes and
send disposition, callback order and exact refusal. State contains selective
ACK enumeration, flight order/fragment ownership, logical queue bytes, RTT/RTO/
congestion/pacer IEEE bits, every retry clock and PeerNextDue, all packet/record/
ACK/retransmit/send-wait counters, inbound reservations, and traversal binding,
observations, probe secrets (synthetic), deadlines and completion. Dedicated
scripts compare deadline heap order and compaction, receive-delay drains,
NAT orchestration and the actual ServerTransportMux callbacks/routing. OS worker
wake counts are external observations rather than deterministic scheduling rules;
the Rust statistics type exposes the same counters for its eventual IO owner.

The readable `fixtures/udp-schedule/loss-reorder.trace.md` publishes both packet
IDs and selective ACKs. The mirrored script reverses sender/receiver roles.
Neither duplication nor reordering delivers an ordered frame twice. ACK loss
requires an old packet ID to remain acknowledgeable. Backoff is bounded at
3000 ms and the congestion window at 2–256 MTUs. C# has **no retry-attempt limit**:
a responsive peer can retain reliable work indefinitely; idle/close bounds and
queue ceilings remain the actual limits. No artificial retry cap is added.

## Real sockets and controls

An external real UDP relay drops the first application datagram in each
direction, holds the next and releases it after a newer packet, duplicates that
newer packet, and drops an ACK in each direction. The C# peer invokes only public
UdpTransport send/join APIs; reflection reads outstanding bytes for the final
barrier. Three exact application frames (including 2500-byte fragmentation)
arrive in order once, both sides retransmit, and flight debt converges to zero.
The saved loopback receipt contains the actual relay and packet/ACK trace.

A second unchanged TransportFactory client attempts UDP on a TCP-only loopback
endpoint, waits for its normal three-second handshake timeout, then exchanges
exact greeting/data bytes over a real TCP socket. The standalone mux proof
keeps TCP and UDP inner IDs identical (including uint.MaxValue) and confirms
opaque outer identity, retirement and stale-source suppression. The fallback
port is the original TCP port; established-session loss uses reconnect, and an
internet player-hosted join never silently switches to TCP.

Two real Rust source mutants are compiled into disposable scratch copies. A
1.5x backoff instead of 2x changes the next retry deadline; an XOR of ACK bit zero
changes a wire ACK ID. Each checker reports the first step, peer and field and
fails if the mutant survives or changes an unintended field. The real source,
index and lockfile are untouched.

## Ownership and measurement

`Peer` has one IO owner. Enqueue copies into reusable frame storage; Sent and
fragment buffers are reused after ACK/removal. The slot index reserves twice
the observed occupancy only at a new high-water count, so deletion churn can
rehash within existing storage rather than grow under a steady flight window.
New shapes and concurrency peaks may allocate. Idle cached payload capacity is capped by MaxBufferedBytes;
metadata follows the admitted high-water count (C# has no separate frame-slot
cap for zero-length frames). Retained/reassembly buffers are H28's bounded reuse
store. Borrowed delivery callbacks must enter H26's ordinary owned ingress
boundary before escaping the call. No application handler or production backend
is started.

Route only handshake packets through H28 Host after handoff; route established
packets through Peer. `Host.synchronize_scheduled_peer` mirrors publication,
last receive and retirement into the admission registry without a second close,
delivery or ACK. This preserves pending/admission/retired-token accounting.
The real loopback and a dedicated unit test exercise that additive handoff API.
The Client service wrapper transfers H28's reserved sequence-zero greeting into
Peer before application sends and supplies the 200 ms hello/confirm cadence.
H28 ConfirmReady resets the resend clock on repeated challenges. The IO owner
checks the separate absolute join deadline; client receive limits retain C#'s
16 MiB frame and MaxBufferedBytes receive ceiling.

The benchmark enqueues a 20-byte ordered frame, runs Tick and PeerNextDue, then
receives a selective ACK after an explicit 20 ms sample. It round-robins 1/256
peers after 1000 warm operations per peer. Packet totals, final wire hash,
deadline sum and zero flight must match. Socket IO, clock syscalls, JSON,
reflection and hashing are outside timing. C# includes original managed
allocation/GC; Rust reuses its owner storage. Release, portable thin LTO, system
allocator; C# tiered compilation off. Five fresh processes per cell. A separate
4096-byte allocation sensitivity control must register exactly one allocation.
This is a report-only microbenchmark, not a whole-server speedup, latency, RSS
or rig qualification claim.
