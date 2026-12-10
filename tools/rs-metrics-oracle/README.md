# RS-H66 metrics oracle

Run from the repository root:

```sh
python3 tools/rs-metrics-oracle/check.py --write --parsers --negative-controls
python3 tools/rs-metrics-oracle/check.py --parsers --negative-controls
```

Strict mode reads `scripts/`, `goldens/` and `manifest.json` here. It never
regenerates them or reads an expected artifact from scratch. Delete
`.scratch/rs-h66/oracle` before a strict run to prove that boundary. `--debug`
uses a Debug Rust driver during development; default is Release. `--no-build`
requires both drivers already built. The manifest pins only this lane's files,
never a shared module declaration, Cargo manifest/lock, glossary or ledger.
No dependencies or production C# seams are added.

`prepare.py` compiles the **original C# telemetry bodies**, freshly read from
Core/Server on every build. Namespace changes isolate them from the referenced
production assemblies. Clock, GC and pool observations are replaced with
script adapters; the real logging, aggregation, formatting, suppression, queue,
rotation and serialization code runs unchanged. A few standalone output
statements are extracted with their expressions bound to sampled owner facts.
Generated C# lives only in `obj/metrics-source/`. `Scaffold.cs` supplies unrelated
Server world/transport fields, not telemetry algorithms. `ScriptThread` defers
the console worker; the driver explicitly drains the real bounded queue. Any
attempt to sleep throws. Pool completion and wall/UTC/simulation time are
scripted independently. Nanosecond Stopwatch tapes check the 100ns TimeSpan
truncation boundary separately from raw bucket durations. Play-log disk I/O
runs the original bounded worker with a UTC sample per dequeued entry, including
a batch crossing December into January. This is a deterministic output proof, not a runtime
scheduler or production-host proof (H69/H71).

The Rust arm calls `service::metrics`; H62 supplies its existing public
`AgeWindow` and `take_age_windows`, H63 its event counters, and H64 its ordered
play-entry serializer. H64's live play writer samples SystemTime internally;
H66's bounded `rotated::Sender/Drain` supplies the same rotation with an injected
UTC clock and performs disk work only on the drain side. The host owns that
worker. All capture bytes remain outside the wire CRC. No production main,
listener, client, parser or simulation owner changes.

Broadcast reports distinguish the telemetry peer table from the host's viewer
registry: retiring telemetry alone does not remove the viewer's tracked-pair
contribution. Console top peers break ties by id. The CSV follows the frozen
peer snapshot order for ties. The default order index reproduces CLR 10
ConcurrentDictionary bucket chains, growth, retirement and clear, independently
checked against the real CLR at 1/4/64 boot processor counts. Processor count is
sampled only at construction; `snapshot_order` also accepts a frozen owner order.
All cold formatting uses the C#
15-significant-digit custom-number buffer and decimal midpoint rounding;
round-trip JSON preserves signed zero. The typed JSON receipt tree preserves
property order and calls the existing System.Text.Json-compatible escaper.
Typed UTC tokens retain all seven fractional digits; H64 entry serialization is
reused with only its millisecond date tokens replaced. Pod destination selection
uses frozen directed graph and station observations, with the C# owner
registry's stable ties; it issues no movement or docking commands.

The 23 tapes also cover the profiler/broadcast boot gate, strategy research
prefix, bounded console drops, 101 receipt-write failures, monthly byte caps,
suppression bursts, completed matches, full-precision admin JSON, and nonzero
runtime/transport windows. `parsers.py` calls the unchanged WS, P819, P907, P928, play-log and server-index
consumers. For scripts that also start servers/load, it executes their **original
parser-only AST or shell blocks**, without running the load generator. It checks
nonzero transport/tick records, pod/skills output and completed matchups. The
original P907 LocalHostProof crash-log filter runs as compiled C#; all 14 parser
entry points compare identical C#/Rust results. The
P819 map/worker-only helpers (`position_geometry`, `p821-copied.py`,
`p821-summary.py`) parse proof/client data rather than this server telemetry;
no client-side output is synthesized. See the report's consumer inventory.

`mutants.py` builds isolated copies of the Rust production code, changes a
CSV column order and a suppressed-count value, and requires file/line/field
localization. A surviving mutant fails the check. It never edits production
sources, existing oracle directories or a shared manifest. .NET executions
acquire `/tmp/allegiance-test-tiers.lock` **inside** the runner; do not wrap
`check.py` in `flock`.

All tapes contain synthetic public facts. No artwork, private game data,
credentials, personal addresses or external network service is needed by this
oracle. Native Allegiance had no CSV/JSONL telemetry; per-family C# P-task and
native-counter/log provenance is in `docs/parity/rs-h66-metrics.csv`.
