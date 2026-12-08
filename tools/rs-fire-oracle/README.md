# RS-H41 fire and damage oracle

The `sim::fire` library owns fire timing against H40's actual mounted weapon
state and resource pools, muzzle/dispersion/intercept math, a reusable ballistic
projectile arena, H37/H38 combat detection and ordered dispatch, ship/shield and
static-recipient damage, eight-slot tracking, credit and environmental damage.
It adds no dependency or production backend. Production C# and clients stay
unchanged. The module's native/C# policy crosswalk is `docs/parity/rs-h41-fire.csv`.

Use `WeaponScratch::update` **in place of** H40 `update_mounted_weapons` at H36's
weapons stage. Calling both consumes resources twice. H40 deliberately discards
shot points and its interface is frozen, so the complete C# weapon cycle lives
here against its public `WeaponState`, mounted parts and energy/ammo fields.
No H35–H40 interface was edited. `Mount` supplies resolved local muzzle geometry,
side factors, gunner orientation/selection and same-sector blast command target.
The caller must refresh live metadata before each weapon leg.

`FireSystem` keeps stable caller identities and registration order while recycling
slots. Native queue owners call `resolve_hit` at their existing collision seam;
legacy owners supply their H37 colliders/support to `detect_and_resolve`. Publish
deferred movement with `get_mut` at the stage owner's original boundary.
`CombatSite`, `DamageSite` and credit callbacks run synchronously. A kill callback
may revive a victim; `receive` still returns `Killed`. The owner resolves current
dealer mission/side/player status at credit time and removes only still-dead
recipients. H42 owns missile/probe/mine bodies; blast callbacks pass through to
those owners. H43 owns docking, rescue and ejection; network/loot/economy are
outside this module.

Health consumes the **same shield fraction** H40 owns, passed by mutable reference;
resolve max armor, the first fully mounted shield and the matrix from current
static rows/side attributes. No second shield resource pool is required.
`BlastQueue` retains one batch recipient snapshot, the native 500-target and
independent 500-mine limits, live rechecks and FIFO secondary explosions. Resolve the current launcher side/experience for each
recipient through `current_launcher`: an earlier kill can increase the next hit
in the same blast.
Ordinary capacity growth is never a gameplay cap. Standalone and shared mission
damage clocks are distinct; the shared clock advances once per outer update.

```sh
python3 tools/rs-fire-oracle/check.py --write --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-fire-oracle/check.py --negative-controls \
  --core "$ALLEGIANCE_ARTWORK_PATH/PCore001.igc"
python3 tools/rs-fire-oracle/bench.py
cargo test --manifest-path src/Allegiance.Server.Rust/Cargo.toml --locked \
  --test fire --test fire_alloc
python3 tools/rs-fire-oracle/verify.py rust
python3 tools/rs-fire-oracle/verify.py managed
python3 tools/rs-fire-oracle/verify.py oracles
python3 tools/rs-fire-oracle/verify.py fast
```

Checkers own `/tmp/allegiance-test-tiers.lock`; never wrap them in flock. The
writable build cache is `/tmp/rs-h41-cargo`. `--write` refreshes owned sources and
synthetic goldens; strict mode rebuilds and rejects drift. The manifest never
pins shared registries, Cargo files, glossary, ledgers or other lanes' sources.
C# source digests are observations. Private static weapon records are processed
only in ignored scratch; public evidence contains counts/hashes, never decoded
records. There is no private-world recording in these fixtures.

The C# driver calls original `Weapon.Update`, `Model.Update`, `ReceiveDamage`,
`ResolveExplosion` and Sector's real collision resolver. Scratch Core injects
only receive-return, explosion-entry and impact observation callbacks. A second
executable links pristine Core and must match every public callback and final
state. The server's assist and partial-share loops are compiled verbatim from
`Server.Combat.cs` in scratch, with peer/score observation stubs; the surrounding
host policy is explicit proof plumbing, not a booted dedicated server.
No solver/weapon/damage arithmetic is mirrored in the C# adapter.

The live suite reuses **every one of 1,200** H36 combat clocks and control
updates. Synthetic weapon-bearing hulls let those inputs actually fire. Rust
runs H35 motion/H36 stages/H40 equipment legs, H39 body contacts with H41 damage,
and H41 projectiles with H37/H38 hits. C# runs the original corresponding model entrypoints. This is a controlled,
live-sourced synthetic-world proof, not authoritative private-world replay.
The raw bit/event stream includes per-tick RNG draw count; there is no tolerance,
quantization or NaN normalization. Gzip goldens and scripts keep evidence small.

Mutants compile real altered Rust source in disposable crates: consume an extra
dispersion draw, or apply hull damage before shield absorption. The checker
names the first tick/event/field. Working sources and expected goldens are never
mutated by a control. Library unsafe remains forbidden; the only Rust unsafe is
allocator forwarding isolated in `fire_alloc.rs`. The benchmark additionally
uses a Linux/glibc external allocator meter with an actual allocation control.

Benchmark scope: real weapon cycle, projectile construction/arena insertion,
H37/H38 detection, damage/credit recording and projectile retirement. Two rounds
per firing ship, 200 shooters + 200 targets at the large cell, repeated reset of
energy/ammo and target fractions. Movement, blast, formatting, boot and network
projection are excluded. Pristine C# uses the original private combat resolver
through a cached typed delegate and a no-op production site, without tracing or
scratch observation hooks. Five fresh processes/cell alternate arm order and
must have identical final state hashes. These are report-only local costs.
