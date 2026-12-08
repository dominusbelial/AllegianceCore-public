# RS-H40 — Rust server port: ship parts and resources (mount slots, shield/energy/fuel/ammo, cloak, cooldown, reload)

Started **2026-12-07T22:27:52Z**; finished **2026-12-08T00:50:14Z** (UTC, actual `date` readings in the
receipts). Base `410e5a0e`; lane-mac lane; no commits, pushes or stash — changes remain in the working
tree. The five-hour cap is respected (≈2 h 22 m). Production C# and clients are unchanged; no Rust
process backend is enabled; no new dependency was needed (the brief's stop-condition never triggered).

## Brief items

| # | Item | Status | Evidence (actual run output) | Start UTC | End UTC |
|---|------|--------|------------------------------|-----------|---------|
| 1 | Equipment in `src/sim/equipment*` | done | `src/Allegiance.Server.Rust/src/sim/equipment.rs` (+ one additive line in `src/sim.rs`): mount slots/legality, per-part state, hull-only mass, shield/energy/fuel/ammo, cloak, cooldown/reload timers, first-fire eligibility; `cargo test --test equipment` 4/4, `--test equipment_alloc` 1/1 (zero steady-state allocation at 1 and 400 ships) | 2026-12-07T22:28:03Z | 2026-12-08T00:47:30Z |
| 2 | Differential tape `tools/rs-equipment-oracle/` | done | strict `check.py --negative-controls --core …/PCore001.igc`: smoke 15 steps `1107a290…`, scripted 213 steps `f9a3a9dc…`, live 10,800 rows `05cdf66b…`, slot-layouts 447 hulls `d809f1e8…`; "all C#/Rust canonical bytes and owned source/golden hashes match" | 2026-12-07T23:05:00Z | 2026-12-08T00:44:33Z |
| 3 | Live-sourced run (RS-H36 1,200-tick `v1/combat.json`) | done | the public RS-H36 live fixture (provenance `tapeSha256 90b5b019…`, seed 74004, 2,685 selected frames) re-targeted onto synthetic weapon-bearing hulls; 10,800 rows bit-equal C# vs Rust; 8,049 active-weapon events, 4,197 cloak-on rows, ammo 180→118 | 2026-12-07T23:50:00Z | 2026-12-08T00:44:33Z |
| 4 | Integration with RS-H35 motion + RS-H36 stages | done | the Rust driver runs every tick through `stages::Mission::update_sector` with the equipment legs at the `SHIP_PARTS` stage points; H35 `execute_move` consumes the equipment mass and afterburner fuel; mass/velocity/position rows bit-equal in all three tapes | 2026-12-07T23:20:00Z | 2026-12-08T00:44:33Z |
| 5 | Negative controls | done | compiled mutants (disposable crates, tree never patched): `swapped-reload-cooldown-order` caught at step 150 / ship 0 / field `ammo` (expected `00b4`, actual `0000`); `wrong-mass-contribution` caught at step 0 / ship 2 / field `mass` (expected `40200000`, actual `40400000`, ULP 2097152) | 2026-12-07T23:58:00Z | 2026-12-08T00:44:33Z |
| 6 | Performance note | done | [performance.json](RS_H40_assets/performance.json): 1 ship 225.6 ns vs 573.2 ns; 400 ships 235.6 ns vs 678.9 ns (Rust vs C# median per ship-tick); Rust 0 allocation calls / 0 bytes (external meter + 1-call/4,096 B sensitivity control); C# 120 managed B/tick | 2026-12-08T00:01:47Z | 2026-12-08T00:01:51Z |
| 7 | Ledger and glossary | done | additive glossary bullet (`tools/check-glossary-links.py`: OK, 1639 paths); [rs-h40-equipment.csv](../parity/rs-h40-equipment.csv) 19 test-only rows, LF only, `parity-scorecard.py` clean; `changes.csv` 5 new rows, every row 11 fields, commit `PENDING`, owner `RS-H40` incl. the classifier audit row (Python `csv` validated) | 2026-12-08T00:08:00Z | 2026-12-08T00:15:00Z |

## Implementation and provenance

`src/Allegiance.Server.Rust/src/sim/equipment.rs` (one line in `src/sim.rs`) ports the C# equipment
slice at identical float widths and expression order — no FMA, no reassociation, no fast-math:

- **Mount/unmount/swap**: `MountPart` refusals (negative amount, 255-part ceiling, cargo slot
  range/occupancy), `ClampPartAmount` (pack hull capacities; the launcher branch has no decoded H19
  row — noted scope limit), `TrySwapPart` trade/move/no-op semantics with `RepointMount`'s
  deactivate + readiness reset (`Ship.cs:3524-3556,4368-4393`), `TryRemovePart`, cargo entries via
  `AsCargoPart`.
- **Per-part state**: the sub-byte `MountedFraction` accumulator with the div-240 wire-byte view;
  `AdvanceFlightMounts` ramp (`dt·MountRate()`, cloak forced-ready on first update,
  `Igc/cloakigc.cpp:68-77`), afterburner excluded (its own fuel pass owns it).
- **Mass**: `Ship.Mass` is the hull mass only (`Ship.cs:209-210`). Native accumulates mounted-part
  mass (`Igc/shipIGC.cpp:1402,1468,1496`); the C# oracle deliberately does not, and the C# behaviour
  is the oracle here — the parity CSV classifies this as C# port policy, and negative control 2 proves
  a native-style part-mass contribution diverges.
- **Shield**: `UpdateShield` unconditional `regen·dt/max` clamp (`Igc/shieldIGC.cpp:67-88`), partial
  ET_Shield@0 holds the server fraction, GA-scaled factors (P467b).
- **Energy**: the P461 recharge leg (`Igc/shipIGC.cpp:295-303`) with the `(rate>0)||(energy!=0)` gate
  and GA-scaled ceiling.
- **Fuel/ammo**: `SetFuel` clamp + >0→0 zero-transition reload (`Igc/shipIGC.h:627-651`), ammo clamp
  (`Igc/shipIGC.h:597-601`), `TryAutoReloadAmmo`/`TryAutoReloadFuel` with the
  `0.5/FloatConstants[10]` debounce armed before the attempt (`shipIGC.h:604-608`), last-pack scan
  (`clintlib.cpp:3457-3530`), `TryApplyReloadEntry` refusals and fraction resets
  (FedSrv.CPP:6529-6643).
- **Cloak**: `UpdateCloak` drain with the r² energy throttle, on/off ramp and emitter release
  (`Igc/cloakigc.cpp:59-121`).
- **Weapons**: `Weapon.Update`/`Activate`/`FireWeapon` state machine minus projectile creation (RS-H41):
  the exact `nShots-- > 0` burst order (both engines fire 11 bodies per fully selected burst — native
  `weaponIGC.cpp:245,312` agrees), the deficit catch-up, the fire-site zero-transition reload ask
  (Weapon.cs:392-393), the firing-flag tail, the selected-fixed-first/cyclic/turret-ascending walk
  (`Ship.cs:917-968`), and **first-fire eligibility** as the full `FireWeapon` gate compared raw per
  step.
- **Afterburner**: the fuel-consuming pass (`Ship.cs:9538-9600,9782`) with the raw part thrust for the
  burn and the GA-scaled thrust for motion only (`Ship.BuildKinematicsInputs`); out-of-gas zeroing
  drives the fuel auto-reload through `SetFuel`.

The tick runs the C# `OnUpdate` leg order (energy → mounts → cloak → weapons → shield → afterburner)
through the RS-H36 stage kernel (`Mission::update_sector`, one mission per ship — `Mission.Update`'s
≤250 ms chunk split is bypassed because the C# oracle calls `Model.Update` directly, one tick body per
ship) with the RS-H35 `execute_move` prediction pass and equipment-fed mass/fuel. The C# driver links
the **unchanged** production Core and calls real entrypoints; private observation fields
(`_cloakLevel`, `_timeReloadAmmo`, `_timeReloadFuel`, `_afterburnerActive`, `Weapon._nextFire`) are read
by reflection only.

Native citations for every rule are in the module and in
[docs/parity/rs-h40-equipment.csv](../parity/rs-h40-equipment.csv) (19 rows, all test-only), which
separates native rules from C# port policies (hull-only mass, fire-site reload trigger, list-store
swap without the NA hop, DEFAULT-site reload seam).

## Exact transcripts

Canonical LF rows: `step|ship|outcome|mass|energy|ammo|fuel|shield|cloaking|cloakActive|cloakLevel|
abPower|abActive|stateM|reloadAmmo|reloadFuel|position[3]|velocity[3]|partCount|(part fields)*
|(weapon fields)*|(cargo amounts)*`. Floats are 8-hex IEEE f32 bits (signed zeros/NaN preserved);
times are 16-hex f64 bits. No tolerance, quantization or NaN normalization anywhere.

| Tape | Steps/rows | SHA-256 (trace) |
|------|-----------:|-----------------|
| smoke | 15 | `1107a290abf4126dd49349c8ad5308266d2fdc8a604d1d252ac9eb3d185d507a` |
| scripted | 213 | `f9a3a9dccac1787798ede590cf4fbded6b472770d008f2f84e7661395348d702` |
| live | 10,800 (1,200 ticks × 3 ships × 3 steps) | `05cdf66b287ae4be8e93892691f43bc151b7032043e71882d03c0113cef5eafc` |
| slot-layouts | 76,305 rows / 447 hulls | `d809f1e80175cf68182ffbc25f9e3c38ae96711792aa03a1291518e5d0f4d545` |

Coverage (item 2): mount/unmount/swap (trade, plain move, same-slot no-op, absent source), empty and
full magazines, fire-to-zero auto-reload (reloaded and depleted legs), interrupted/debounced reloads,
reload-entry refusals (range, ≥amount, non-cargo, empty slot), cooldown edges (activate-at-arm,
retroactive clamp, deficit catch-up), energy starvation, fuel exhaustion with afterburner
(out-of-gas + zero-transition fuel reload from cargo), cloak on/off/drained (r² throttle), shield
recharge after a simulated hit (fraction set directly — damage resolution is RS-H41), and the slot
layout + `CanMountPart` grid of **every hull class** in the pinned static core (PCore001, hash
`f73aa7bb…` matching the manifest's private-input pin; decoded rows stay in ignored scratch).

The live tape re-uses the public RS-H36 fixture
(`tests/Allegiance.Server.Rust.Tests/fixtures/stages/live.script.json`: the 1,200-tick `v1/combat.json`
recording, seed 74004; provenance in its `live.provenance.json`), re-targeted onto synthetic
weapon-bearing hulls (the RS-H36 synthetic hulls have zero weapon slots) with a full loadout. The
recording never sets the afterburner button bit, so live fuel burn is covered by the scripted tape;
live proves mass-fed motion, cloak drain and 8,049 active-weapon events with ammo draining 180→118.
This is live-sourced equipment/motion proof on recorded controls and clocks — not a whole-world replay.

Actual negative-control output:

```text
caught compiled mutant: {"name": "swapped-reload-cooldown-order", "step": 150, "ship": "0",
  "field": "ammo", "expected": "00b4", "actual": "0000", "ulp": null}
caught compiled mutant: {"name": "wrong-mass-contribution", "step": 0, "ship": "2",
  "field": "mass", "expected": "40200000", "actual": "40400000", "ulp": 2097152}
```

Both mutants compile actual altered Rust source in disposable crates with the same release settings;
the working tree, lockfile, goldens and other lanes are never patched.

## Report-only measurements

Linux x86_64; Rust 1.95.0 Release/thin LTO one CGU, .NET 10.0.404 Release with tiered compilation
disabled. Five fresh processes per cell, alternating arm order; the measured loop is one full ship
tick (stage walk + equipment legs + H35 motion) with a fixed 0.05 s clock step; boot, parsing,
formatting and hashing are outside timing. Final states are bit-equal between arms in every fresh
process (`finalStateSha256` in the receipt).

| Ships | Rust ns/ship-tick (median) | C# ns/ship-tick (median) | Rust alloc | C# managed alloc |
|------:|---------------------------:|-------------------------:|-----------:|-----------------:|
| 1 | 225.6 | 573.2 | 0 calls / 0 B | 120 B/tick |
| 400 | 235.6 | 678.9 | 0 calls / 0 B | 120 B/tick |

The isolated Rust allocator test also reports zero allocation calls across 1,000 steady-state ticks
at 1 and 400 ships (sensitivity control: one 4,096 B request). The server crate keeps
`#![forbid(unsafe_code)]`; the unsafe allocator forwarding exists only in that test binary. These are
microbenchmark observations, not whole-server, latency or rig claims.

## Verification

```text
cargo fmt --check: pass
cargo clippy --workspace --all-targets --locked -- -D warnings: pass
cargo test --workspace --locked, 3x with TMPDIR=/tmp: 185 passed / 1 failed / 0 ignored each —
  the single failure is the PRE-EXISTING tick_owner manifest drift (see below), not this session
cargo deny --locked check: advisories ok, bans ok, licenses ok, sources ok
dotnet build AllegianceCore.slnx -p:NuGetAudit=false: 0 Warning(s) / 0 Error(s)
tools/build-tools.sh: all 183 tool projects built
P928AllocationTests (both Live cases), 3x alone: Passed! Failed: 0, Passed: 2 each time
ShipKinematicsGoldenTests, 3x alone: Passed! Failed: 0, Passed: 4 each time
P928AllocationTests/ShipKinematicsGoldenTests needed no C# seam: none was added.
```

Every existing oracle checker ran without a golden refresh (the two first-run `--write`s below only
populate gitignored scratch workspaces, as their READMEs document; no committed file changed):

| Checker | Result |
| --- | --- |
| rs-igc-oracle/check.py | clean (794 H22 streams) |
| rs-igc-oracle/check_h24.py | scripts byte-equal; **manifest drift — PRE-EXISTING** (see below) |
| rs-cvh-oracle | OK (skipped=2) |
| rs-oracle/bundles | clean (19 payloads, manifest+SHA256SUMS) |
| rs-oracle/schema | clean (4 files) |
| rs-tcp-oracle / rs-ingress-oracle / rs-output-oracle | clean (H25/H26/H27) |
| rs-udp-oracle (+ schedule) | clean (H28 91 scripts; H29 55 scripts) |
| rs-ws-oracle | clean (H31) |
| rs-motion-oracle | strict clean; **`--negative-controls` PRE-EXISTING failure** (see below) |
| rs-directory-oracle (+ live.py) | clean (190 rows); live evidence written |
| rs-stage-oracle | clean |
| rs-identity-oracle (+ live.py) | clean (111 rows) after the documented first-run `--write` (scratch workspace); live evidence written |
| rs-broadphase-oracle | clean (incl. pristine Core controls) |
| rs-crypto-vectors | clean (262 rows) |
| rs-logon-oracle (+ live.py) | clean (76 rows) after the documented first-run `--write`; live evidence written |
| rs-equipment-oracle (new) | strict clean incl. negative controls and 447-hull slot grid |

### Pre-existing failures at base 410e5a0e (not caused by this session)

1. **tick_owner / check_h24 manifest drift**: `tests/Allegiance.Server.Rust.Tests/fixtures/tick-owner/
   manifest.json` pins `src/Allegiance.Server/Server.Lobby.cs`, which base commit P1132 (`410e5a0e`)
   changed without refreshing the pin (manifest last touched `fcb12d9c`; the file is byte-identical to
   HEAD in this working tree, `git diff HEAD` empty). The H24 script transcripts themselves still match
   byte-for-byte. Owned by RS-H24, not editable here.
2. **rs-motion-oracle `--negative-controls`**: its generated scratch mutant crate pins
   `serde_json =1.0.154` while the base workspace is already `=1.0.157`, so the mutant build cannot
   resolve offline. The strict motion check is clean. Owned by RS-H35, not editable here.

## Hygiene

No commits/pushes/stash; no secrets, personal emails, absolute home paths, private IPs or key material
in any new/changed tracked file (scan over all added files; `bin/`/`obj/` build output is gitignored);
fixtures total 472 KB (the 10,800-row live tape and the slot-layout grid are committed gzip-only),
report assets 8 KB — both under the 2 MB evidence cap. Parallel lanes (RS-H53 `src/session/join*`,
RS-H38 `src/collision/narrowphase*`) and all fixed-interface files (`wire*`, `net*`, `transport*`,
`service*`, `session*`, `collision*`, `sim/motion*`, `sim/stages*`, other oracle dirs,
`Allegiance.Core`, clients) are untouched; `Cargo.toml` gained only my own `[[example]]`/`[[test]]`
blocks and no dependency.