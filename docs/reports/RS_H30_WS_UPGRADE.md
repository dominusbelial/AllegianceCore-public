# RS-H30 — WebSocket upgrade and source admission

Hermes lane; base `0fc94701`; frozen C# oracle `85ec8623`. No commits, pushes or
stashes; changes remain in the working tree. Report file created at
**2026-12-07T01:29:14Z**; the first recorded workstream checkpoint (brief and
source review) is **2026-12-07T00:15:37Z**. All clocks are UTC from `date`;
workstreams overlap, so start/end checkpoints are recorded workstream bounds, not
sequential durations.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Upgrade (`net/ws_upgrade`) | done | 2026-12-07T00:15:37Z | 2026-12-07T01:25:29Z | `src/Allegiance.Server.Rust/src/net/ws_upgrade.rs`: HTTP/1 head parser, Kestrel status shapes, path, Origin, subprotocol, accept key, forwarded source, both rate-lease layers, handshake deadline; 14 module unit tests + 9 socket tests |
| 2. Scripted differential | done | 2026-12-07T00:31:04Z | 2026-12-07T01:58:40Z | 18 request scripts / **315 canonical rows** byte-equal between production C# Kestrel and Rust over real loopback sockets; goldens + source/control manifest |
| 3. Real socket loopback + unchanged client | done | 2026-12-07T00:31:04Z | 2026-12-07T01:58:40Z | Same scripts on both sides are real TCP; the unchanged `Allegiance.Core.Transport.WebSocketTransport` completes a real handshake against the Rust endpoint (199-byte normalized head, `connected=True`) |
| 4. Negative controls | done | 2026-12-07T01:05:21Z | 2026-12-07T01:58:40Z | Compiled source mutants in disposable scratch copies: `refusal-cases` row 38 field `[38].status`; `accept-basic` row 3 field `[3].source.live` |
| 5. Performance note | done | 2026-12-07T01:20:02Z | 2026-12-07T01:24:31Z | `docs/reports/RS_H30_WS_PERFORMANCE.json`: 5 fresh Release samples at 100/1000 upgrades; warmed Rust decide region 0 allocation requests |
| 6. Ledger and glossary | done | 2026-12-07T01:29:14Z | 2026-12-07T01:49:57Z | Glossary bullet; 11 test-only parity rows; 10 PENDING/RS-H30 ledger rows incl. the audit row; WORKTREE classifier |
| Verification | done | 2026-12-07T01:24:00Z | 2026-12-07T01:56:25Z | fmt/clippy/tests ×3, solution + tools builds, bundle/IGC/CVH/schema/H25/H26/H27 oracle checks, glossary/parity/content/hygiene |

## Implementation and scope

`src/Allegiance.Server.Rust/src/net/ws_upgrade.rs` is the upgrade/source slice of
`WebSocketServerTransport.cs:57-149` plus `WebSocketAdmission.cs:8-82` and
`WebSocketConfig.cs:7-69`. It is library code with a nonblocking std socket owner
(`Server::bind/accept_ready/read_ready/close/shutdown`), no async runtime, no
production listener entrypoint and no message framing. The simulation tick must
never call it (RUST_SERVER_PLAN.md §5).

Decision order is C#'s exactly: physical connection admission at accept, then per
request 429 (attempt quota), 404 (path/query/method), 403 (transport privilege),
403 (Origin), 400 (upgrade shape/subprotocol), 408 (handshake deadline), 429
(live/pending leases), 503 (uint32 id exhaustion), 101. Refusals write Kestrel's
exact head:

```text
HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\nDate: <RFC1123 GMT>\r\n\r\n
HTTP/1.1 101 Switching Protocols\r\nConnection: Upgrade\r\nDate: <RFC1123 GMT>\r\nUpgrade: websocket\r\nSec-WebSocket-Accept: <base64>\r\nSec-WebSocket-Protocol: allegiance-fed-v1\r\n\r\n
```

`Date` is the only clock-dependent byte; Rust formats the same RFC 1123 GMT value
from the caller's Unix clock (unit-tested against literals).

Parsing mirrors Kestrel's HTTP/1 grammar for the browser path: CRLF or bare LF,
`METHOD SP target SP HTTP/1.0|1.1`, one `Host` for 1.1, token header names, no
obs-fold, 32-header cap (431), 16 KiB head cap (431), 8 KiB request line (414),
percent-decoded path equality, any query string refused, absolute-form only with
a matching `Host` authority (Kestrel rejects a mismatch during parsing, before any
admission charge), `Connection` Upgrade token, `Upgrade: websocket`, a version
token `13`, exactly one valid 24-character Base64 key and exactly one
`allegiance-fed-v1` protocol. Origin is compared ordinally against the configured
allow-list with exactly one header. Plaintext is allowed only for explicit
loopback development, no proxy trust and both socket endpoints loopback.

Forwarding is one symmetric trusted hop (`ForwardLimit = 1`,
`RequireHeaderSymmetry = true`, cleared framework trust): only a socket peer in
`KnownProxies` with exactly one `X-Forwarded-For` value that parses as a single
address and exactly one `X-Forwarded-Proto` value applies; the forwarded scheme is
HTTPS only for `https`. Missing, extra, comma-listed, invalid or untrusted forms
are ignored exactly as the framework policy does (all differential cases).

Both admission layers use the shared IPv6 /64 budget key
(`transport::tcp_read::source_budget_key`, `SourceAddressBudget.cs:13-20`). Only
the physical layer receives exact proxy exemptions and they bypass only its
per-IP quotas (P1052 F1); every global, pending and tracked-source cap still
applies. The upgrade source table has no exemptions. Attempt windows reset
inclusively at the configured duration; leases promote once and release
idempotently. Kestrel's `MaxConcurrentConnections = MaxConnections`
(`WebSocketServerTransport.cs:71`) refuses a socket before the admission attempt
is charged; that is reproduced as a pre-attempt connection-cap check.

Steady-state parse/decide/respond allocates nothing: the head borrows the
caller's read buffer, headers live in a fixed 32-slot array, the response is a
fixed 256-byte stack buffer, the accept key is a stack SHA-1/Base64, and
admission lookups hit existing hash entries (a first-seen source allocates once).
The crate keeps `#![forbid(unsafe_code)]` and adds no dependency, feature or
lockfile change; Cargo.toml gains only the two owned test blocks.

Deliberate boundaries: framing after the upgrade, the send queue, TLS and
message semantics are later sessions. Kestrel's HTTP/2 preface rejection and
channel-request bodies are outside the HTTP/1 upgrade surface. The 408 branch is
unreachable through a real socket because Kestrel's `RequestHeadersTimeout` and
the transport's abort registration fire at the same instant; it is unit-tested at
the exact boundary and kept in `decide` for a caller that services requests
before its timer turn (documented in the oracle README).

## Scripted differential

`tools/rs-ws-oracle/check.py` regenerates every script against the unchanged
production C# listener and against Rust, requires byte-equal canonical dumps, then
requires fresh C# bytes to equal the saved goldens. Both sides use **real loopback
TCP sockets**; the client bytes are authored request scripts that can be split at
arbitrary points: one-byte dribble (`accept-dribble`), 7-byte chunking
(`accept-split`) and a head completed after a pause inside the deadline
(`accept-late-completion`).

Actual final output:

```text
accept-basic.script: 4 rows byte-equal
accept-dribble.script: 4 rows byte-equal
accept-split.script: 4 rows byte-equal
accept-late-completion.script: 6 rows byte-equal
handshake-partial.script: 5 rows byte-equal
handshake-timeout.script: 4 rows byte-equal
header-limits.script: 56 rows byte-equal
loopback-dev-off.script: 8 rows byte-equal
loopback-dev-proxy-configured.script: 8 rows byte-equal
next-id-overflow.script: 9 rows byte-equal
origin-list.script: 16 rows byte-equal
physical-attempts.script: 9 rows byte-equal
physical-cap.script: 6 rows byte-equal
physical-exempt.script: 8 rows byte-equal
physical-per-ip.script: 3 rows byte-equal
proxy-forwarded.script: 36 rows byte-equal
rate-attempts.script: 13 rows byte-equal
refusal-cases.script: 116 rows byte-equal
unchanged C# WebSocketTransport: handshake complete, 199-byte head
H30 independent WebSocket upgrade oracle clean
```

315 rows total across 18 scripts. Each row records the step, connection, action, outcome, status
line, response headers in wire order (`Date` value normalized, presence
recorded), body bytes, accepted peer id and resolved address, the charged
canonical source key, the physical key and both admission layers'
`attempts/live/pending/sources`. Canonical output is ordinal-key, two-space
UTF-8 JSON with a terminal LF. `tools/rs-ws-oracle/make_scripts.py` writes authored
inputs only. Source, fixture, golden and control hashes are pinned in
`tests/Allegiance.Server.Rust.Tests/fixtures/ws-upgrade/manifest.json`.

Coverage includes every P1048 positive and refused case (path, trailing slash,
query, empty query, POST, plain GET, missing/duplicate/empty/case-changed/port/
slash/unknown Origin, missing/wrong/duplicate protocol, version 12, short and
invalid key, missing Upgrade, Connection without the Upgrade token, two Hosts,
obs-fold, invalid header name, double space), the P1048b loopback-development rule
and its proxy-configured variant, every P1052 proxy/lease case, attempt-window
expiry, the connection and per-IP caps, the handshake deadline (silent and
partial head), and uint32 id exhaustion.

## Real sockets and unchanged client

Both differential endpoints are real sockets, so response bytes are compared on
the wire, not in memory. In addition, the unchanged production client
`Allegiance.Core.Transport.WebSocketTransport` (the same class the browser build
uses) is constructed from `WebSocketEndpoint.FromConfiguration("ws://127.0.0.1:<port>/game")`
and calls `Join` against the Rust endpoint; `ClientWebSocket` validates the Rust
`Sec-WebSocket-Accept` and the selected subprotocol itself, so a completed
handshake proves the 101 head and accept-key computation are valid to the
unchanged client. Its random RFC 6455 nonce and the ephemeral port are normalized
before the manifest hash.

## Negative controls

Two real source mutants are compiled in disposable scratch copies of the crate
(`.scratch/rs-h30-controls-*`, deleted afterwards); the tree is never mutated.

```text
negative control origin-case-insensitive: refusal-cases {'step': 38, 'connection': 10, 'op': 'response'} field [38].status
negative control source-lease-not-released: accept-basic {'step': 3, 'connection': 1, 'op': 'close'} field [3].source.live
```

The first changes the Origin comparison to ASCII case-insensitive, so the
case-changed Origin request is accepted instead of refused (403 → 101 at row 38).
The second drops the upgrade source lease release when a peer closes, so the
leased live charge survives the close (row 3, source live 1 vs 0). Both mutants
build from real source, run the same scripts and are named by script, row and
field.

## Performance observations

Report-only, same host, five fresh Release processes per cell, sequential
connections, identical request bytes on both sides. The measured upgrade region
is one raw TCP connect + request write + 101 head read; it includes kernel and
runtime cost, not a warmed full-server promise.

| Upgrades | Rust median / p99, µs | C# median / p99, µs | Rust decide median, ns | C# managed bytes/upgrade | Rust decide allocation requests |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 100 | 15.389 / 21.631 | 64.450 / 103.663 | 762 | 22,628 | 0 |
| 1000 | 15.098 / 22.702 | 59.882 / 106.188 | 771 | 22,683 | 0 |

The Rust decide region is `parse_head` + forwarded resolution + admission decide
+ accept key over pre-read bytes with no sockets; C# has no separable parse/decide
entry point (Kestrel's handler requires an `HttpContext`), so only the socket
loop is compared. The external Linux/glibc preload meter brackets that region:
**0 allocation requests** over 5,000 warmed decisions per sample, with the
one-request 4,096-byte sensitivity control observed. The
[performance receipt](RS_H30_WS_PERFORMANCE.json) records raw samples, host,
toolchains, flags, source/binary hashes and exact scope. No threshold, speedup or
production-server claim is made.

## Verification

| Check | Result |
| --- | --- |
| `cargo fmt --all -- --check` | pass |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | pass |
| `cargo test --workspace --locked`, 3× with `TMPDIR=/tmp` | **181 passed / 0 failed** each run, 3/3 |
| New `ws_upgrade` socket tests, 3× alone | 9/9 each run |
| New `ws_upgrade_alloc` allocation proof | 1/1 (0 requests in the warmed region) |
| Module unit tests | 14/14 |
| `cargo deny --locked check` | unavailable (`cargo-deny` is not installed); no dependency, feature or lockfile change |
| `dotnet build AllegianceCore.slnx` (`-p:NuGetAudit=false`) | 0 warnings / 0 errors |
| `tools/build-tools.sh` | all **174** tool projects built |
| Bundle / IGC H18–H24 / CVH / schema / RS-H25 / RS-H26 / RS-H27 oracle checks | pass: bundle 908 vectors / 19 payload files; IGC 14 tests (H19 38 inputs/162 tables, H21 39 catalogs, H23 45 streams); CVH 627 digests / 447 hulls / 143 stations; schema 4 files; H25 20 timelines; H26 26 scripts; H27 102 scripts / 100 tapes |
| H30 strict regeneration | 18 scripts / 315 rows byte-equal, unchanged client and both mutants pass |
| Glossary links / parity scorecard / content scan | pass: 1547 paths; 11/11 test-only parity rows implemented, 0 headline credit; no secrets/emails/home paths/private media |

Details, command clocks and raw counts are in the
[validation receipt](RS_H30_WS_VALIDATION.json). All .NET oracle runs took the
shared `/tmp/allegiance-test-tiers.lock`; oracle `check.py` scripts were never
wrapped in `flock`. Builds use `--disable-build-servers -nodeReuse:false` and a
writable task-local package cache.

## Ledger and hygiene

The glossary bullet and 11 test-only parity rows validate; no row earns
production gameplay credit (HTTP/WS is C# policy, not a native rule). Ten ledger
rows use commit **PENDING**, task owner **RS-H30**, empty implemented SHA and
pending Claude review; one is the classifier audit row, also assigned RS-H30. The
required classifier command (no Git index mutation):

```sh
python3 tools/rs-oracle/classify_changes.py --from 0fc94701 --to WORKTREE --audit-clean
```

Actual result:

```text
PENDING: no watched path changed (48 file(s) outside the watched set)
```

Public evidence is well below 2 MB (18 scripts, 18 goldens and the manifest total
under 1 MB). No secrets, personal emails, absolute home paths, private IPs or
private game data are added; the proof payloads are synthetic and the native
corpus is read-only. `#![forbid(unsafe_code)]` remains in the crate; only the
allocation test binary uses a counting global allocator. `src/Allegiance.Server/`,
`src/Allegiance.Core/`, client code, wire/schema lane paths, UDP lane paths and
journal/checkpoint/diff/state/tape paths are untouched. The supplied brief is
unchanged and untracked.

Final clock **2026-12-07T01:56:25Z** (UTC from `date`). HEAD remains **0fc947017**,
with no staged changes, commits, pushes or stashes. Protected C#/client/wire/replay
paths are unchanged; shared glossary/ledger additions preserve existing content.
All six brief items are done with run output above.