# RS-H25 TCP admission/read proof

This is a one-off loopback oracle, not a deployable server. It calls the existing
C# `TcpTransport` in pool mode, inspecting its existing accounting and settings
through reflection. No production seam, wire codec, Bot or client was changed.
The Rust example hosts only admission/read callbacks; it does not reply to logon.

```sh
export PATH="$HOME/.cargo/bin:$PATH"
export CARGO_HOME="$PWD/.scratch/cargo-home"
export TMPDIR=/tmp
cargo build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --example tcp_read
dotnet build tools/rs-tcp-oracle/rs-tcp-oracle.csproj -p:NuGetAudit=false
python3 tools/rs-tcp-oracle/check.py --no-build
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --test tcp_read
```

`check.py` takes `/tmp/allegiance-test-tiers.lock` itself; never wrap it in flock.
It runs each synthetic script against production C# and Rust, compares canonical
bytes, and compares fresh C# bytes to saved goldens. `--write` explicitly refreshes
public goldens only after C#/Rust equality. `make_scripts.py` writes authored
inputs only: it contains no expected outcomes. The manifest pins production
source, generator, checker, scripts and goldens. All bytes and credentials are
public synthetic values. An unchanged `Allegiance.Bot.Bot` uses its existing
`Connect` and `SendLogonRequest` methods on a separate Rust endpoint; captured
LOGONREQ bytes must equal the independent production C# encoder's packet.

## Logical timing

Each numbered action waits for an actual socket/transport barrier: adopted or
refused, greeting callback, packet callback, or close plus slot release. Partial
sends have a short settle period. Explicit observations use wide real-time
margins: 600 ms against a 200 ms frame deadline, for example. This is **logical
completion-barrier normalization, not a virtual C# clock**. Goldens contain step
numbers and outcomes, never nondeterministic elapsed timestamps. The real C#
clock and sockets remain unchanged. Rust's separate injected-clock unit tests
verify strict equality/+1 ms and first-byte anchoring exactly.

The twenty scripts cover total/per-IP/pending caps and precedence, slot release
and reuse, empty/exact-limit/over-limit greetings, UTF-8 including invalid and
truncated sequences, single-byte dribble, coalesced frames, zero/short data
bodies, inclusive frame cap, uint32 malformed lengths, wrong types, EOF before
and during header/body, silent/greeting/header/body deadlines, late first-byte
transition, and shutdown with a pending greet. Healthy neighbours send a valid
packet after the affected peer closes. Refused sockets must send nothing and
close; their rows have no peer ID or disconnect reason.

The off-by-one mutation raises `maxPending` from 1 to 2, changing
`pending-cap` event 1's `outcome`. The wrong-deadline mutation uses the idle-sized
20,000 ms budget instead of 200 ms after the first byte, changing
`frame-deadline` event 5's `established` counter (and phase/outcome/reason/source).
Both are rerun against the real Rust listener and their first divergent fields
are asserted. The unchanged-client and mutation results are pinned in the
manifest too.

## H26 boundary

`Settings::from_config` consumes H17's resolved values, including per-setting
environment precedence. The 10 s greeting timeout is a C# constant/test setting;
there is no new operator setting. Pre-logon authentication expiry belongs to the
server lifecycle and is not a separate TCP first-frame timeout.

`Listener` owns nonblocking sockets; call `accept_ready` on listener readiness
and `read_ready` on an IO readiness/timer turn. `next_deadline_ms` gives the next
timer deadline; the strict comparison means service after that millisecond.
The proof pump scans sockets. H25 deliberately adds no async runtime, epoll
adapter, IO worker service, ingress scheduler or production entrypoint. Future
IO integration can reuse `Reader::read` with caller readiness; it must never
run socket work on the simulation tick. Admission/growth may allocate, but the
per-peer retained frame scratch is reused after its high-water mark. Fresh
non-power-of-two growth uses exact reserves to respect the declared bound.

Packet callbacks borrow the body until return. H26 must reserve/copy or otherwise
lease owned ingress bytes before returning. `Reader::frame()` feeds the borrowed
body to the existing RS-H08 `Frame`. As in C#, transport checks only the four-byte
minimum; full CRC/cbmsg validation is deferred to the consumer. Invalid four-byte
packets therefore still arrive at the callback. Egress/writer behavior is H27.

TCP budgets retain exact IP and IPv6 scope (`TcpTransport.cs:1272-1281`), not the separate
`SourceAddressBudget` /64 key. Cap checks run total → exact-IP → pending. Slots
are held through partial reads. A successful greeting mints a wrapping uint32
ID, invokes join before any packet, and releases pending accounting. Established
close releases source/live accounting before the close callback. Refusals never
mint an ID, charge a slot, send a reply or count as a disconnect.

## Report-only performance and allocation proof

```sh
cargo build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --release --example tcp_read
dotnet build tools/rs-tcp-oracle/rs-tcp-oracle.csproj -c Release -p:NuGetAudit=false
python3 tools/rs-tcp-oracle/bench.py --output docs/reports/RS_H25_TCP_PERFORMANCE.json
```

The benchmark owns the shared .NET lock. Five fresh-process Release samples
measure 1 and 256 live connections. Accept-to-first-packet latency uses C#'s
runtime `System.Net.Sockets` `AcceptStop` event without changing transport code;
Rust samples its caller clock immediately after accept. Greeting and callback
work are included. The first connection is cold in each process. The process
end-to-end frame observation includes producer writes and callback completion.
A second kernel-ready read microbenchmark excludes producer writes and callback
scheduling: unchanged C# private `ReadFrame` is bound once to a delegate outside
timing; Rust uses its warmed `Reader`. No reflection, JSON, connect or CRC walk
is timed in that second region. Warmup runs ten rounds per socket. The payload
is an empty four-byte FedPacket, with five-byte outer frame.

The existing Linux/glibc preload allocation meter brackets both Rust measured
regions using its historical H23 stderr markers; no Rust unsafe or FFI is used.
An intentionally allocated 4096-byte vector is a sensitivity control. The
benchmark fails if this allocation is missed, or if any allocation request
occurs in the warmed Rust regions. C# reports process managed requested bytes
for the end-to-end loop and thread-local requested bytes for the read-only
loop. These measures differ from RSS and kernel buffers. Timings are same-host
observations, with no threshold, whole-server speedup or production claim.
