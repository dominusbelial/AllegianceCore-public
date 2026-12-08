# RS-H43 dock, board and rescue

The owned `sim::dock` kernel preserves the C# ordered dock/board/leave/promote,
station and carrier geometry, approach planning, ejection and pod-rescue state.
It adds no dependency, service, runtime setting or production backend.

Resolve immutable hulls and H20 `Bay`/H38 `HullSupport` at asset load. Initialize
`World.sectors` in mission order and register generation-qualified opaque ship
identities in sector registration order. Supply the core's oxygen endurance,
exit speed, downed-shield constant and mission Started state. `Ship.equipment` is the H40 state, not a
second resource pool. H41 damage and H47 loot precede `eject`; the host retains
score/loot/money, upgrades, desired loadouts and transit ownership
through synchronous `Site` callbacks. H56 owns client-command authorization.

H36 calls `oxygen` only after its original Model forward-clock and docked/parent
phase guards. Call `Scratch.begin_tick` at the original forward Sector.Update
reset immediately before H39 ship contacts, **including each sector chunk**.
Pending drains survive that reset. `World.with_snapshot` defers retired-slot
reuse through nested callbacks. A sorted identity index serves lookup only;
sector lists retain the original traversal order. H39 calls `contact_rescue` without a distance
test; the fallback `rescue_pairs` adds the C# sphere test. Proximity latches both
participants; contact checks only the pod latch. Run station/probe fallback
passes and drain at the original host boundary. Keep one Scratch per nested
invocation; child and part snapshots use reusable nesting pools. Storage grows
at a new population/loadout high-water mark without dropping eligible actors.

The probe pass calls `Site.probe_allied` for actual Side.AllyGroup membership;
`Site.friendly` also includes the Mission.AlliedSidePairs override used by docks.
Launch servicing preserves the original part/repair/shield/afterburner/reload/
energy order. Promotion realizes H40 equipment on the new pilot, publishes the
byte-rounded mount callback, then restores raw mount/deadline accumulators.

For an allied request, `Site.dock_complete` runs the H43 `undock` or
`rehome_allied_pod` body after its original restock/redirect decision; commerce
resolves the buyable successor through `Site.redirect_hull`.

Station docks latch parent then children. Rescue placement moves the parent and
children, then latches children before parent. A normal dock stamps only the
parent's dock clock; rescue stamps the children too. Boarding assigns the turret
before the passenger callback. Promotion transfers siblings before demoting the
pilot. C# retains existing child relationships in EjectSurvivor; the native parent
ejection branch is an explicit C# policy, not an invented repair. Station berths
have no count limit in C#; `Full` is a turret-seat refusal. A destroyed station's
removal is supplied by its existing lifecycle owner.

```sh
python3 tools/rs-dock-oracle/check.py --write --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-dock-oracle/check.py --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-dock-oracle/bench.py
python3 tools/rs-dock-oracle/verify.py rust
python3 tools/rs-dock-oracle/verify.py managed
python3 tools/rs-dock-oracle/verify.py oracles
python3 tools/rs-dock-oracle/verify.py fast
```

Checkers acquire the shared managed lock internally; never wrap them in flock.
The C# driver invokes original Core and Server methods. `prepare.py` creates
ignored observation-only copies for station assignments, passenger changes,
gunner bindings, refusal labels and H42's blast observation. A second process
links pristine production Core/Server and must match after filtering only those
observations. There is no production C# seam or mirrored C# dock/rescue algorithm.
Refusal labels are diagnostics for branches that C# silently skips.

The live suite composes the read-only H42 proof adapter with H43 on the same C#
Mission, ships and RNG. Rust swaps the actual equipment state at ownership
boundaries and shares pose, health, clocks and the mission RNG. It reuses every
clock/control of the 1,200-tick H36 combat tape. Dock rows are observed before the
next pre-update relaunch. This is a controlled, live-sourced synthetic world,
not authoritative replay of the original private world or a running server.

Goldens contain exact ordered rows and raw float bits, without normalization or
tolerance. Owned manifests pin only H43-owned sources and fixtures. Existing
oracle/production sources are read-only dependencies, observed rather than
pinned. Private class records and traces remain ignored; publish counts/hashes
only. Mutants compile actual skipped-side-check/reversed-tie-order kernel edits
in disposable crates; working sources and expected outputs remain unchanged.

The report-only benchmark measures rescue detection/queueing plus original dock
latching, with reset work included. Host rescue placement, restock, scoring,
network delivery, construction, formatting and hashing are excluded. C# retains
its production diagnostic-string work. The allocator test separately covers
warmed rescue drains, docking, seat churn, promotion, ejection and oxygen. The
Linux/glibc external meter has an actual 4,096-byte allocation sensitivity control.
