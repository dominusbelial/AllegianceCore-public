# RS-H56 flight dispatch proof

Run from the repository root:

```sh
python3 tools/rs-flight-oracle/check.py --write --negative-controls
python3 tools/rs-flight-oracle/check.py
python3 tools/rs-flight-oracle/bench.py
```

Each command acquires `/tmp/allegiance-test-tiers.lock` itself. Do not wrap it
in another lock. Builds use Release, `NuGetAudit=false`, `TMPDIR=/tmp` and the
existing Rust dependency cache. No private core or game data is needed.

`prepare.py` creates observation copies under `.scratch/rs-h56/`. The primary
C# arm calls the real datagram dispatcher with production Core; observations
record branch outcomes without changing their predicates. The baseline arm
uses unchanged Server and Core. Their packets, state, orders and RNG traces
must agree after removing the observation-only receipt/owner records. The
Rust arm calls `session::flight` with the existing H35/H40/H42–H47 owners.
The fixture adapter supplies static world facts and synchronous owner calls;
it is not a production server.

The 25 suites compare literal input bytes, branch receipts, ordered output
packets including CRC, raw floating-point state and deterministic draw count.
For generated echoes, C# first records the exact input, then replays the
frozen literal tape before Rust runs it. The 1,200-tick live suite extends the
existing combat/economy chain with isolated flight and ripcord actors and sends
the original combat pilot's quantized pose through flight dispatch every tick.
That accepted pose feeds the next combat step. It executes the existing combat
kernels and shared RNG, rather than playing back expected state. Only
H56-owned sources and fixtures enter this manifest.
The ten plain JSON/SHA pairs also run as Rust integration tests without .NET.

The four negative controls compile scratch mutants: removing the owned pose
timing gate, and undoing H44's anchor-energy debit immediately after the
owned integration call, accepting a buy without the docked gate, and dropping a successful swap echo. None changes a shared module. A control passes
only when the first differing tick, ship and expected field are identified.

The benchmark prebuilds literal packets, warms 200 actors, then sends 200,000
timed accepted poses per sample in five alternating fresh-process pairs.
Final accepted state must match. Rust allocation calls are measured by the
external glibc meter; C# uses its thread allocation counter. A separate
4,096-byte allocation validates that the meter is active. Timing is report
only. Results and full local logs go under `.scratch/rs-h56/`; the concise
public receipt is `docs/reports/RS_H56_FLIGHT_COMMANDS.md`.

RS-H56B extends `production-routes` to 93 named commands / 116 steps through
`TestProcessDatagram`. The public synthetic core contains priced hulls, a hull
successor and an incompatible weapon. Traces compare exact packet bytes and
order (including CRC), wallet/refundable-hull values, live equipment and cargo
rows, typed outcome labels and H47 treasure/draw results. An untouched third
weapon retains its sub-byte mounted fraction and nonzero loaded deadline across
swaps/drops; only changed homes are projected from the H49 wire slots. `production_cases.py`
also fails if a named case loses its intended branch: the 600→601 successor
refunds 930; money goes to the side (900/901/903) before ACK 900; swap/drop
echoes go to sector peers 900/901/902, including docked 901. The supplied wire
ship ID 901 cannot change authenticated ship 900's actor selection. Unknown
peers, pre-start swaps/drops, flying buys, bad requests, empty slots, parent /
ghost / dead / side / sector gates and exhausted swap budgets are explicit.
Buy remains available before start, matching C#.

`production_prepare.py` generates fixture-only C# plumbing under ignored
scratch from the existing driver. Checked-in C# stays unchanged; both arms
call the actual datagram dispatcher, and the pristine arm links unchanged
production Server/Core. Labels observe sends, diagnostics and the actual
post-call relay budget; they do not supply expected outcomes to Rust. The
original 1,200-tick flight chain still runs unchanged in the full checker.

The Site routing hook retains its arguments and now returns the existing H49
`Production`. This minimal return-type extension is required to call the public
rules and consume typed outcomes and reply bytes. The owner callback refreshes
live state; flight authenticates/gates, calls H49 and delivers its bytes. The
existing inventory callback projects successful state changes. H47's public
`DropAmount` and the existing treasure hook own the post-echo drop leg. No H49
rule, dependency or production backend changes.

```sh
python3 tools/rs-flight-oracle/production_alloc.py
```

This Release allocation proof warms the full routing path, then measures 1,000
accepted same-mount swaps (zero calls/bytes), 1,000 direct H49 buys and 1,000
routed buys (identical allocator calls/bytes). A large fixture-only relay budget
keeps swaps accepted. A separate 4,096-byte allocation per iteration proves the
external meter is active. Fixture/trace construction is outside the interval.
Only the existing H49 request allocations are allowed; no timing claim is made.
