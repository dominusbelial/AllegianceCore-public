# RS-H46A NPC economy jobs

`sim::jobs_econ` owns ore holds, target selection, mining arbitration, ore
pool regeneration/reporting, construction envelopes and layer completion.
H43's actual ordered world owns ship equipment and membership; H45 receives
`Jobs::goal` for navigation; H41 owns damage/death. The host supplies H48
credit/payday and H42 mine/probe creation callbacks. Calls are synchronous.
This slice adds no production backend, dependency, service or client changes.

Call `preplot` at the default-order boundary, `teleport_unload` in preplot
core, H45 navigation next, then `builder_controls` after navigation. Feed
native planner completion into drilling/layer completion. H39 calls
`builder_contact` for an autopilot drilling builder contacting its own rock;
`try_start_parked` retains C#'s zero-spin fallback. After H43 docking call
`dock_sale` from dock completion. Run `mining_tick` before `effects_tick` in
the sector's economy phase. Ore regeneration can complete a station before
mining contenders are gathered. H49 supplies successor station selection;
H50 and H51 own visibility/victory side effects through `station_created`.
The shared H43 replacement carries geometry and side; the host retains the
full requested static station metadata and consumed rock's raw hull fraction.

Each input handle includes the host mission/generation. Registration order
lives in H43 sector membership and ordered rock/edge lists. `Scratch` belongs
to one invocation; a synchronous nested invocation needs separate scratch.
Growth at a new capacity peak never drops a participant. Effects recycle
terminal slots, retaining chronological effect IDs. `retire_job` allows the
lifetime owner to recycle job storage after cancelling construction.

The C# driver links original production methods, with H45's observation-only
scratch instrumentation relocated to ignored H46A scratch. A pristine original
Core/Server executable independently cross-checks every public job row.
Fixture initialization calls original `PreplotMoveCore` before assigning job
targets, so drone complaint clocks are initialized exactly as normal creation.
Chatter, retreat decisions, repair and resupply belong to H46b. The economy
rules themselves consume no draws; the same mission RNG remains observable.

```sh
python3 tools/rs-jobs-econ-oracle/check.py --write --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-jobs-econ-oracle/check.py --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-jobs-econ-oracle/live.py
python3 tools/rs-jobs-econ-oracle/bench.py
python3 tools/rs-jobs-econ-oracle/verify.py rust
python3 tools/rs-jobs-econ-oracle/verify.py managed
python3 tools/rs-jobs-econ-oracle/verify.py oracles
```

The checkers acquire the shared managed-test lock internally. Never wrap
`check.py` in flock. Only owned files are manifest pins; observed original
source hashes are receipts. Public fixtures are synthetic, use raw float bits
and contain no private class records. Private inputs/transcripts remain in
ignored scratch; only counts/hashes appear in public receipts.

Construction progress uses absolute time: repeated `Update(now)` is
idempotent. The duplicate-progress negative control therefore doubles the
elapsed step in a compiled kernel. The other compiled mutant removes the
ore capacity clamp. Both must report their first different tick/ship/field.

Benchmarks time original Release mining and construction passes over ordered
miners and builders, excluding setup, serialization and state hashing. They
compare exact final state, report C# thread allocations and measure Rust
allocation requests with a Linux/glibc external meter, including a positive
control. Local report only; no rig or production performance claim.

The live extension preserves all 1,200 original combat input/control/clock rows
and adds a third controlled economy sector on the same Mission and RNG. The
original combat model pass remains unchanged; the new sector invokes original
job methods at explicit phase boundaries with scripted dock/kill events. Its
He3 value constant is set to 80 (unused by the original combat slice). This is
a controlled live-sourced extension, not an authoritative replay of a private
world. All full ordered transcripts compare raw byte-for-byte at runtime. The
public live golden stores the new job rows plus a full transcript SHA-256 per
tick; the complete trace stays in ignored scratch to meet the 2 MB evidence cap.

`ws_locked.py` runs the unchanged existing H30/H31 checker while seeding its
disposable control crates with the repository Cargo.lock. Fresh offline
resolution rejects its already-pinned yanked serde_core version; retaining the
frozen lock avoids that resolution change. No foreign source/pin is edited.
