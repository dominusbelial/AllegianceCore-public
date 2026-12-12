# RS-H30 WebSocket upgrade proof

One-off differential harness, not a deployable server. The C# side hosts the
unchanged production `WebSocketServerTransport` (real Kestrel, HTTP/1 only) and
drives it with raw client bytes; the Rust side hosts
`allegiance_server::net::ws_upgrade::Server`, the new upgrade/source slice. Both
sides use **real loopback TCP sockets**, and both dumps are canonical JSON of the
same fields.

```sh
export PATH="$HOME/.cargo/bin:$PATH"
export CARGO_HOME="$PWD/.scratch/cargo-home"
export TMPDIR=/tmp
dotnet build tools/rs-ws-oracle/rs-ws-oracle.csproj -p:NuGetAudit=false
cargo build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked --example ws_upgrade
python3 tools/rs-ws-oracle/check.py --no-build
```

`check.py` takes `/tmp/allegiance-test-tiers.lock` itself; never wrap it in
`flock`. `make_scripts.py` contains authored request inputs only — no expected
outcomes. `--write` refreshes the goldens and the manifest only after C#/Rust
equality.

## Deterministic counter sync (RS-F08)

The admission counters are observed, never guessed. Every op waits for the
server-side event that makes its `attempts/live/pending/sources` final, and the
wait is bounded (`BarrierMs`, 12 s): a missing event **fails the run** with the
step/connection/op and the counters it saw, instead of sampling early. There is
no "two equal samples" window and no tolerance; the recorded values and the
comparison are unchanged.

| Op | Event waited for |
|---|---|
| `connect` | the physical admission `live` increment (or the refusal's socket close), as before |
| `send` whose authored bytes complete a request head | the server's response head (peeked, never consumed), then: `101` → the `OnPeerJoined` callback (both leases are promoted before it); any other status → the physical lease release (the connection closes after a refusal) |
| `send` of a partial head | nothing: a partial head changes no server-side state |
| `response` | the join callback for a `101`; a refusal's lease release was already observed by the `send` |
| `close` | `OnPeerLeft`, then the source lease release, then the physical lease release (the connection middleware releases it after the request pipeline returns) |
| `stall` | for handshakes whose configured deadline expired during the stall, the aborts' lease releases |

The RS-H31 peer suite's `recv` follows the same rule (`Peer.cs`): it waits for the server's answer on the
socket, the frame's delivery to the site (the answer is "nothing"), the peer's retirement/close, or a gated
writer (which cannot write during the step) — never for a fixed window — and it stops reading once the
server's close frame is complete, so the transport's later FIN cannot flip the recorded `closed` flag.

The Rust side needs no change: `net::ws_upgrade`'s driver is a single-threaded
owner, so `accept_ready`/`read_ready` have applied every byte and every lease
before it reads `physical_counters()`/`source_counters()`.

`WSD_TRACE=1` prints one line per step to stderr, ending in `sync=<event(s)>`
(e.g. `sync=response(101)+join(4+2ms)`), so a failure names the counters and the
barrier that produced them. `check.py` runs the C# driver with the trace on and
appends the last traced steps to a mismatch message; the trace never reaches the
dump.

## Canonical rows

One row per scripted action: `step`, `connection`, `op`, `outcome` (`accepted`,
`refused`, `pending`, `refused-physical`, `closed`, `sent`, `stalled`), the status
line, the response headers in wire order (the `Date` **value** is normalized to
`<date>`; its presence is recorded), the body bytes (hex), the accepted peer id
and resolved address, the charged canonical source key, the physical key, and
both admission layers' `attempts/live/pending/sources`.

The `Date` header is the only clock-dependent response byte. Rust formats the
same RFC 1123 GMT value from the caller's Unix clock (unit-tested against literal
values); the differential normalizes the value because the two hosts run at
different instants. Every other response byte is compared exactly.

## What the scripts cover

- P1048 positive path: exact 101 head, `Sec-WebSocket-Accept`, selected
  subprotocol, one binary row per connection; single-byte dribble.
- P1048 refusals in C# order: 404 (path, trailing slash, query, empty query,
  POST), 400 (plain GET, missing/wrong/duplicate protocol, version 12, short or
  invalid key, missing Upgrade, Connection without the Upgrade token, two Host
  headers, obs-fold, invalid header name, double space), 403 (missing, duplicate,
  empty, case-changed, port/slash variants and unknown Origin; plaintext without
  loopback development; loopback development disabled by configured proxies).
- P1052 proxy/source rules: one trusted `X-Forwarded-For` + one
  `X-Forwarded-Proto` hop resolves the external address and keys both tables;
  missing/extra/invalid/comma-list/invalid-scheme forms are ignored exactly as
  the framework policy does. The physical layer's exact proxy exemption bypasses
  only its per-IP quota while the upgrade source table keeps no exemption.
- Leases: per-IP and global attempt windows with inclusive expiry, per-IP and
  total live caps, physical connection-cap refusal before any attempt charge, a
  released lease on close, and a released lease on uint32 id exhaustion (503).
- Timeouts: silent and partial handshake heads abort with no bytes at the
  deadline; the 408 branch remains in `decide` for a caller that services
  requests before its timer turn (Kestrel's own `RequestHeadersTimeout` and the
  transport's abort registration fire at the same instant, so a real socket
  cannot deterministically observe 408 — documented, unit-tested instead).
- Kestrel HTTP/1 parser boundaries: 431 (33 headers, >16 KiB head), 414 (>8 KiB
  request line), LF-only line endings, `HTTP/1.0` upgrades, percent-decoded
  paths, absolute-form targets (matching `Host` accepted, mismatched rejected).

## Negative controls

Two real source mutants are compiled in disposable scratch copies of the crate
(never in the tree): a case-insensitive Origin comparison and a missing source
lease release. Each must change a named field of a named script row:

```text
negative control origin-case-insensitive: refusal-cases <row> field <path>
negative control source-lease-not-released: accept-basic <row> field <path>
```

RS-F08 adds a third, counter-only control: an extra upgrade-source attempt
charge (`sources.attempts += 1` after the charged attempt), so the wire bytes
stay byte-equal and only `source.attempts` moves. It must fail strict with
`<row>.source.attempts`, the field the sampling race produced:

```text
negative control attempt-charged-twice: accept-basic <row> field <row>.source.attempts
```

## Unchanged client

`dotnet rs-ws-oracle.dll client <port> http://localhost` constructs the real
production `Allegiance.Core.Transport.WebSocketTransport` (the same class the
browser build uses) and calls `Join` against the Rust endpoint. A completed
handshake proves the Rust accept key and 101 head are valid to the unchanged
client; the Rust side prints the observed request head for the manifest.

Synthetic loopback payloads only: no credentials, private corpus files or media.

## RS-H31 — frames, send queue and backpressure

The same tool now carries the post-upgrade half. Modes:

- `peer <script.json>` — drives the unchanged production
  `WebSocketServerTransport` + `WebSocketSendQueue` on loopback with authored
  frame bytes and prints canonical rows (delivered messages, outbound frames,
  receipts, close code/reason, deadline outcomes). `make_scripts.py` writes the
  scripts and goldens under `tests/Allegiance.Server.Rust.Tests/fixtures/ws-peer/`.
- `logon-server` / `logon-client` — the unchanged C# client's real `LOGONREQ`
  against the Rust peer (`ws_peer serve-logon`) and against the production C#
  server, compared byte for byte.
- `peerbench <messages> <peers>` — report-only per-message round trip at 1 and 256
  peers; `bench_peer.py` writes `docs/reports/RS_H31_WS_PERFORMANCE.json`.

`check.py` runs both suites (upgrade, then peer), then the unchanged-client logon
and two compiled framing/queue mutants in scratch crate copies:

```text
negative control inflight-replaceable: replace-inflight <row> field <path>
negative control fragment-deadline-idle: fragment-deadline <row> field <path>
```

No manifest pins `src/net.rs`; only the lane's own files and the C# sources are
hashed.
