# RS-H62 pose oracle

Synthetic frozen-world tapes replay through the unchanged production C# server
(`BroadcastShipStates`, `BroadcastShipsUpdate`, `ViewerPoseCadence` and the real
publisher) and Rust `broadcast::pose::PoseProjector` through H60. Production C#
methods are accessed through existing seams/reflection; no production seam or
behavior change is required. H61 identity exports and H63 status/events are
excluded from this pose trace. Both native/port × status-gate combinations run;
the status gate does not change pose emission.

```
python3 tools/rs-pose-oracle/check.py --write
python3 tools/rs-pose-oracle/check.py
python3 tools/rs-pose-oracle/check.py --negative-controls
python3 tools/rs-pose-oracle/live.py
python3 tools/rs-pose-oracle/bench.py
```

Goldens, scripts and the owned-source manifest live in this directory, outside
scratch. Strict mode rebuilds both arms, compares every ordered frame as raw hex
including CRC, keys/guarantees, owner/mate latches, raw deviation/stamp float bits
and distance/tier age histograms, then compares the persistent golden and source
manifest. No shared source file is pinned. `--write` is an explicit fixture
refresh, never an automatic fallback in strict mode. The requested no-commit
lane leaves these new fixtures ready for the integrator to commit.

The seventeen tapes cover moving poses, the four P1089 combinations including a
failed build/retry and peer replacement, P1102 ripcord bytes without an
independent ripcord dirty trigger, starvation caught by the age floor, density
quota overflow with ties, moving parent/turret one-shot relay at ±1.5-second
edges, changing viewer sectors and 2-/4-side interest tiers with promotions. Rich motion
tapes exercise alliances, weapon reach, turns, mining, hull/shield/ammo/energy/ore
and both shared/legacy encoders.
Negative controls compile owned Rust source copies (floor deadline ignored;
quota off by one), and require a first divergence naming tick/recipient/ship/field.

`live.py` uses unchanged shipped TcpTransport and wire codecs for two clients
on opposite sides. Both send two SHIP_UPDATE poses. The opt-in `pose_script`
join harness feed waits for these inputs, then sends the actual Rust projector
frames through H60/H27; every received pose message must equal C# in order.
This proves pose projection and real TCP delivery for the frozen flight tape;
it does not enable or claim a production simulation backend.

`bench.py` alternates three fresh-process Release pairs at 200 moving ships and
200 recipients on 2/4 sides, with empty sinks and 1,000 warmup + 1,000 measured
ticks. C# includes its production ship-state/status wrapper plus reflective
entrypoints; Rust includes projection, CRC/publication and flush. The external
glibc meter counts Rust allocation requests over the measured loop and must
catch a deliberate 4,096-byte allocation. The focused test-only counting
allocator independently checks native/port × tiers on/off. Timing is local,
report-only, and includes fixture clock advancement; it is not a capacity gate.

Integration supplies frozen scalar views in sector registration order, unique
generation-qualified identities and current H50 visibility. Call `prepare`
before opening a publisher snapshot if validating membership separately;
`project` also validates before any offers. Correct invalid input and retry
using the same open builder (dropping an open H60 builder intentionally prevents
another begin). Call `take_relays` once per projected phase, before any viewers,
and `retire_peer` when a connection identity is retired. Keep the full stable ship-slot registry across phases. H63 uses `project_phase`
for pre/post mission-phase peer subsets so the other
phase keeps its latches; H66 can drain/merge the age windows without changing
pose stamps or cadence.
