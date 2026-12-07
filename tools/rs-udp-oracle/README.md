# RS-H28 UDP handshake and records oracle

This offline proof drives C# `UdpTransport` and Rust `net::udp_frame` from the
same synthetic scripts. No production Core, Server, client, wire, journal,
checkpoint or handler source changes. There is no deployable Rust backend.

```sh
# From the repository root; put the pinned Rust and dotnet tools on PATH.
python3 tools/rs-udp-oracle/check.py
# Intentional input/golden construction after review:
python3 tools/rs-udp-oracle/make_scripts.py
python3 tools/rs-udp-oracle/check.py --write
# Report-only measurement, five fresh processes for each of three workloads:
python3 tools/rs-udp-oracle/bench.py \
  --output docs/reports/RS_H28_UDP_PERFORMANCE.json
```

Check and benchmark own `/tmp/allegiance-test-tiers.lock`; never wrap these
scripts in flock. `--no-build` uses existing Debug endpoints. `--development`
is explicitly an uncertified script-only comparison and skips manifest,
mutation and loopback certification. Routine checks never refresh goldens.

## Independent C# execution

`instrument.py` copies the six production UDP partials into the tool's ignored
`obj/` directory, renames the type to avoid hiding real Core `UdpTransport`,
and injects external monotonic/UTC time, OS entropy, socket completion and a
drop observer. Exact structural anchors fail closed on drift. It does not
rewrite handshake, cookie, record, admission or reassembly decisions. The
copied internal receive-delay histogram and diagnostic-interface rename only
make the proof assembly compile; statistics are outside this task. An internal
egress call is forwarded to Core by a bound reflection delegate and is inactive
in these scripts. All copied-source inputs and instrumentation are hashed.

The added proof partial invokes the original `Receive`, `Handshake`,
`Transmit`, `ReadRecord`, `ReceiveData`, `Tick` and delivery methods. Expiry-only
steps suppress keepalive/ACK/pacing/retry work by setting their existing clock
baselines, while leaving `Tick`'s real admission/assembly timeout decisions
intact. H29 owns scheduling, ACK clocks, retransmission, traversal and NAT.

Canonical JSON uses ordinal object keys, preserved array/order semantics,
two-space indentation, default .NET string escaping and final LF. Each step
includes attempted datagrams with their fake-socket `sent` disposition,
callbacks, exact drop reason and category, peer IDs/endpoints/tokens, publication
and clocks, ordered cursor, per-key sequence maps, ACK slot iteration, retired
tokens and every retained assembly's reservation, bitmap, remaining count,
flags and clocks. Buffer contents are represented by length and SHA-256 plus
literal bytes for bodies up to 32 bytes. Allocator capacity/hash bucket order
are excluded. The checker requires byte equality against both independent C#
regeneration and saved goldens before checking source/input/control hashes.

The real loopback peer uses the referenced **unchanged Core `UdpTransport`**,
not the proof copy. Its existing route test surface supplies a fixed nonce;
existing private pacing state temporarily stages two public sends for one
packed batch. No handshake or record method is replaced. Both endpoints use
actual UDP sockets. The checker independently verifies every handshake byte,
the BCL HMAC cookie at the actual ephemeral source endpoint, and both directions'
packed record headers, sequences, flags and literal payloads. The saved receipt
keeps deterministic observations; ephemeral ports and tokens are not golden
constants. Scripted handshakes separately pin exact cookie bytes at fixed peers.

Negative controls compile real source mutants in disposable scratch workspaces.
A cookie-byte mutation identifies step 0 / peer endpoint / cookie byte 0. An
incorrect fragment copy offset identifies step 4 / peer 1 / assembly data hash.
The real source and lockfile are never mutated in place.

## Rust ownership and bounds

`Host` and `Receiver` have one IO owner. Borrowed events must be copied/leased
into H26 if retained; the tick does not perform IO. `Ready` marks the peer at C# admission/receive
points so H29 can deduplicate its ready set; ACK processing still precedes
record processing. A standalone `Receiver` refusal must retire that peer;
`Host` does this automatically. `PacketBuilder` packs already
eligible fragments into caller-owned MTU scratch and does not schedule or wait.
`ClientHandshake` owns the nonce/confirm and reserves greeting sequence zero
before publishing its token; H29 takes that greeting before application sends.
`HandshakeProgress::ConfirmReady` tells H29 to reset the resend clock even when
a valid challenge repeats, matching C# `_lastHandshake = 0`.
Its timeout predicate is inclusive, while host pending/assembly expiry is strict.
Linux `OsEntropy` reads the OS CSPRNG; deterministic sources are proof inputs.
No crate, feature, lockfile, service, production port or operator setting is added.
The retired-token cutoff of 4096 gates admission; dropping an already admitted
cohort can grow the retired set beyond that cutoff, exactly as C# does.

C# logical reservations and refusal boundaries are unchanged: host 64 KiB/frame,
512 KiB/reassembly and 256 assemblies; client 16 MiB/frame and 32 MiB/reassembly;
256 stream keys; 4096 ordered gap. Only arrived end offsets are initially
reserved; subsequent growth doubles and clamps to declared size. Supersede is
one keyed assembly removal, with O(1) live-capacity accounting. Completed ordered
frames behind a gap also expire, as C# actually scans every retained assembly.
Duplicate fragments do not refresh reliable progress. The 500 ms best-effort
window starts at creation; the 5 s reliable window starts at last new fragment.

Released payload/bitmap vectors are reused after callbacks release their borrow.
Idle payload capacity is at most the receive byte cap and 256 objects. A separate
reuse budget prevents repeated large-to-small reuse from accumulating unbounded
live capacity; actual retained payload capacity is exposed and churn-tested.
Live Vec growth may retain amortized capacity beyond logical length. A conservative
bound is five times the logical byte cap plus small Vec rounding/metadata; logical
admission remains byte-exact with C#. Joins, new shapes/concurrent peaks and
explicit diagnostics may allocate. Repeated warmed packing, decoding, in-order
and out-of-order reassembly, complete host receive/ACK framing and stateless
cookies are covered by the isolated allocation counter.

## Measurement scope

`pack8` writes eight eligible 20-byte records. `unpack8` reads and delivers eight
20-byte stream records. `reassembly4` receives a 2500-byte frame at indices
2, 2, 0, 1, including a duplicate. Inputs/nodes are prepared before measurement;
1000 operations warm each process. Full prepared-input and packed-output hashes,
delivery counts and empty final reservations must match between languages.
C# executes its original record/delivery methods, including callback queue/drain
locks and GC. Rust calls borrowed delivery directly. Socket IO, packet admission,
token/ACK parsing, scheduling, JSON, reflection and hashing are outside timing.

Rust's existing Linux/glibc preload meter counts allocation calls and requested
bytes only inside safe stderr markers. A separate 4096-byte control must register
one allocation. C# records current-thread managed bytes. The raw receipt pins
sources, binaries, toolchains, CPU affinity and flags. These are microbenchmarks,
with no speed threshold, whole-server speedup or latency qualification claim.
