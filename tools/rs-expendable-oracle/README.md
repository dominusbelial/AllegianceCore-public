# RS-H42 missiles and expendables

`sim::expendable` ports the C# missile, mine, chaff and probe bodies. It adds no
runtime dependency or production backend. Native rules and explicit C# policies
are listed in `docs/parity/rs-h42-expendables.csv`; the receipt is
`docs/reports/RS_H42_MISSILES_EXPENDABLES.md`.

Resolve H19 immutable rows once through `MissileType::from`, `MineType::from`,
`ChaffType::from` and `ProbeType::from`. Resolve the probe's positive projectile
ID through the existing static table and supply its H20 scaled `wepemt` frame.
Use `Launch::from_ship` for the original extrapolated missile origin and inherited
velocity; `prepare_launch` preserves magazine readiness, early-player duds and
normalized/requested lock handling. The host retains mounted-part, cargo reload,
seat/ripcord/dead-state and live target eligibility ownership. Chaff emission
accepts the original optional resolved hull frame and up kick.

`Expendables` recycles slots separately from registration order. Its opaque u64
identities must contain the caller's mission/generation identity, not a reusable
wire short alone. Host membership is rechecked after every synchronous callback;
external retirement is collected without duplicate notifications. Advance bodies
at the original H36 phases and publish deferred movement at that owner's existing
boundary. Missiles consume **no seeker draws**; probes consume two birth draws,
two per dispersed shot, and chaff one draw per missile targeting its deployer.

`CombatPass` uses unchanged H37/H38 detection and exposes one ordered contact list
for **both** ordnance owners. Dispatch projectiles through H41 `FireSystem` and
missiles through `Missile::impact`; the H39 native queue can call the same impact
seam directly. Route `Site::receive` to the same H41 health/shield/track pool as
weapons. Route `Site::explosion` to H41 `BlastQueue`, including FIFO secondary
missile blasts and mine-strength reduction. `retire_dead` rechecks current health
after callbacks. Capture eligibility and warp scheduling remain the existing
station/transit owner's synchronous seams.

Probe scanner geometry preserves signature/GA/range and asteroid LOS without
building a per-query array. The host supplies current target metadata, ordered
candidate views and scanner membership. `reveal_on_firing` implements predictable
knowledge and the allied-vision policy; `Probe.seen_by_all` retains its retry state.
`probe_notice` reuses caller text/packet buffers and the existing H10 CHATMESSAGE
encoder/H08 CRC. `reject_inside_asteroid` runs after registration and before export,
so construction activation and removal notices retain their original order.

```sh
python3 tools/rs-expendable-oracle/check.py --write --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-expendable-oracle/check.py --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-expendable-oracle/bench.py
python3 tools/rs-expendable-oracle/verify.py rust
python3 tools/rs-expendable-oracle/verify.py managed
python3 tools/rs-expendable-oracle/verify.py oracles
python3 tools/rs-expendable-oracle/verify.py fast
```

Checkers own the shared managed test lock; never wrap `check.py` in flock.
`--write` refreshes owned synthetic goldens and source hashes. Strict mode rebuilds
both arms and rejects drift. The manifest pins only H42-owned files; C# source
hashes are observations. No Cargo registry, ledger, glossary, shared module index,
other oracle or private corpus record is pinned or copied into public fixtures.

The C# driver calls original production entrypoints and compiles the original
`Server.ProbeNotifications.cs` unchanged with ordered peer/send observation stubs.
Scratch Core adds exactly one explosion-entry observation; a second executable
links pristine Core and must match every other callback and state bit. Diagnostic
console logging is suppressed in both arms. There is no mirrored C# seeker,
spoof, damage, mine, scan or firing algorithm, and no production C# seam.

The live tape extends all 1,200 clocks/control updates from the H36 combat fixture
with H35 motion, H36 phases, H40 equipment, H41 weapons/projectiles/damage and H39
body contacts in **one controlled synthetic world and one RNG stream**. Added
missile/mine/probe/chaff actions run at explicit tick boundaries. H42 damage uses
the same ship health and shield pools as H41. Full active state includes weapon
clocks and all eight damage slots; retired objects remain covered by the ordered
retirement events. This is a live-sourced controlled world, not an authoritative
replay of the original private world or a production server.

Private classes execute only in ignored scratch and publish counts/hashes.
Compiled extra-seeker-draw and skipped-spoof mutants run in disposable crates;
working sources and expected outputs are never mutated. The allocator test alone
contains unsafe forwarding; production retains `#![forbid(unsafe_code)]`.

The report-only benchmark measures original guidance updates plus mine strength
wear after warmup, with fresh paired processes and exact complete final states.
Boot, construction, formatting, hashing, collision and networking are outside
that timing. An external Linux/glibc allocation meter brackets the Rust loop and
has a real one-call positive control. The separate allocation test also covers
probe bursts, notices, slot churn, mine contacts and H37/H38 detection.
