# rs-directory-oracle — RS-H32 independent directory/discovery oracle

Drives the **unchanged production C# components** from authored action scripts and
compares the resulting bytes with the Rust `service::directory` module.

| Mode | C# component (unchanged) | Rust module |
| --- | --- | --- |
| `discovery <script>` | `DiscoveryResponder.ProcessRequest` + `DiscoveryProtocol` | `directory::discovery::{Engine, parse_request, encode_reply}` |
| `client <script>` | internal `LobbyHeartbeat` listing half on a mock `TimeProvider` and a scripted `HttpMessageHandler` (reached by reflection; the source is never modified) | `directory::client::{Client, Transport}` |
| `latch <script>` | `DiscoveryLatch` (internal, driven by reflection) | `directory::latch::Latch` |
| `probe <host> <port>` | unchanged client `DiscoveryEngine.ProbeTargetAsync` | `directory::discovery::Server` (via `examples/directory serve`) |
| `live <url> <name> <port> <secs>` | production `LobbyHeartbeat` over real HTTP | `examples/directory live` |
| `bench discovery|publish <n>` | report-only cost of the C# reply/publish path | `examples/directory bench|bench-body` |

## Commands

```sh
dotnet build tools/rs-directory-oracle/rs-directory-oracle.csproj \
  -p:NuGetAudit=false --disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false
cargo build --example directory                       # in src/Allegiance.Server.Rust

python3 tools/rs-directory-oracle/make_scripts.py    # author the scripts
python3 tools/rs-directory-oracle/check.py --write   # record the C# goldens + manifest
python3 tools/rs-directory-oracle/check.py           # strict: Rust bytes == C# bytes == goldens
python3 tools/rs-directory-oracle/live.py            # genuine lobby + unchanged-client probe
```

`check.py` takes the shared .NET test lock (`/tmp/allegiance-test-tiers.lock`); never
wrap it in `flock`. The manifest (`tests/Allegiance.Server.Rust.Tests/fixtures/directory/manifest.json`)
pins only files this task owns — the crate's `Cargo.toml`, `lib.rs`, ledgers and the glossary are
deliberately not pinned.

## What the scripts cover

* `discovery-echo` — nonce echo (empty, escaped, unicode), live snapshot drift, `udpPort`
  present/0/out-of-range, `hostLink` wired/wireless/unknown, escaped names.
* `discovery-refusals` — empty/ junk / truncated / wrong magic / wrong protocol / wrong member type /
  trailing data / control characters, plus the accepted forms: `{}`, absent members, case-insensitive
  names, unknown members, last duplicate wins.
* `discovery-rate` — a burst to the budget, drops beyond it, window restart at one second, and a
  malformed request that costs nothing.
* `client-publish`, `client-publish-tcp` — first publish, coalesce-window skips, lease refresh,
  dirty republish, player-count change, and the TCP-only body shape (`missions` omitted, not `null`).
* `client-failures` — 409 with a stale/foreign token, 5xx, network error, timeout, literal `null`
  body, unparseable body, then a successful publish.
* `client-expiry` — the directory drops the entry, the refresh is refused with 409, the token is
  cleared and the next tick registers fresh.
* `client-delete`, `client-delete-missing`, `client-delete-failures`, `client-delete-timeout`,
  `client-delete-none` — the escaped ownership query, a 404 that still counts as completed, the
  logged transport failure, the request timeout, and the idempotent second `Dispose`.
* `latch-membership` — slot growth past 64 recipients, duplicate adds, single and cohort removals,
  free-slot reuse, row truncation at the trim, clear and post-clear trim.

## Negative controls (compiled source mutants)

`check.py` copies the crate to `.scratch/`, applies one real edit and rebuilds:

* `retry-delay` — `DIRTY_INTERVAL_MS` 10 000 → 5 000 ms; caught at
  `client-publish [7].state.nextDeadlineMs`.
* `dropped-listing-field` — the `maxPlayers` member removed from the register body; caught at
  `client-publish [1].requests[0].bodyHex`.

## Live proof

`live.py` starts the unchanged lobby on loopback with disposable synthetic identities (max age 6 s,
sweep 1 s), registers the C# and the Rust clients with the same advertised facts, and compares the
public listings after removing the directory-assigned `id`, `registeredUtc` and `lastSeenUtc`. It also
runs the expiry/re-register sequence and one real UDP probe from the unchanged `DiscoveryEngine`
against the Rust responder. All evidence lands under `.scratch/rs-h32-live/` (never committed).
