# RS-H32 — Rust server port: discovery and directory listing

Hermes lane; base `e5db8c2d`; frozen C# oracle `85ec8623`. No commits, pushes or
stashes; changes remain in the working tree. Report created at
**2026-12-07T12:15:07Z**. The per-item clocks below are `date -u` readings at the
boundaries of each stream (recovered from the recorded logs and artifact mtimes);
streams overlap.

## Brief items

| Item | Status | Start UTC | End UTC | Evidence |
| --- | --- | --- | --- | --- |
| 1. Discovery responder (`service/directory`) | done | 2026-12-07T12:15:07Z | 2026-12-07T12:31:00Z | `src/Allegiance.Server.Rust/src/service/directory/discovery.rs` + `json.rs`; `discovery-echo`/`-refusals`/`-rate` rows byte-equal; `tests/Allegiance.Server.Rust.Tests/directory_alloc.rs` warmed reply path = 0 allocation requests |
| 2. Directory client (register/refresh/delete, payload, schedule) | done | 2026-12-07T12:22:00Z | 2026-12-07T12:41:00Z | `src/Allegiance.Server.Rust/src/service/directory/client.rs`; 11 client scripts byte-equal; `tests/Allegiance.Server.Rust.Tests/directory.rs` (9 tests) |
| 3. Scripted differential | done | 2026-12-07T12:30:00Z | 2026-12-07T12:56:34Z | `python3 tools/rs-directory-oracle/check.py --write` then strict `check.py`: 13 scripts / 190 rows byte-equal (`check-write2.log`, `rs-h32-check-strict.log`) |
| 4. Genuine lobby + unchanged-client probe | done | 2026-12-07T12:45:00Z | 2026-12-07T12:49:03Z | `python3 tools/rs-directory-oracle/live.py`, transcript below (artifact mtime 12:49:03Z) |
| 5. Negative controls | done | 2026-12-07T12:40:00Z | 2026-12-07T12:56:34Z | `retry-delay` → `client-publish [7].state.nextDeadlineMs`; `dropped-listing-field` → `client-publish [1].requests[0].bodyHex` |
| 6. Performance note | done | 2026-12-07T12:48:00Z | 2026-12-07T12:51:59Z | `docs/reports/RS_H32_DISCOVERY_PERFORMANCE.json` (artifact mtime 12:51:59Z) |
| 7. Ledger and glossary | done | 2026-12-07T12:52:00Z | 2026-12-07T12:54:22Z | glossary bullet; 12 `changes.csv` rows owner `RS-H32` with `PENDING` (mtime 12:54:22Z); parity `docs/parity/rs-h32-directory.csv` (12:53:19Z) |
| Verification | done | 2026-12-07T12:57:00Z | 2026-12-07T13:19:43Z | full table below (last gate: strict oracle run 13:19:43Z) |

## What landed

`src/Allegiance.Server.Rust/src/service/directory.rs` (declared by one line in
`lib.rs`, indexed by `service.rs`) is the service plane:

- **`discovery`** — the UDP "Find Server" responder (`DiscoveryResponder.cs:1-218`,
  `DiscoveryProtocol.cs:32-162`). A strict, allocation-free request scanner binds
  the three request members with the source-generated contract's exact rules:
  case-insensitive names, absent `Magic`/`V` keep their initialised defaults (so
  `{}` is a valid request), a present wrong type or value is a silent drop, the
  last duplicate wins, trailing data and raw control characters are refused. The
  reply writer emits the C# contract's PascalCase members in declaration order
  with the C# default encoder's escape table (`"` `\` `&` `'` `+` `<` `>` `` ` ``
  as `\uXXXX`, the five short control escapes, everything from U+007F up as
  uppercase `\uXXXX` with surrogate pairs above U+FFFF), echoes the nonce
  verbatim (decoded and re-escaped), omits `udpPort` outside 1..65535 and always
  states the lowercased `hostLink`. The per-wall-second window restarts at one
  second, counts only well-formed requests and drops beyond the budget. `Server`
  owns the `0.0.0.0` socket (broadcast/unicast answers to the sender, best-effort
  multicast join, `MAX_DATAGRAM` = the C# receive buffer's 65536 bytes).
- **`client`** — the listing half of `LobbyHeartbeat.cs`: the register body
  (declaration order, camelCase, explicit `null`s for the non-ignored optional
  members, `Missions` omitted while absent, `passwordRequired` derived from the
  missions, the two derived game members `limitedLives`/`msArena` last), the
  ten-second coalesce window with the dirty rule and the lease refresh at the
  heartbeat interval, the 409 token drop and fresh re-register, the escaped
  shutdown `DELETE` (a 404 still counts as completed, the second `Dispose` is a
  no-op, transport failures and the request timeout share the C# catch path), and
  every named failure class with the C# log text. All scheduling takes `now_ms`;
  nothing sleeps. `Transport` is a seam: the scripted oracle drives it,
  `HttpTransport` is the plaintext loopback/LAN implementation used by the
  genuine-lobby proof (Content-Length and chunked bodies, short timeouts).
- **`latch`** — `DiscoveryLatch.cs:8-113`: one word per 64 recipients with
  doubling growth, slot reuse from a LIFO free stack, single and cohort removal
  (popcount subtraction over a mask), removal-version bumps and the rotation trim.

`src/Allegiance.Server.Rust/examples/directory.rs` is the proof driver
(`discovery|client|latch <script>`, `serve`, `live`, `live-expiry`, `bench`,
`bench-body`). No production backend is started; the module has no listener
except the explicit `serve` proof mode.

Native/policy classification: the ten-second coalesce window and the mission/slot
payload are native (`FedSrv/fsmission.cpp:21,5606-5621` and `:3983-4096`), the
protocol gate is native (`lobby/server.cpp:93,141-151`, carried by the unchanged
`LobbyProtocol.cs:36-52`), roll-call/expiry is native (`lobby/lobbyapp.cpp:426-446`),
and the datagram, its rate limit, the reply extras and the latch are C# port
policy (native LAN find is DirectPlay `EnumSessions`, `clintlib/clintlib.cpp:1561-1569`,
`WinTrek/introscreen.cpp:905`).

## Scripted differential (item 3)

`tools/rs-directory-oracle/check.py` regenerates every script twice — once through
the unchanged production components (`DiscoveryResponder.ProcessRequest`, the
internal `LobbyHeartbeat` listing half on a mock `TimeProvider` and a scripted
`HttpMessageHandler`, `DiscoveryLatch`; reached by reflection, no C# edit) and
once through the Rust module — and compares the canonical JSON dumps byte for
byte (`--write` records the goldens and the source/fixture manifest; a plain run
is strict).

```
Waiting for shared .NET test lock
client-delete-failures.script: 4 rows byte-equal
client-delete-missing.script: 4 rows byte-equal
client-delete-none.script: 1 rows byte-equal
client-delete-timeout.script: 4 rows byte-equal
client-delete.script: 5 rows byte-equal
client-expiry.script: 6 rows byte-equal
client-failures.script: 14 rows byte-equal
client-publish-tcp.script: 2 rows byte-equal
client-publish.script: 17 rows byte-equal
discovery-echo.script: 14 rows byte-equal
discovery-rate.script: 14 rows byte-equal
discovery-refusals.script: 16 rows byte-equal
latch-membership.script: 89 rows byte-equal
H32 independent directory/discovery oracle clean (190 scripted rows)
```

Covered: nonce echo (empty, escaped, unicode), the protocol/version and member
default rules, every silent drop, the rate window, live snapshot drift, the
optional `udpPort`/`hostLink` members, first publish / coalesce skips / lease
refresh / dirty republish / player-count change, UDP+WS on and TCP-only shapes, a
409 with a stale or foreign token, 5xx, network, timeout, `null` and unparseable
bodies, expiry then re-register, clean deregistration with an escaped token,
404-as-completed, a delete network failure and a delete timeout, and the latch's
growth / removal / trim / clear sequence.

## Negative controls (item 5)

```
negative control retry-delay: client-publish {'step': 7, 'op': 'setDirty'} field [7].state.nextDeadlineMs
negative control dropped-listing-field: client-publish {'step': 1, 'op': 'tick'} field [1].requests[0].bodyHex
```

Both are real source mutants compiled from a disposable copy of the crate
(`DIRTY_INTERVAL_MS` 10 000 → 5 000 ms; the `maxPlayers` member dropped from the
register body). The tree itself is never mutated.

## Genuine lobby and unchanged-client probe (item 4)

`python3 tools/rs-directory-oracle/live.py` starts the unchanged `Allegiance.Lobby`
process on loopback with disposable synthetic identities (no real deployment key,
hostname or credential) and `MaxAgeSeconds=6`, `SweepIntervalSeconds=1`:

```
lobby healthy on http://127.0.0.1:46825 (MaxAgeSeconds=6, sweep 1 s)
rust client: register=published delete=deleted
rust listing removed by its shutdown DELETE
csharp client: [lobby] heartbeat ok -> e402e83c2728416d8619bd7d8a1af334, 0 player(s)
C# and Rust listing JSON byte-equal after removing id, registeredUtc, lastSeenUtc
listing: {"address": "127.0.0.1", "coreFile": "PCore001.igc", "currentGames": 0, "game": null, "identityServerId": null, "location": "", "maxGames": 99, "maxPlayers": 0, "minClientVersion": null, "missionName": "RS-H32 Probe", "name": "RS-H32 Probe", "percentLoad": 0, "playerCount": 0, "port": 6073, "startTimeUtc": null, "verified": false, "version": "216"}
expiry: register=published(8dc38d) refresh=rejected-409() reregister=published(79f09c) delete=deleted(79f09c)
expired listing re-registered with a new id
discovery probe: {"found":true,"name":"RS-H32 Rust Discovery","address":"127.0.0.1","port":6073,"map":"PCore001.igc","players":3,"maxPlayers":16,"version":"216","udpPort":6074,"hostLink":"Unknown","magic":"allegiance-disc","version1":1}
unchanged DiscoveryEngine found every advertised field
lobby log: lifecycle connect + disconnect lines present
```

The identity fields the directory assigns are the only difference: `id`,
`registeredUtc`, `lastSeenUtc`. Every advertised fact — address, port, name,
mission, core, version, capacity, location, protocol version, the derived percent
load and the null optionals — is identical. The probe is the unchanged
`Allegiance.ClientCore.Game` `DiscoveryEngine.ProbeTargetAsync`, which also proves
the client's own nonce matching accepted the echoed nonce.

## Performance note (item 6)

`docs/reports/RS_H32_DISCOVERY_PERFORMANCE.json` (report only, no gate):

| Path | Rust | C# | Note |
| --- | --- | --- | --- |
| Discovery reply (221-byte reply from a 60-byte request) | 0.75 µs, 0 bytes allocated | 1.58 µs, 1 168 bytes | release Rust vs the Debug C# components; Rust writes into the caller's buffer |
| Listing build / publish | 3.52 µs body build, 0 bytes | 3.03 µs whole publish cycle, 3 000 bytes | C# row is `PumpAsync` including an in-memory HTTP exchange; both are microsecond-scale against a 50 ms tick |

## Deviation note

`DiscoveryLatch.TrimExcessIfWorthwhile` removes an empty row from its dictionary
inside the same `foreach` it is enumerating (`DiscoveryLatch.cs:99-105`), which
.NET rejects with `InvalidOperationException`. The port retires empty rows after
the walk (the intended effect) and the differential only trims while rows still
hold memberships, so no reachable path differs; the latch parity row records the
port-only reason.

## Verification

| Gate | Result |
| --- | --- |
| `cargo fmt --check` | clean (whole workspace) |
| `cargo clippy --workspace --all-targets --locked -- -D warnings` | clean (`Finished dev profile`) |
| `cargo test --workspace --locked` 3× (`TMPDIR=/tmp`) | every binary green in all three runs (incl. `directory` 9/9, `directory_alloc` 1/1, `wire_coverage` 1/1) |
| `cargo deny --locked check` | **not available**: `error: no such command: deny` (no cargo-deny on this host) |
| `dotnet build AllegianceCore.slnx` (`-p:NuGetAudit=false`, build servers disabled) | `0 Warning(s) 0 Error(s)` in 34.55 s |
| `tools/build-tools.sh` | `all 176 tool projects built`, 0 warnings / 0 errors |
| `tools/rs-igc-oracle/check.py` | **pre-existing failure**, proven not mine: `test_public_catalog_oracle_drift` differs in one catalog `Name` field (`e\u0301` in the committed fixture vs `\u00E9` from the tool on this host). A pristine export of base `e5db8c2d` (`git archive e5db8c2d`) produces the identical 347 572-byte output and the identical mismatch — a host ICU canonical-equivalence difference in a catalog collation case, unrelated to RS-H32 |
| `tools/rs-igc-oracle/check_h24.py` | `H24: 9 scripts regenerated; every canonical C#/Rust byte matches` |
| `tools/rs-cvh-oracle/check.py` | `OK (skipped=2)` |
| `tools/rs-oracle/bundles/check.py` | `bundle oracle: 19 hashed payload files match; manifest and SHA256SUMS match` |
| `tools/rs-oracle/schema/check.py` | `schema corpus clean: 4 file(s) match the shipped C# oracle` |
| `tools/rs-tcp-oracle/check.py` | `H25 independent loopback oracle clean` (+ control `frame-deadline`) |
| `tools/rs-ingress-oracle/check.py` | `H26 independent ordered ingress oracle clean` (+ control `wrong-rollback-charge`) |
| `tools/rs-output-oracle/check.py` | `H27 independent TCP output/mux oracle clean` |
| `tools/rs-udp-oracle/check.py` | `H28 independent UDP oracle clean: 91 scripts / 614 steps` |
| `tools/rs-udp-oracle/schedule/check.py` | `H29 independent UDP scheduling oracle clean: 55 scripts / 1626 steps` |
| `tools/rs-ws-oracle/check.py` | `H31 independent WebSocket framing/queue oracle clean` |
| `tools/rs-directory-oracle/check.py` (new, strict) | `H32 independent directory/discovery oracle clean (190 scripted rows)` + two named controls |
| `python3 tools/check-glossary-links.py` | `GLOSSARY.md link check OK (1592 distinct paths checked)` |
| `python3 scripts/parity-scorecard.py docs/parity/rs-h32-directory.csv` | `validated 16 rows` (all `test-only`, as intended) |

No C# seam and no change under `src/Allegiance.Server/`, `src/Allegiance.Core/` or
`src/Allegiance.Lobby/`, so the AOT publish and the fast tier were not triggered
(the brief's seam clause). `#![forbid(unsafe_code)]` stays.
