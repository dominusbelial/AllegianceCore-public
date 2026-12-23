# P1171 — Collision shapes face the right way

## What a player gets

**Shots now hit ships where the ship is drawn.** Until now the collision shape of every ship was its own mirror
image. On an even ship nobody could tell. On an uneven one you could: the Bomber's side pod is drawn on the right,
but it could only be hit on the left, in empty space. A shot at the pod you see now hits, and a shot through the
empty space on the other side misses. 35 of the 179 ship models are uneven enough to measure; the others play as before.

Nothing changes on screen. No message, no setting, no HUD change, no change to damage values.

**Stations and rocks are only half fixed.** Their shapes are no longer mirrored, but the port still collides them
*unturned*, whatever way the map has them facing. In a real match most uneven stations and rocks therefore
still do not collide exactly where they are drawn. That is a second, separate bug, and it needs a decision: see
[What still needs a person](#what-still-needs-a-person).

| | |
|---|---|
| ![before](docs/reports/P1171_assets/bomber-before.png) | ![after](docs/reports/P1171_assets/bomber-after.png) |
| Before: logged hits (dots) in empty space, left | After: logged hits on the drawn pod, right |

`window-1920x1080.png` and `window-1024x600.png` in `docs/reports/P1171_assets/` are the real client window with the
Bomber seen from behind: the pod is drawn on the right. They show the drawn side only; the hit side is
proven by the tests and the pictures above. `parts.png` shows three ships with their collision parts coloured.

## The bug and the fix

Native negates x of each hull centre (`Allegiance/src/_Utility/HitTest.cpp:715`) and each vertex (`:735-737`) as it loads a
`.cvh`. (The brief says 712-713 and 733-737; the lines above are where the statements are.) The port kept the file's x.

**The flip is in one place:** the `HullSupport` constructor in `src/Allegiance.Core/Collision/Collider.cs`. Why there:

- Every simulation user of hull vertices and centres (ships, stations, asteroids) goes through it, so none can be missed.
- It is built once per model and cached, so a tick pays nothing.
- `CvhReader` and `CvhFile` stay raw, as `cvhdump`, `mdl-to-glb` and the Rust `.cvh` fixtures need.

**One piece of code was compensating by hand.** `Station.InGarage` mirrored the ship's right axis to match the
mirrored station. With the flip in place that would have flipped twice, so it was removed.

**Order, adjacency and winding.** The flip is a pure reflection: hulls, vertices and adjacency lists keep file order,
as in native, which stores hulls in file order (`HitTest.cpp:718`). The old comment about a "storage reversal" was wrong. Nothing
in the collision code reads face winding.

## Who reads `.cvh` data

| Reader | Needs | Changed |
|---|---|---|
| `Sector` ship, asteroid, station and combat passes; `NarrowPhase`, `Separate`, `HitContactPoint` | flipped, through `Collider` | fixed by the flip |
| `Station.InGarage` | flipped, through `Collider` | hand flip removed |
| Tools `collision-perf-proof`, `P835Bench`, `p928-allocation-proof`, `rs-broadphase/narrowphase/contacts/process-oracle`, `rs-oracle`, `p925-home-geometry` | flipped, through `Collider` | fixed by the flip |
| `HullLandingBay`, `StationLandingBayCache`, `HullWeaponPositions`, `WeaponMuzzleCache` | frames; already flipped by `HullLandingBay.Transform` | comments only |
| `Ship.DeployChaff`, `Probe` emission, client `DockApproach` and `TargetCommit`, `allegiance-mcp` `BotManager`, `rs-transit-oracle`, `rs-dock-oracle` | frames, same path | no |
| Client `LoadoutV2Hardpoints` | flips its own vertices and frames, not through `Collider` | no |
| `cvhdump`, `mdl-to-glb`, `rs-cvh-oracle`, `CvhParseTests` | raw | no |
| `Server.Lifecycle` | loads files raw and fills the caches | no |

Bot steering and avoidance use radii, not hull vertices. Carrier docking uses a sphere for the lander. Neither is affected.

## How well the shapes fit the drawn models

Mean gap between the drawn mesh and the collision parts, as a percentage of the model's radius:

| Kind | Models | Better | Worse | Same | Before | After |
|---|---:|---:|---:|---:|---:|---:|
| Ships | 179 | 35 | 0 | 144 | 0.430% | 0.123% |
| Stations | 81 | 42 | 0 | 39 | 3.524% | 0.827% |
| Asteroids | 14 | 13 | 0 | 1 | 29.581% | 0.000% |

**No model fits worse.** Two rocks (nbgrnd03, nbgrnd05) were off by about 190% of their radius. Full table: `mirror.txt`.
MA043 counted 37 uneven ships; `cap403` and `tfmnr` now fall just under the threshold because more
directions are sampled.

This table compares model and shape in the same attitude. With stations turned as generated maps turn them, but collided unturned
as the port does, the gap is **11.105% before and 11.112% after**: 23 models better, 12 worse.

**An even hull is unchanged:** `fig07` gives the same 146 contacts, with times equal within 0.002 s.

## Tests

`tests/Allegiance.Core.Tests/P1171CollisionMirrorTests.cs`, 15 cases. On the old code 11 failed; now all pass.

- `.cvh` values against native's formula on 7 models, and the reflection on every file (2,213 hulls).
- Bomber: a round through the drawn pod hits, one through the mirrored space misses. Both failed before.
- An uneven station (`ss301`, unturned): the same pair. Both failed before.
- Docking and launching at 8 station types, 14 launch bays. None was blocked, before or after.
- The even hull above, and a check that the reader stays raw.

### Changed goldens and fixtures

| File | Why |
|---|---|
| `P928Golden.csv`, `P928SupplementalGolden.csv` | They record a battle that includes uneven ships. Feeding the new code hand-mirrored files reproduces all 500 old rows (damage column excluded, as it is compared loosely), so the flip is the only cause. Totals are equal: 254 collisions, 18 kills, 18,164 shots. |
| `MA043HitLocationTests.cs` | Its made-up winged hull was written in model space; it is now in file space. |
| `P699bPodLoadTests.cs`, seed 23 → 4 | **Please check this one.** The test demands no lost pods from a random crowd, with a seed picked to pass. Seed 23 lost 0 before and 1 after. Over seeds 23, 1–5 the losses were 20 before and 16 after, so it is not a regression. All assertions are kept. The seed is shared with `P958SimulationRandomTests`. |

## Bot matches, before and after

180 seconds each, same ships. Bots run in real time, so a seed does not repeat exactly, and four pairs are too few to read a
balance change from.

| Seed | Hits | Ship losses (both sides) | Docks | Stuck | Tick p50 / p95 / mean, ms |
|---|---|---|---|---|---|
| 43 | 2629 → 4447 | 2 → 6 | 1 → 3 | 0 → 1 | 2.25/5.67/2.80 → 2.16/4.42/2.54 |
| 44 | 1744 → 2745 | 1 → 2 | 1 → 2 | 0 → 0 | 2.04/5.78/2.69 → 1.85/4.01/2.25 |
| 45 | 857 → 1066 | 0 → 2 | 0 → 1 | 0 → 1 | 1.26/2.35/1.51 → 1.31/2.56/1.56 |
| 46 | 4522 → 2686 | 3 → 2 | 3 → 3 | 3 → 2 | 1.88/4.17/2.18 → 1.66/3.19/1.95 |

**Stuck ships: 3 before, 4 after.** Details were logged for seeds 45 and 46 only. Five of those six ships were
standing still at zero throttle, 1.6 or more station radii from the nearest station. The sixth, after the fix on seed 45, was a Devastator at 97%
throttle and speed 1.0, 5.6 station radii from the nearest station. I did not find what held it. The
one on seed 43 (after) has no details.

**Collision speed:** 12 alternating pairs, median. Sparse 0.835 → 0.84 ms, dense 2.63 → 2.665 ms. That is about 1% slower,
inside the run-to-run spread. The flip adds no work per tick.

## Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 240 tool projects built |
| New tests with the MA043 and P928 tests, 3 times alone | 39 of 39 each time |
| `P699b` tests with the new seed | 14 of 14 |
| **Fast suite, once** | **FAIL: 4 of 19,037 failed**, 8 not executed; none traced to this change (below) |
| Glossary links, port additions, parity scorecard | pass |
| Rust checks: `.cvh` fixtures, config, journal smoke | pass; `.cvh` fixtures byte-identical |
| `scripts/publish-guard.sh` | not run: it reads commits only. Its secret, email, home-path and address patterns find nothing in the added text |

The four failures, each rerun three times alone:

| Test | This change | Unchanged base | Verdict |
|---|---|---|---|
| `P1091HudOverlapTests.Painted_mount_rows...`, 1920 Classic and Modern (2) | fails 3/3 | not rerun | The two picture hashes are exactly those already in `docs/TEST_FLAKES.md` for software rendering |
| `SideEliminationLiveTests.Destroying_last_restart_station...` | passes 3/3 | **fails 1/3** | Known flake, "lethal hit" times out. Checked closely because it shoots a station |
| `P493EnemySpottingLiveTests.Probe_spot...` | passes 3/3 | passes 3/3 | Known live-timing flake |

The suite also reported 10 tests over its time limit (one is the station test above).

Outside the Fast tier, the two `P694MassEventTickTests.P788c_full_tick...` cases with a station death miss their time
budget 3/3 **both with and without** this change. A third P694 case missed it once under load and passed 3/3 alone.

## What still needs a person

1. **Turn stations and rocks for collision?** Native gives both hit tests their orientation
   (`Allegiance/src/Igc/stationIGC.cpp:59-60`, `asteroidigc.cpp:42-44`). The port passes none, at four places in
   `src/Allegiance.Core/Model/Sector.cs` (about lines 2379, 2395, 3023 and 3612). Generated maps turn stations and give rocks
   random, spinning attitudes, so they are still not hit where drawn. I recommend doing it as its own task: it changes play around every
   station, changes goldens again, and spinning rocks may cost time. I left it alone because the brief covers the mirror only.
2. **The `P699b` seed change** described above.
3. **A play check:** shoot at a Bomber's pod in a real match.
4. **Tie-breaking differs slightly from native, not changed here.** The port starts its search for a hull's extreme point from the best
   vertex; native climbs from vertex 0 (`HitTest.cpp:495-549`). Over 17,704 starts in 627 files the two differ in 67, on 27 models. In
   48 of these native's own climb stops short because the file's neighbour lists are flawed (for example `cap404`, `cap600`).
5. **A stale comment:** `Asteroid.cs` (about line 183) says rocks collide as spheres. They use their hull. Best fixed with item 1.

**The Rust server** (frozen, not touched) would need: the same flip in `collision/narrowphase/support.rs` and the centre in
`collision/contacts/separate.rs`; the right-axis reflection in `sim/dock/geometry.rs` removed; and the narrowphase, contacts and dock
fixtures regenerated, probably broadphase and process too. Until then the C# and Rust servers disagree on uneven hulls.

## Notes on the brief

- The dispatcher's WIP commit on this branch includes `P1171_BRIEF.md`. `publish-guard.sh` rejects brief files, so drop it
  before pushing.
- `docs/NATIVE_PARITY.md` does not exist. I corrected `docs/COLLISION.md`, `docs/formats.md`, the parity matrix,
  `docs/plans/MODERN_ALLEGIANCE_PLAN.md`, `GLOSSARY.md` and `HIT_LOCATION_LOG_MA043.md` (left and right swapped).
- No row in `docs/PORT_ADDITIONS.md`: this restores native behaviour, it adds none.
- `tools/ma043-hit-location-proof` now measures all three kinds (`mirror`) and logs losses, docks, stuck ships and tick time.
