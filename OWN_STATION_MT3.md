# MT3 — a ship that hits its own station: native against the port (report only)

**Nothing in the game was changed.** In native, a friendly ship that touches its own station outside the landing bay is
bounced off the hull (elasticity 0.75) with **no damage** (friendly fire is off, so both `ReceiveDamage` calls return
`c_drNoDamage`), and it only docks when `InGarage` is true at the contact position; in the port the same ship is left out
of the bounce pass entirely (`Sector.cs:3663`, `IsDockOrBoardCandidate`), so it flies straight through the hull and only
stops when the dock pass happens to find it inside a bay half-space — which is what my probe measured at 50, 100 and
200 u/s. A second difference falls out of the same gate: an **allied** ship is *not* excluded in the port, so it is
bounced **with real damage** (and died at 100 u/s in the probe) where native bounces it with no damage and lets it dock
at the bay.

## Native: what actually happens to a friendly ship at its own station

Everything is one collision case; nothing filters same-side pairs out of physics — every ship↔station pair is tested
(`Igc/clusterIGC.cpp:661-696`, dispatch at `:315`).

1. The narrow phase is hull geometry, not a sphere: the station's hit test is its **full convex hull**
   (`Igc/stationIGC.cpp:263` `SetShape(c_htsConvexHullMax)`) and it is flagged with `SetUseTrueShapeSelf(side)`
   (`:261`) so a ship of the **station's own side** is tested against the station's *true* hull; the ship carries the
   matching key `SetUseTrueShapeOther(side)` (`Igc/shipIGC.cpp:1426`, "permission to enter the shields of stations on
   their side"), and the shape switch is at `_Utility/HitTest.cpp:1012-1013`. The bounding-sphere test is only the broad
   phase (`_Utility/HitTest.cpp:130-131`); spheres are used as the narrow phase only when both shapes are spheres
   (`:199-200`). A **ship's** shape is its shield ellipse while the shield is up and its true hull once shields are down
   or absent (`Igc/shieldIGC.h:77,135,143`).
2. `case OT_station` (`Igc/shipIGC.cpp:719-860`): the station must carry `c_sabmLand` for a fighter hull, else
   `c_sabmCapLand` (`:727-729`). If the pair is same-side **or allied** (`:735`), native pre-bounces only an allied
   (different-side) lifepod at a `capLand` station or an allied **AI** carrier (`:739-741`); then it tests
   `pStation->InGarage(this, GetPosition() + GetVelocity()*tCollision)` and calls `DockWithStationEvent` (`:843-847`).
   A different-side `c_habmBoard` hull with the station's shields down boards instead (`:849-858`).
3. Everything that takes none of those paths **falls through** ("`//No break ... intentionally`", `:868-869`) into the
   shared static-body bounce (`:897-1012`): reflect the normal component, scale by `cElasticity = 0.75` (`:930,948`),
   then `damage2 = |Δv|²/128`, `damage1 = 2·damage2` split against the two hit-point pools (`:959-960,975-992`), new
   position/velocity (`:997-998`). A lifepod bounces but deals and takes no damage (`:973`).
4. **Damage on a friendly bounce is nil**, not because of the collision path but because of the friendly-fire gate:
   ship `ReceiveDamage` (`Igc/shipIGC.cpp:1222-1228`) and station `ReceiveDamage` (`Igc/stationIGC.cpp:126-131`) both
   return `c_drNoDamage` for a same-or-allied launcher while friendly fire is off — and the collision passes the other
   body as the launcher (`Igc/shipIGC.cpp:811,817-821`).
5. Which hull shape the **dock** test uses: the ship's own hull extremes (all convex sub-hulls, `kMax = GetTrueShape`,
   `Igc/stationIGC.cpp:395-407`) against the station type's land planes, slot count by hull class (fighter →
   `GetLandSlots`, else `GetCapLandSlots`, `:389-391`), plane test at `:415-436`. The dock commit itself
   (`FedSrv/FedSrv.CPP:13087-13105`) requires `OkToWarp()` and captures only for a board hull on a non-allied base (or
   friendly fire on).

## Case by case

| Case (friendly = same side except where stated) | Native | Port | Native `file:line` | Port `file:line` |
| --- | --- | --- | --- | --- |
| Human pilot / fighter hits its own hull **outside the bay** | **bounce** 0.75, pushed out, **no damage**; stays alive | **flown through**, no event, no damage; dock pass later docks it from inside the hull | `shipIGC.cpp:727-729,843,868-1012`; no damage `1222-1228`, `stationIGC.cpp:126-131` | exclusion `Sector.cs:3809` (`IsDockOrBoardCandidate` `:3806-3822`), pass `:3600-3643`, dock later `:4934-5167` |
| Human pilot / fighter **inside the bay** (`InGarage` true) | docks on the contact (`DockWithStationEvent`) | docks (geometry path: contact sphere + `InGarage`, `Sector.cs:5017-5022`) | `shipIGC.cpp:843-847`; `stationIGC.cpp:385-447` | `Sector.cs:5008-5026,5143`; `Sim/Station.cs:364-404` |
| AI **miner** (its hull carries `c_habmFighter` — hull 1 "Adv Miner" reads `fighter=True` in the core — so it takes the fighter/`c_sabmLand` gate and the fighter land slots) | docks if `InGarage` at the contact, else falls to the shared bounce (no damage) | same-side ⇒ excluded ⇒ through the hull; docks only when the dock pass finds it inside a bay half-space | `shipIGC.cpp:727-729,843,868-1012`; `stationIGC.cpp:389-391` | `Sector.cs:3809`; dock gate `:4986-4989,5022` |
| **Constructor** (a builder hull without `c_habmFighter` needs `c_sabmCapLand`) | dock if `InGarage`, else bounce, no damage; a *drilling* builder's rock collision is a separate branch | same-side ⇒ excluded ⇒ through the hull unless the dock pass docks it | `shipIGC.cpp:727-729,868-893` | `Sector.cs:3809`; drill gate in the asteroid pass |
| **Lifepod** (own side) | bounce, **no damage either way** (`c_habmLifepod` gate) | excluded ⇒ through the hull; a friendly pod at a rescue station is rescued by the rescue pass, not by this bounce | `shipIGC.cpp:973`, rescue `:861-867` | `Sector.cs:3816` side-less / `:3809` same-side; rescue `:3839-3853` |
| **Lifepod, allied side**, at an allied `capLand` base | pre-bounced at `:739-741` with the same 0.75 physics, no damage | **bounced with damage** (not excluded: `AreSidesFriendly` is not consulted); at 100 u/s it died | `shipIGC.cpp:735,739-741`; no damage `1222-1228` | `Sector.cs:3809` (same-side only), damage with `launcher: null` `:3728-3733` |
| **Carrier** (own side) | bounce, no damage | excluded ⇒ through the hull | `shipIGC.cpp:868-1012` | `Sector.cs:3809` |
| **Carrier, allied, AI** (`m_pilotType != c_ptPlayer`) | pre-bounced at `:739-741` (no damage); an allied **player** carrier is not pre-bounced but falls through to the same bounce | bounced **with damage** (same as the allied fighter) | `shipIGC.cpp:739-741` | `Sector.cs:3809`, `:3728-3733` |
| **Enemy** fighter (reference) | bounce at the hull **with real damage both ways** | bounce at the hull with real damage both ways — matches (probe: hull 1→0.47 at 50 u/s) | `shipIGC.cpp:742-840,975-992` | `Sector.cs:3654-3770` |
| Enemy **board hull**, shields **down** | boards/captures, no bounce | excluded from the bounce, capture path runs — matches | `shipIGC.cpp:849-858` | `Sector.cs:3818-3821`; capture `:5057-5108` |
| Enemy **board hull**, shields **up** | no board → falls through → bounce with damage | bounces with damage | `shipIGC.cpp:849-860,868-1012` | `Sector.cs:3819-3821` |

Worth saying plainly: the exclusion also swallows **allied docks**. The dock pass gained the allied entry
(`Sector.cs:5057-5058`, SIM-0662/0666), but the bounce pass still only exempts `side == station.SideId`
(`Sector.cs:3809`), so an allied ship is bounced (and damaged) at the hull before the dock pass can reach `InGarage`.

## Who decides (port)

- **Server only.** `Mission.Update` → `Sector.Update` (`Model/Mission.cs:1135-1140`); the bounce runs at
  `Sector.cs:1164`, the dock pass at `:1209`. The server is authoritative; the port has no client-side collision
  resolution at all — `OwnShipSimulator` is "purely local kinematics… no collision / bump / clamp knowledge", and a
  predicted pose is pulled back by the server's `SHIP_RESET`
  (`src/Allegiance.ClientCore/Flight/OwnShipSimulator.cs:43-46`).
- The Rust live server mirrors the C# rule (`src/Allegiance.Server.Rust/src/server/live/combat.rs:1044`, citing
  `Sector.cs:3677-3693`), so a change is needed in both servers.
- **Why the pairs were left out.** `git log -S IsDockOrBoardCandidate` gives the introducing commit `0956faf5b`
  ("P466: ship-vs-station collision (bounce + damage both, ramming bases)"), and the reason is written in the code:
  the port's dock pass was a *capability-agnostic* `DockRadius` (200) sphere, smaller than a base's collision radius,
  so a dock-bound ship must overlap the hull and any hull bounce would have made friendly docking impossible at every
  large base — the pass therefore exempts **every same-side pair** and leaves docking to `ResolveDockCollisions`
  (`Sector.cs:3560-3581`, `:3781-3805`; report `docs/reports/P466_STATION_RAMMING_COLLISION.md`). The allied dock was
  added later (SIM-0662/0666, `Sector.cs:5049-5058`) and the exclusion was not revisited.

## Port by measurement

Probe: `.scratch/MT3Measure` (a console app on the real `Allegiance.Core` mission/sector, kept out of the tree),
driven at the real 20 Hz tick (0.05 s). Station: type 29 "Shipyard (Dry)", radius 650, a real `.cvh` landing bay whose
first bay centre sits 385.6 u from the station centre; the ship approaches on the axis **opposite** that bay, so
`InGarage` is false at the hull. Ship: hull 13 "Adv Scout", length 19.03, radius 9.5 (`0.5 × length`), `CoastButton`,
no autopilot. The sector gets the same caches the server attaches (`Server.Lifecycle.cs:1321-1334`):
`StationLandingBays` + `CollisionHulls`. Full per-tick log: `~/allegiance-evidence/MT3/mt3-run6.log`
(probe sources beside it: `probe-Program.cs`, `probe-MT3Measure.csproj`).

The hull contact in every run is at **~466 u** from the centre (the station's `.cvh` hull), not at the type radius 650 —
the station's bounding sphere is broad phase only, which matches native's hull contact.

| Run | What the ticks show | Outcome |
| --- | --- | --- |
| own side, 50 u/s | dist 678.5 → 466 (hull) → 0 (centre) → out the far side, speed a constant 50, fraction 1.000, **no collision event** | **flew through**; docked at tick 427 at dist 389 on the way out (bay half-space) |
| own side, 100 u/s | same, speed 100, fraction 1.000, no collision event | **flew through**; docked at tick 214, dist 391.5 |
| own side, 200 u/s | same, speed 200, fraction 1.000, no collision event | **flew through**; docked at tick 127, dist 394.9 |
| enemy, 50 u/s | inbound to tick 85 (dist 466), tick 86: dist 466 → 518.1, speed 50 → 37.5 (0.75×), hull 1 → 0.471, station shield 1 → 0.996 | **bounced, damaged both** |
| enemy, 100 u/s | bounce at tick 44, dist 466, hull 1 → 0 | **bounced, ship killed** |
| enemy, 200 u/s | bounce at tick 23, dist 462.7, hull 1 → 0 | **bounced, ship killed** |
| allied, 100 u/s | bounce at tick 44, dist 466, hull 1 → 0, station shield 1 → 0.990 | **bounced, ship killed — as if enemy** |

Excerpt (own side, 50 u/s; columns: tick, dist, speed, vrad, side-sign, hull, armour, shield, garage, docked):

```
   1    676.0    50.0   -50.0   676.0      1      1       1     out  no
 ...
  96    438.5    50.0   -50.0   438.5      1      1       1     out  no
 180    228.5    50.0   -50.0   228.5      1      1       1     out  no
 376    261.5    50.0    50.0  -261.5      1      1       1     out  no
 427    389.0    50.0    50.0  -389.0      1      1       1      in  yes
```

The same excerpt for the enemy at 50 u/s (bounce line last):

```
  85    466.0    50.0   -50.0   466.0      1      1       1     out  no
  86    518.1    37.5    37.5   518.1  0.471  0.997   0.996     out  no
```

So the port's friend/foe split is exactly inverted for the friendly cases: same side does nothing, allies are rammed.

## The smallest change that would match native (not made)

1. **`Sector.IsDockOrBoardCandidate` (`Sector.cs:3806-3822`) becomes the native pre-emption test, not a side test.**
   For a friendly pair (`ship.SideId == station.SideId` **or** `Mission.AreSidesFriendly(ship.SideId, station.SideId)`,
   `Model/Mission.cs:544-557`) return `true` (skip the bounce) only when either
   (a) the station type carries the required land ability for the hull — fighter → `SabmLand`, else `SabmCapLand`,
   reusing the dock pass's own gate (`Sector.cs:4986-4989`) — **and** the runtime station's `InGarage(ship,
   ship.Position + ship.Velocity * ev.TCollision, bay)` is true (native's predicted position, `shipIGC.cpp:843,853`);
   or (b) it is the same-side lifepod ↔ rescue-station pair the rescue pass handles (`Sector.cs:3839-3853`).
   Otherwise return `false` so the shared bounce runs. Keep the side-less exemption (`Sector.cs:3811-3816`).
2. **Give the bounce native's friendly-fire behaviour** (`Sector.cs:3728-3733`): pass `launcher: station` to the ship's
   `ReceiveDamage` and `launcher: ship` to the station's, so `BlastDamage.Suppressed` applies the friendly-fire gate
   exactly as native's `launcher` does (`shipIGC.cpp:1222-1228`, `stationIGC.cpp:126-131`) — this alone fixes the allied
   damage, and it also keeps a same-side bounce harmless once (1) lets it happen.
3. **No client change** (`OwnShipSimulator` has no collisions) and **no dock-pass change**: the dock pass already runs
   after the bounce in the same tick and will dock the pair that (1) skipped — that ordering is what native does inside
   one collision (`InGarage` → dock, else bounce).
4. **Rust server mirror**: same two rules in `src/Allegiance.Server.Rust/src/server/live/combat.rs:1044` (and its
   contact stage), otherwise the two servers diverge.
5. **Bot path planning**: no code change; the native plan already flies the bay line and enters with throttle 1
   (`Sim/NativeGotoPlan.cs:230-274`). What changes is the consequence of missing the bay: the ship is now stopped by the
   hull instead of passing through, so the AI return-to-base legs must be re-measured (the MT2 miner's second-cycle
   approach line passes ~400–420 u from the centre, i.e. outside the contact sphere, so it should not be affected — but
   that is a measurement, not a proof).
6. **Launching ships that start inside the station**: no code change needed, but it must be tested. `Station.Launch`
   (`Sim/Station.cs:97-147`) places the ship just outside the hull along the launch slot, moving **outward**, and the
   bounce pass only acts on an approaching ship (`velocity1 * normal >= 0` returns, `Sector.cs:3688`); the
   `LaunchCooldownSeconds` gate (`Sector.cs:4959`) separately stops a re-dock. A test should assert a fresh launch is
   neither bounced nor re-docked.

**What could break, and which tests cover it.** The exclusion exists to protect friendly docking at bases whose radius
exceeds `DockRadius`; the new gate replaces it with the exact condition (`InGarage` at the contact), which is stricter
than native in one way (native tests the *predicted* position, the port would use the same) and should keep docking
working — but it is the risky part. Tests that must change or be re-run:

- `tests/Allegiance.Core.Tests/ShipStationCollisionTests.cs:383-421`
  (`Same_side_ship_is_not_bounced_off_its_own_station`) asserts today's behaviour and must become "bounced outside the
  bay, docked inside it" (its sibling ram/lifepod/board tests at `:219-486` should stay green).
- The friendly-dock proofs: `DockDockingTests`, `P550DockAndRespawnTests`, `P497` capture reachability (`:440-486`),
  the miner/constructor legs `P817NativeMinerDecisionCycleLiveTests`, `P652ConstructorBuildTests`,
  `P769BuilderCollisionBuildTests` (a builder spawns beside its base), `P1077ConstructorStallTests`.
- A new test for the allied case (allied fighter: bounce, no damage; allied ship inside the bay: docks) and one for
  the launch case (fresh launch not bounced).

**Size.** One method rewritten plus one call-site argument change in `Sector.cs` (~60 lines with comments), the same
rule mirrored in the Rust server (~30 lines), one existing test rewritten and two added (~200 lines), and a Live
re-measure of the AI docking legs. Small-to-medium: roughly a day including the runs, most of it in the AI docking
measurement, not in the code.

**Other finds (one line each).**
- The port's dock pass docks a friendly ship from *inside* the hull on the way out (measured at 389 u, tick 427), which
  native cannot do: native docks only on a hull contact whose predicted position is already in the bay.
- The port's bounce uses `launcher: null`, so no collision damage ever passes through the friendly-fire gate.
- The allied dock entry added by SIM-0662/0666 is unreachable in practice because the bounce pass runs first and does
  not exempt allies (`Sector.cs:3809` vs `:5057-5058`).
- The station's collision contact in the probe is its `.cvh` hull (~466 u), not the type radius (650), in both engines.

## What I did not check

- I did not run native: everything about native comes from reading `shipIGC.cpp`, `stationIGC.cpp`, `clusterIGC.cpp`,
  `HitTest.cpp`, `FedSrv.CPP`.
- Only one station type (29, "Shipyard (Dry)") and one fighter hull (13, "Adv Scout") were measured; no carrier, pod,
  miner or constructor was flown at a station in the probe, and the AI docking legs were not re-run (they would change
  only after the fix).
- No fast suite, no bot match, no `tools/build-tools.sh`, no AOT publish. Only the probe's build (`Allegiance.Core`
  compiled through the probe's project reference, 0 warnings) was run; nothing in the tree was changed, so the tree is
  as found.
- The "why" of the exclusion is from the commit and the code comments; I did not read every earlier report in `docs/`.
- `docs/TEST_FLAKES.md` and `docs/parity/*.csv` were not edited.
