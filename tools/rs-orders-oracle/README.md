# RS-H45 orders and flight AI

`sim::orders` owns command slots, player queue transitions, typed/dispatch
legality and command defaults, the native scalar waypoint planner, legacy
steering/docking, target visibility, NPC ripcord intent and wingman flight/aim.
H46 owns job/default-target selection, H56 owns packet admission and projection.
No production backend or dependency is added. C# and clients are unchanged.

`navigation::Navigation::plot` borrows the actual H43 `World` and H44 `Transit`.
It writes the same H40 equipment controls and state that H35 motion consumes.
A replacement order rearms H44 through same-identity public Flight registration,
preserving every public handshake/ripcord field and clearing only its private
route cache; no foreign accessor is added. Supply effective side factors, live target geometry/objective, ordered filtered
obstacles, H50's warp visibility/view, native friendly-cluster facts and bays
from H43. The legacy dock option distinguishes no geometry from a resolved class
with zero bays. Native bay extraction retains C#'s 64-bay limit. Growth at a new
scratch peak never drops eligible ships, edges or obstacles.

Call at the original plot boundary. Resolve target `Present` with separate
death/dock checks and `can_see` (own/side-seen before personal scanner, fourfold
rear displacement, signature and H50 LOS). Goto permits hostile ships;
combat rejects allies and uses its separate three/five-second sight memory.
`travel::warp_chase` and `goto_tick` preserve accepted-attack pursuit, periodic
reacquisition and priority interruption. `combat::Combat::plot` returns synchronous release/investigate/retarget actions;
apply them before movement. H41 still owns firing and damage. `Slots` takes
generation-qualified owner references, while changed-event equality deliberately
uses C#'s wire type/id rule. Completion remains reference-based. Slot callbacks
are synchronous; acquire a replacement buoy before releasing its predecessor.
Use queue `_with_site` variants when buoy lifetime callbacks are needed.

Do not invent command priority or a general slot expiry. Explicit writes replace
orders; only the real-player queued slot has C#'s server-owned `>=15 s` timeout.
Training keeps its four-slot ownership/cascade and timeout exemption. Multiplayer
`SetCommand` itself handles current/accepted only; the other typed goals and
queued properties remain distinct, as in C#.

The proof links original production C# methods. Batched class fixtures submit
one copy of each byte-identical hull row to the original loader; conflicting
IDs still fail. This fixture setup is identical in both C# arms. `prepare.py` relocates H44's
observation-only Core/Server instrumentation into ignored H45 scratch and adds
one returned-`NativeGotoPlan.Execute` observation. It changes no decision. A
second executable links pristine Core/Server; all non-observation rows must
match. The Rust driver imports H43/H44 proof plumbing read-only. `chain.rs`
retains H44's combat bridge and extends the same ships/equipment/RNG, with one
native carrier and one legacy player ship. All 1,200 original combat clock and
control rows remain present. The original C# model update computes their
autopilot controls; Rust supplies those controls at the matching motion boundary.
Far-separated added ships avoid unported NPC work; this is a live-sourced
controlled slice, not an authoritative replay of the private original world.

```sh
python3 tools/rs-orders-oracle/check.py --write --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-orders-oracle/check.py --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-orders-oracle/live.py
python3 tools/rs-orders-oracle/bench.py
python3 tools/rs-orders-oracle/verify.py rust
python3 tools/rs-orders-oracle/verify.py managed
python3 tools/rs-orders-oracle/verify.py oracles
python3 tools/rs-orders-oracle/verify.py fast
```

Checkers acquire the shared managed-test lock themselves; never wrap them in
`flock`. `--write` accepts independent C# goldens only after Rust and pristine
comparisons pass; strict mode compares gzip bytes after decompression and owned
source hashes. Shared files are never manifest pins. Raw f32/f64 bits, signed
zero, field order and RNG operations are exact. The comparator stops at the first
different tick, ship and named planner field. Private hull/drone records and
traces remain ignored; only counts and aggregate hashes are published. A legacy
orphan drone hull reference is evaluated on a public stand-in for these
hull-independent default operations; this does not claim that it can spawn.
The 1,500-step seeded grid uses a pinned generator/seed/input-hash recipe in
place of a duplicate input archive to keep public evidence below 2 MB.

C# Dodge and diversion consume **zero random draws**. The requested dodge-draw
swap has no matching source operation. Its explicit replacement control reverses
two equal-time dodge candidates in a compiled kernel, exposing the first
different movement button while preserving zero draws. The other compiled
mutant skips target validation. Neither changes goldens.

The Release benchmark times original `NativeGotoPlan.Execute` plus waypoint
refresh over 200 ordered ships with pre-resolved geometry. Both arms run 100
warmup and 1,000 measured ticks in fresh, alternating process order. Setup,
serialization and hashing are excluded; final planner states must be byte-equal.
Managed bytes and external Linux/glibc allocation requests are separate metrics.
The 4,096-byte positive control verifies the Rust meter. The independent warmed
allocation test also exercises world navigation, slots and queue expiry over
200 ships. These are local report-only measurements, not rig or promotion proof.
