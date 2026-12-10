# RS-H69C process proof (partial composition)

`allegiance-server --process-fixture <fixture.json>` starts the actual main
binary. The fixture supplies a frozen join-world projection and an optional
`server` object resolved by H17. `coldBoot: true` also loads the original core
and map through H19/H23 and registers H24/H36 worlds. Paths in the fixture are
relative to that fixture. Scripts containing frozen broadcast/export/pose
feeds are refused.

This is an incomplete process composition. Normal configured games are
refused before listeners bind. The cold world, join projection and H36 models
are not yet one live entity/rule/visibility/event world; ordinary flight,
combat, economy and rotation are not certified. H69C leaves that wiring open.
The report lists every remaining boundary; H69B's later coverage audit must
not be mistaken for implementing it.

```
cargo build --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked
src/Allegiance.Server.Rust/target/debug/allegiance-server \
  --process-fixture tests/Allegiance.Server.Rust.Tests/fixtures/process/process.json
python3 tools/rs-process-oracle/check.py --write
python3 tools/rs-process-oracle/check.py
python3 tools/rs-process-oracle/services.py
```

The checker builds both binaries it runs. It boots the production C# server
from the same operator fixture (with owned reflection only for the fixture's
map catalog, started stage and direct publisher path). It uses shipped C#
`TcpTransport`, `WebSocketTransport`, `UdpTransport` and wire codecs as the
client. No C# production or client code is edited.

The public synthetic core/map are copies of the pre-existing population proof
inputs. `Probe.cs` independently projects their production C# join world into
`fixtures/process/world.json`; it is adapted from H53's read-only probe, not a
new game implementation. `check.py` uses this versioned world and persistent
`goldens/process.json`, never scratch-only expected data. To regenerate the
world after an intentional input change, resolve the fixture's `artPath` and
run the owned C# `probe <operator-config>` mode under the shared .NET test lock.

The strict packet proof covers TCP and WS join plus same-seat resume, and UDP
fresh join (five connections). It compares packet boundaries and all bytes,
including checking original CRCs and recomputing CRCs after normalization of
only `SET_CLUSTER.Ship.Time` (message bytes 14–17) and `SHIP_STATUS.StateTime`
(bytes 20–23). Three compiled main-process mutants must fail with named scenario,
step and field: stdin EOF requesting SIGTERM, and discarding a parked seat
before fresh logon allocates another ship, and omitting the opt-in world's
periodic `SHIP_WARNING_UPDATE(218)`. The periodic control first proves the
unchanged C# client sees the same warning from both baseline processes.
Mutants compile outside the .NET lock; only .NET executions acquire it.

`check.py` also runs `services.py` with TCP, WS, UDP and discovery enabled in
one process, comparing ordered session packets, actual directory request
bodies, LAN replies, console output and process exits. The fixture has one
mission and `maxGames: 1`, so it has no player-game provisioning capacity;
it therefore does not claim player-created games. H69C's separate fake-lobby
proof covers claims and failed-request completion; successful world creation
still requires the missing world adapter.
Endpoint-assigned TCP/UDP/discovery ports and shutdown
counters are the only named service normalization. It reports missing/mismatched
payloads instead of deleting them. It drives real stdin commands followed by
EOF, then serves a UDP fresh join followed by TCP/WS cross-transport resumes
and reconnects before SIGINT. The reverse order also reaches C# periodic
traffic ahead of UDP LOGON; that failed observation is recorded in the report.

The full private-world UDP consumer currently sees extra C# periodic packets
before `ENTER_GAME`. The broader unchanged-consumer run intentionally stays
red for that difference. Use the additive `tools/rs-clients/process_launch.py`
and `process_smoke.py`; H70's original `rust`/`join_serve` backend remains the
default. Classic/Modern captures and private probe inputs stay in ignored
scratch directories.

The source manifest pins only this oracle's files, the new process-owned
Rust files/tests and its public fixtures. It does not pin shared Cargo/index,
ledger or glossary files, C# production sources, or the one additive H53
`replay_join` accessor. Signal handling is the pinned `signal-hook` flag API
with default features off; both Rust crate entrypoints forbid unsafe code.

Detailed run results and native/C#/H69A design attribution:
[process report](../../docs/reports/RS_H69A_PROCESS_COMPOSITION.md),
[parity rows](../../docs/parity/rs-h69-process.csv).


## H69C additions and explicit limits

The cold process fixture now regenerates `MISSION_BRIEFING_INFO(996)` from its
decoded core, side names and mission goals. It does not use the fixture's
compressed briefing as an input. Fixtures supplying only an existing `world`
projection retain the original opaque payload path. `server/briefing.rs` also
encodes H58's selected-plan view as `RESEARCH_BRIEFING(992)`; live research-plan
selection/completion is still part of the missing world composition.

```
python3 tools/rs-process-oracle/briefings.py --write
python3 tools/rs-process-oracle/briefings.py
python3 tools/rs-process-oracle/provisioning.py --write
python3 tools/rs-process-oracle/provisioning.py
python3 tools/rs-process-oracle/research.py --write
python3 tools/rs-process-oracle/research.py
```

The main checker runs both proofs, too. The briefing differential compares
**decompressed JSON bytes**, separately reports compressed identity, and passes
Rust frames through the unchanged C# decoders. Its persistent golden is
`goldens/briefings.json`; input strings, plans and numeric boundary cases are
synthetic. Brotli is the pinned pure-Rust crate, with default features off and
`std` explicitly enabled: C# Fastest's quality 1 and default window 22.

The opt-in `fixtures/process/research.json` supplies **uncompressed selected-plan
facts** through `researchBriefings`. The process calls H58's view and the Rust
producer at cold boot, then sends 992 immediately after the last bucket status,
before briefing text, as `Server.Lobby.cs:4600-4631` does. The C# proof sets only
those world facts; its unchanged `ResearchBriefingFor` and `SendSideTechToPeer`
produce the comparison. `research.py` compares ordered packets over TCP/WS/UDP,
then runs the unchanged browser transport companion and Classic/Modern HUD
consumers with both 992 and 996 required. Its expected data is persistent in
`goldens/research.json`; screenshots remain ignored. This fixture does not
implement live plan selection, completion or NPC production identities. A
selected-plan fixture containing same-side NPCs is refused before bind.
The three transport comparisons use public synthetic inputs. The HUD/browser
arms generate an artwork-backed world locally from the existing artwork path,
with zero initial miners, then compare both real processes. That world, its
selected-view facts, raw messages and PNGs stay ignored; the public consumer
receipt records only required briefing IDs and comparison success.

The directory worker now calls H64's persistent bounded HTTP client and H33's
enroller. Its fake lobby tests loaded proof and device approval, authenticated
registration, polling/claims, a failed ready POST followed by retry, fresh
signed-token canonical names, replay refusal, 0600 files and shutdown DELETE.
Every mutating HTTP request remains ordered and byte-exact after the named port
normalization. Read-only `/api/games` polls can straddle real timer boundaries;
all raw requests/counts are retained in scratch and their response contracts
are checked separately. Callsign polling has its own C# timer/client, so its
request sequence is compared independently. No production C# seam is added.
The persisted proof uses only disposable synthetic enrollment material.

`periodicOutput: true` is an **explicit fixture-only** opt-in to the H61/H62/H63
projection adapter. It acknowledges initial status/static/cluster deliveries,
then routes the fixed owners' keyed offers through H60. It reads the fixture's
current seat/static projection, not a complete live simulation. It is off for
existing fixtures: enabling it currently changes private UDP interleaving and
tick fields, and cannot certify the requested 14/14 comparison. No message is
removed from the consumer comparison. Authenticated reconnect and anonymous
identity admission remain named startup refusals; normal configured games
remain refused before bind. The full activation inventory and composition
owners are in `refused-settings.csv`.

H69C receipt: [process completion](../../docs/reports/RS_H69C_PROCESS_COMPLETION.md).
H69A's report and parity rows are retained unchanged.
