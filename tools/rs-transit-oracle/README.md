# RS-H44 warp and ripcord

`sim::transit` borrows H43's actual `World` (ships, equipment and ordered sector
memberships). Register a generation-qualified `Flight` for each ship and retire
it with its H43 identity. Bind protocol IDs explicitly with `bind_identity` when
they differ from a handle's low short, and unbind retired non-ship identities.
The C# ripcord target is a wire-ID value: countdown resolution intentionally
rebinds that key after ID reuse, returning the new generation-qualified handle.
Resolve warps and immutable probe/station facts at load;
keep probe membership and peer registration order current through their owners.
`Flight.ripcord_factor` is the side's H19 `c_gaRipcordTime` (index 20), not one of
H40's four resource factors. Supply mission time and destination sector clocks.

H36 calls `aleph_pass` at the legacy aleph boundary. H39 calls `hit_warp` at its
native contact point; this intentionally bypasses the legacy pass's cooldown,
cone, layer and optional re-entry gates, exactly as `Sector.TickOrder` does.
H36 calls `countdown` at the original navigation boundary. After H40's
`inputs_with`, set the H35 input's `ripcording` from `Flight.ripcord.is_some()`;
H40's helper deliberately predates this owner and returns false for that field. Synchronous callbacks
may alter later participants. Each nested invocation needs separate `Scratch`;
H43 snapshot epochs defer recycled slots during traversal. Storage grows at a
new peak without limiting eligible objects or events.

H50 supplies `Site.can_see_warp` and the exact navigation-view revision (side
warp-discovery revision plus changed personal local-exit eligibility). `approach`
retains hits and misses until source/target/view changes. H45 owns actual AI
orders, goal visibility resolution and planner decisions. `Flight.goal` is the
already resolved current/accepted goal through the existing site seam.

Selection uses `Site.allied` (actual side groups), while continuation uses
`Site.friendly` (including the mission pair override).

H56 calls `request` for gated player requests, or `request_core` for the original
connection-agnostic NPC path. `Use::Queue` defers host teleport; a cancellation
before `drain_teleports` is observed. `Use::Retry` keeps active zero, and
`Use::Consumed` supports a host that performed the synchronous use itself.
`Site.launch` calls H43's station placement; hosts with real geometry supply its
bay and loaded speed. Resource pools are never duplicated. Session output,
cookie rotation, exports, owner/passenger packets and scoring stay with their
existing owners; the kernel reports their ordered semantic events.

C# sources, existing oracles and clients are read-only. `prepare.py` relocates
H43's observation-only scratch builder into this session's scratch, then adds
observations on original warp/membership/request/teleport branches. It does not
copy the transit decisions into the driver. A second executable links pristine
Core/Server; all non-observation rows and raw state must remain identical.
The shared H43 Rust adapter is imported by path. Two H42 proof-adapter snapshots
are mechanically checked by `rust_adapters.py`; their only changes are a module
path, a clock-rebase accessor for the otherwise private stage model, and the
H44 ripcord-active input handoff after H40's resource-only input helper. The
bridge publishes H44 InitClock to that actual H36 model, as well as H40. No
existing adapter or production interface is edited. The chain composes the existing
H35-H43 world, actual equipment, health and mission RNG at the same boundaries.
No production seam or dependency is added.

```sh
python3 tools/rs-transit-oracle/check.py --write --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-transit-oracle/check.py --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-transit-oracle/bench.py
python3 tools/rs-transit-oracle/verify.py rust
python3 tools/rs-transit-oracle/verify.py managed
python3 tools/rs-transit-oracle/verify.py oracles
python3 tools/rs-transit-oracle/verify.py fast
```

Checkers acquire the managed-test lock themselves; never wrap them in flock.
`--write` writes independently generated C# goldens only after C#/Rust and
scratch/pristine comparisons pass. Strict checks require all goldens and owned
source hashes. Shared and external sources are observations, never manifest pins.
Mutants compile actual skipped-guard and swapped-placement-draw source changes
in disposable crates. The first unequal tick/event/field is reported.

The live tape retains every clock/control of H36's 1,200-tick `v1/combat.json`
chain. Extra contact fixtures cross after the original combat snapshot. Ripcords run
through every recording delta across their full countdown; their active state
feeds the same H35 motion input. Recipients return from the holding sector on a
later scripted input, after the real zero crossing. The added sector has genuine
model membership. Its update/combat loop and authoritative replay of the original
private world are outside this controlled slice.
Private hull/station/probe and map records/traces remain in ignored scratch;
only counts and aggregate hashes are published.

The paired Release benchmark times original warp orchestration, including its
production C# diagnostic-string work; construction, tracing, serialization and
hashing are excluded. It alternates fresh process order, verifies exact final
pose/RNG state and measures warmed Rust requests using an external Linux/glibc
allocator meter with a real 4,096-byte sensitivity control. Managed bytes and
native allocation requests are different metrics. Results are report-only.
