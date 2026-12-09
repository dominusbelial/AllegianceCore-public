# RS-H63 event-output oracle

The C# arm calls unchanged production `Server` methods through reflection and
captures the real `BroadcastPublisher` offers. The Rust arm calls
`broadcast::events` through H60, composing H61 station/discovery/status exports,
H62 poses and H58 objectives. All inputs are synthetic public data. No C# seam,
new dependency, client change or production backend is needed.

```
python3 tools/rs-events-oracle/check.py --write
python3 tools/rs-events-oracle/check.py --negative-controls
python3 tools/rs-events-oracle/live.py
python3 tools/rs-events-oracle/bench.py
```

`--write` stores deterministic gzip traces under `goldens/`; strict mode
recomputes both arms and compares every recipient's ordered raw frame hex,
coalesce key and guarantee with those persistent files. Nothing required by
strict mode lives only in `.scratch`. The owned-source manifest never pins a
shared module/ledger/Cargo file. The no-commit lane leaves these files ready to
be committed by the integrator. `corpus.py` regenerates inputs, not outputs.

The schedule matrix exercises actual C# `BroadcastBeforeMissionUpdate` and
`BroadcastAfterMissionUpdate`, serial/parallel and pooled/legacy paths, native
and port poses, status gating, and all three initial stages. Started missions
publish their previous-tick ship prefix before combat; other missions publish
it after. Combat packets keep the pre-increment creation tick; the periodic
suffix uses the incremented tick. The Rust driver actually seals the native
pre-update H60 snapshot before capturing simulation effects.

`live.py` uses the existing `join_serve` scripted feed. Two shipped
`TcpTransport` clients join opposite sides and send two real SHIP_UPDATE
messages each, with movement and the AllWeapons button set. The hook waits for
these inputs before feeding computed Rust events into H60/H27. Received
messages equal the independently computed C# script, and every actual socket
input is audited. This proves projection and transport, not a wired simulation
backend (RS-H69 owns that).

The benchmark preconstructs projectile/shot inputs and caches direct C# production
delegates outside its timed window. It measures begin → 200 fire fan-outs →
complete/flush in both Release arms, with one recipient per side. JSON parsing,
reflection lookup and simulation construction are excluded. Allocation proof
also covers the broader periodic/status/pose composition.

The two controls compile mutations in disposable crates: bypass the ship cull,
and move mining feedback into the native pre-combat schedule. Strict comparison
must name their first differing tick, recipient and byte field.

Integration contract:

- H35–H58 freeze ordered scalar `World` inputs; H50 supplies visibility and
  Detected/DetectedChanged. Generation identity is independent of wire ID. Projectile owner mission/sector
  remain independent of the launcher's current mission/sector after transit.
- `Schedule` snapshots mission instances before update. Its explicit seal/begin
  callbacks belong to the caller's H60 builder lifecycle; a stage exception is
  contained by the existing host Step barrier.
- H63 `Events` owns fire dependency history, batch/flush boundaries, collision
  audiences, ordnance feedback and periodic output. Route H51/H53 lifecycle
  packets through `Events::send` so pending shots precede their boundaries.
- H61 remains the station identity owner via the `stations` callback; H58 owns
  objective state/encoding. Those rules are called rather than reproduced.
- `ShipStates` interleaves own/mate status, identity/loadout and NPC effects with
  H62's output. `PoseStage` stages H62 through a reusable H60 sink without a
  transport, then reoffers detached own/mate bytes in that order and ranked
  bytes after statics. No fixed owner accessor was necessary. H56 relay capture
  still occurs once before projection, through H62's existing API.
- The C# loop increments TickIndex after combat/rules. Seal gunfire, then
  `Events::set_tick` for the suffix. Keep peer removal/side/membership changes
  visible at the callback that observes them. Already captured pre-departure
  batches remain FIFO until completion; new effects exclude the departed peer.

The only unsafe code is the standard counting allocator in the standalone
allocation test target. The production crate retains `forbid(unsafe_code)`.
