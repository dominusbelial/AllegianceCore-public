# External consumer harness (RS-H70)

All four consumers accept the same **opt-in** selector:

```text
--server-endpoint tcp://HOST:PORT
--server-endpoint ws://localhost:PORT/game
--server-endpoint wss://HOST:PORT/game
--server-endpoint udp://HOST:PORT
```

Omit the selector to run the original C# in-process/default proof. No environment
variable, production setting, service, dependency or client assembly was added.
`--endpoint-help` documents the external mode without connecting. The selector
requires a port for TCP/UDP; WS/WSS also accept their standard default ports.
It rejects credentials, fragments, invalid ports and TCP/UDP paths or queries.
The shipping WS configuration policy still requires WSS outside loopback.

| Consumer | External mode |
|---|---|
| `p1051-browser-host` | Short transport companion probe using shipped client transports/codecs. It does **not** fabricate a browser directory or identity service. Chromium, enrollment and discovery still require the real endpoint's WS listener and lobby registration (RS-H69 gaps below). |
| `p1048-ws-proof` | Logon and join through the selected shipping TCP, WS or UDP transport. The original three-argument proof still boots its own C# process and checks canonical identity, replay refusal and ping. |
| `hud2-proof` | Freeze the received join, feed its actual packets through `ConnectionSession.ReplayPacket`, then call `Game1`'s existing pose gathering, snapshot and drawing pipeline. `--style Classic|Modern`, `--client-bin DIR`, `--capture PNG`. Both styles consume the same model; no HUD rule is copied. |
| `reconnect-fault` | One real `ConnectionSession` through an owned TCP kill-switch proxy; each `--rounds N` drop must resume the same seat within `--grace N`. Rust currently fails this check because `join_serve` does not call the resume owner. |

The browser companion can also require a real `--lobby-url URL` directory listing before connecting; no listing is synthesized.

Common options: `--client-version`, `--name`, `--side` (-1..5), `--timeout-seconds` (one bounded
connect/logon/join deadline), `--password`, `--ticket-file`, `--origin`, `--out`.
`--logon-only` stops at validated LOGONACK and skips graphics/fault injection.
UDP uses `UdpTransport` directly; a successful TCP fallback cannot pass a UDP
check. Consumers return nonzero on refusal, bad input, transport or deadline
failure. Never put identity tickets or private captures in public evidence.

## Build and launch

```bash
dotnet build tools/rs-clients -p:NuGetAudit=false
dotnet build tools/p1051-browser-host -p:NuGetAudit=false
dotnet build tools/p1048-ws-proof -p:NuGetAudit=false
dotnet build tools/hud2-proof -p:NuGetAudit=false
dotnet build tools/reconnect-fault -p:NuGetAudit=false
(cd src/Allegiance.Server.Rust && TMPDIR=/tmp cargo build --locked --example join_serve)
python3 tools/rs-clients/launch.py --backend rust -- \
  dotnet tools/p1048-ws-proof/bin/Debug/net10.0/p1048-ws-proof.dll \
  --server-endpoint '{server_endpoint}' --logon-only
```

The launcher reads the child's actual `port=N` announcement, polls the port
within `--ready-timeout`, substitutes `{server_endpoint}` in argv without a shell,
and waits at most `--consumer-timeout` for the consumer. Startup failure, consumer
failure, timeout, SIGTERM/INT and exceptions all terminate/reap the exact child and consumer. SIGTERM is
followed by a bounded kill fallback. Rust's existing harness has no application
SIGTERM drain handler; C# exits through `Server.Dispose`. No process is advertised
as a production Rust backend. The successful readiness connection consumes peer ordinal 1 in this fixed harness; directed export/pose fixtures must start their consumer ordinals at 2. The supplied fixtures have no directed feed. `--backend csharp` starts the same comparison server
in a separate process, mirroring the supplied logon/join templates and the H53 map boot. Custom Rust feeds/worlds are not automatically emulated by the C# comparison helper.

`fixtures/logon.json` + `synthetic-world.json` are literal public fixtures and
need no artwork for the Rust logon-only arm. `fixtures/join.json` is a template:
pass `--world .scratch/rs-h53-live/world.json` from the existing H53 local probe.
The launcher reads that world's reserved NPC IDs and writes a temporary runtime
fixture, without editing any tracked file. It refuses a join template with an
empty world. Artwork-derived worlds and raw captures remain ignored local data;
no private game data is embedded here. C# comparison boot requires the existing
artwork configuration.

## Short checks

```bash
python3 tools/rs-clients/check.py
python3 tools/rs-clients/smoke.py
# After the required H53 live run supplies its ignored local world:
python3 tools/rs-clients/smoke.py --world .scratch/rs-h53-live/world.json
```

`check.py` checks option rejection, startup deadlines, child death and cleanup on
consumer failure; it only parses/`--help`s the generated V3/V4 scripts. `smoke.py`
uses the shared .NET test lock, runs each consumer against fresh Rust and C#
processes, and compares received ordered message bytes. Join comparison normalizes
only SET_CLUSTER's server update clock (bytes 14..17) and SHIP_STATUS's state clock
(20..23), exactly as H53 does. Everything else is exact. No new oracle/golden or
shared-source hash pin is introduced; the expectation is the contemporaneous
production C# run. The scripts work on a fresh checkout after normal builds.

## Endpoint gaps for RS-H69

`examples/join_serve.rs` currently binds **TCP only**, on loopback and an ephemeral
port. Its dispatcher handles logon, position selection and logoff; optional H60–H63
feeds are fixture scripts, not the integrated game loop.

| Capability | Exact missing endpoint piece |
|---|---|
| WebSocket/browser | No HTTP Upgrade listener, `allegiance-fed-v1` subprotocol routing or binary WS frame dispatch to join/session output. No lobby registration/heartbeat or browser identity enrollment in this executable. |
| UDP gameplay | No UDP socket or Hello/Challenge/Confirm/Accept handshake and no datagram ingress/output scheduler in this executable. |
| Discovery | No LAN UDP responder or lobby directory registration in this executable. Do not manufacture a listing to make discovery appear to pass. |
| Reconnect fault | Socket EOF calls `JoinSession.leave`; it never parks/restores a seat through `session::resume`, so same-seat grace/token continuity cannot pass. |
| Full V3/V4 game | No authoritative flight/fire/rotation dispatch; long combat/rotation acceptance waits for H69's integrated endpoint. |

WS/UDP attempts must fail until those pieces are wired. Their library modules
already exist; this lane neither edits Rust `src/` nor extends `join_serve`.

## Generated V3/V4 handoff

Run `python3 tools/rs-clients/generate.py` to reproduce the six checked-in wrappers
under `v3v4/`. They were generated and help-checked, **not used to run V3/V4**.
They target an already running external endpoint and default to Release builds.

```bash
python3 tools/rs-clients/v3v4/hud-classic.py --server-endpoint tcp://localhost:6073
python3 tools/rs-clients/v3v4/hud-modern.py --server-endpoint tcp://localhost:6073
python3 tools/rs-clients/v3v4/browser-host.py --server-endpoint wss://example.com:443/game
python3 tools/rs-clients/v3v4/ws-proof.py --server-endpoint wss://example.com:443/game
python3 tools/rs-clients/v3v4/reconnect-fault.py --server-endpoint tcp://localhost:6073
python3 tools/rs-clients/v3v4/mcp-driver.py --server-endpoint tcp://localhost:6073 \
  --mcp-exe tools/allegiance-mcp/bin/Release/net10.0/allegiance-mcp \
  --commands .scratch/v3/commands.jsonl
```

MCP translates the URI to the **unchanged** `scripts/mcp_driver.py` positional
host/port interface. Create the command file first, wait for its `.ready`, then
append the V3/V4 owner's scenario/rotation commands and `quit`. The six scripts
are consumer entry points, not a claim that the long acceptance gates ran.
The browser wrapper is explicitly the transport companion; the existing actual
Chromium/lobby proof remains a separate acceptance prerequisite once H69 serves it.

RS-H69 adds an opt-in `launch.py --backend process` backend for the actual
`allegiance-server --process-fixture` executable. The original `rust` backend
still starts `join_serve`; its fixtures, defaults and options retain their
behavior. Build `main` first with `process_launch.py`, or use that new launcher
directly to select `--transport tcp|ws|udp`. It accepts the same `{server_endpoint}`
consumer argument substitution and populated local H53 `--world` input.

`process_smoke.py --world <local-probe.json>` compares those endpoints with the
production C# server through the existing consumers and H70 normalization,
including Classic/Modern captures and the real reconnect-fault adapter. Gaps
remain failed observations in its receipt; this does not certify H69B gameplay.
