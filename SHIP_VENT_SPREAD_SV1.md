# SV1 — Ship damage smoke streams from several places on the hull

All of a damaged ship's smoke used to come from one point. Ships now spread their vents over the hull with the same hash
stations use. Station vents are bit-for-bit unchanged. The one fast suite is red; no failure traces to this change (see Gate).

## Cause
`DamageDebrisParticles.VentDirection` took the fractional part of a float product of a 32-bit hash. A float that large has
no fractional bits, so every ship and vent got the direction `(0,0,-1)`. Native keeps a position for each damage frame
(`effect/thinggeo.cpp:1358-1382`).

## Changes
- `Rendering/DamageDebrisParticles.cs`: `VentDirection` is now the shared helper, using the exact 24-bit fractions from SS1.
  `Frac` is gone. The offset is still `0.33 x radius` (`thinggeo.cpp:1369`).
- `Rendering/StationDamageSmoke.cs`: `VentDirection` forwards to that helper.
- `SV1ShipVentSpreadTests.cs` (new): 29 cases that observe ship vents through the real `Emit` call.
- `DamageDebrisParticlesTests.Puffs_inherit_the_ships_velocity`: exact float equality became a 0.001 tolerance. It passed
  before only because the bug kept X and Y at zero; it now differs by rounding (100.00001 against 100).
- `tools/p915-smoke-proof`: new `damaged` mode, 15 % hull with engine effects off.
- `GLOSSARY.md`, `docs/parity/p915-client-effects.csv`, `docs/TEST_FLAKES.md`, and one stale comment in the SS1 tests.

## Evidence
- **Spread:** six ship ids each give at least 8 of 10 directions 10 degrees or more apart, with vents on both sides of every
  axis. Over 1,000 ships the directions are uniform. A vent keeps its direction between frames and as more vents open.
- **Old code:** all six spread cases fail against the old assembly ("only 1 separate vent directions").
- **Stations:** SHA-256 over all 65,536 ids x 10 vents is the same before and after
  (`8564503bf58ab5bd...`). Twenty of those directions are kept as a golden test, to 6 decimals.
- **Capture** (fighter, 15 % hull, 8 vents, Enhanced tier, Classic HUD), in `docs/reports/SV1_assets/`:
  - `ship-hull15-before.png`: one smoke blob, below the nose.
  - `ship-hull15-after.png`: separate puffs left, right, lower left and at the nose. The outer ones are faint.

## Gate
- `dotnet build AllegianceCore.slnx`: 0 warnings, 0 errors.
- New tests: 29/29, three times alone.
- **Tools:** all 225 projects build with no warnings, but not through one run of `tools/build-tools.sh`. I stopped that serial
  run (about 35 minutes on this loaded host), built every tool project in one parallel pass, then built each one separately
  with the script's command plus `--no-dependencies` (some also with `-m:1`).
- **Fast suite, run once: FAIL.** 18,219 passed, 4 failed, 7 not executed, and 7 more had no result because a test host crashed:
  - two P1091 HUD goldens: the hash mismatch already ledgered for this host;
  - `AsteroidMinedLiveTests`: ledgered flake, 3/3 alone;
  - `P974SessionOwnershipTests.Dispose_during_real_socket...`: a timeout **not ledgered before**, 3/3 alone, now added;
  - the crash is the ledgered keep-alive one. P1104c passes 3/3 alone and the other six skipped cases pass.
  - Five slow tests also exceeded the time limit. None is a rendering test.
- SDK 10.0.405 was not installed, so I used a copy in this worktree's ignored `.scratch`.

## Limits
- Positions are still a stand-in: the wire carries no hit positions, so smoke does not appear where the ship was hit.
- The hash is random-like, not evenly spaced. Of ship ids 0-2999, 6 have fewer than 8 vents 10 degrees apart. Changing that
  would change station vents too.
- `Emit` keeps its `ventDirection` parameter, although stations now pass the same function as the default. It could be removed.
- The two PNGs need the usual media review before a push.
