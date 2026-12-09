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

The two negative controls compile scratch mutants: removing the owned pose
timing gate, and undoing H44's anchor-energy debit immediately after the
owned integration call. Neither changes a shared module. A control passes
only when the first differing tick, ship and expected field are identified.

The benchmark prebuilds literal packets, warms 200 actors, then sends 200,000
timed accepted poses per sample in five alternating fresh-process pairs.
Final accepted state must match. Rust allocation calls are measured by the
external glibc meter; C# uses its thread allocation counter. A separate
4,096-byte allocation validates that the meter is active. Timing is report
only. Results and full local logs go under `.scratch/rs-h56/`; the concise
public receipt is `docs/reports/RS_H56_FLIGHT_COMMANDS.md`.

Buy, swap and drop fixtures prove decoding and the sole
`route_to_rules_production` boundary. Their rules belong to RS-H49.
