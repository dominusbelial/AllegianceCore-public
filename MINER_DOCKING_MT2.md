# MT2 — a full miner can hover beside its station without docking

## Outcome (short)

**No change was made to the game.** I could not reproduce a *permanent* stall of the named family inside this
window (48 instances at four-way concurrency, load average ≈ 35–50 on 16 cores of a shared host), and the
side-by-side read of the native code and the port shows the goto plan and the dock test already do what native
does: the AI ship flies *through* the landing point with full throttle and the server docks it on a collision
with the station — the port keeps both behaviours.

What I did establish, with a per-tick trace:

- The return leg of the P817 miner is slow but self-correcting: the ship crosses the bay's approach line about
  **400–420 units from the station centre**, i.e. **outside** the dock pass's contact sphere (321.2 for this hull),
  kills its throttle, coasts to a standstill, pivots to face the bay and only then charges in and docks.
- In a first cycle that phase takes ~120 ticks; in the second and third cycles of the same run it takes
  **2000–3000 ticks** (1/10 to 1/15 of the test's 30 000-tick budget) — every recorded tick of that phase was
  "outside the sphere", never "inside the sphere but not in the garage".
- So the fragile quantity is the *time to stop, turn and re-charge*, which depends on the heading the miner
  happens to arrive with. That matches MT1's read; I did not catch the case where it never finishes.
- One dock-family failure did appear: `MinerDecisionCycleLiveTests.Accepted_return_to_base_slot_cleared_on_dock`
  (the *parent*, legacy-steering class) failed 1 of 24 (`Assert.NotNull` on `StationId` after 8000 ticks), the
  same fragile leg in the non-native path. It is already ledgered in `docs/TEST_FLAKES.md:16`.

The tree is back to its found state: no source change, no new test, `dotnet build tests/Allegiance.Core.Tests`
0 warnings/0 errors, `git status` shows only this report and `MT2_BRIEF.md`.

## A bad run on record

The brief's step 1 asked for a bad run of `P817NativeMinerDecisionCycleLiveTests` with a temporary trace. What I
have instead is (a) the *good-but-slow* run traced per tick, and (b) counts. I did not get a failing
`Idle_npc_repeats_mine_sell_cycle…` instance in this window.

| Run (before any change) | Result |
| --- | --- |
| `P817NativeMinerDecisionCycleLiveTests` (3 tests), alone | 3/3 pass (19 s) |
| `MinerDecisionCycleLiveTests` + child, alone, 3× | 6/6 pass each run (19 s each) |
| `P817NativeMinerDecisionCycleLiveTests`, **4 at once × 6 rounds** (24 instances) | 24/24 pass |
| Whole file (6 tests, parent + child), 4 at once × 6 rounds (24 instances) | 23/24 pass — the one fail is the parent RTB test above; the P817 cycle test passed in all 24 |
| Temporary probe (the P817 three-cycle scenario, per-tick trace), 4 at once × 6 then × 2 rounds (32 instances) | all docked all three cycles; dock legs 529 (cycle 1) and 2000–4800 ticks (cycles 2–3) |

Load average during those runs: 35–50 (8-core container quota on a shared 16-core host). The raw logs and
traces are in `~/allegiance-evidence/MT2/` (`*.out` = dotnet test output, `*.log` = per-tick traces).

Trace excerpt (P817 cycle 2, `r1c3.log`, the ship approaching from the rock at (755,859,502); `d` = distance to
the station centre, `m` = the native goto mask, `err`/`off` = the planner's approach error/offset squared,
`thr` = throttle; station radius 302.5, ship radius 18.7, contact sphere 321.2, approach radius 331.2):

```
cycle2 t=2597 pos=(762.1,934.4,360.9) v=43.4 d=332.6 m=0x0   thr= 1.00 err=108515 off=FLT_MAX   (off the bay line: seek the staging point)
cycle2 t=2736 pos=(592.1,914.6, 86.3) v=48.2 d=402.2 m=0x80  thr= 1.00 err=165    off=22045     (still seeking; 316 beyond the bay axis)
cycle2 t=2756 pos=(552.2,911.6, 67.2) v=40.2 d=407.9 m=0x81  thr=-1.00 err=30     off=11715     (near the line: kill throttle)
cycle2 t=2796 pos=(493.5,907.2, 44.2) v=23.9 d=419.5 m=0x81  thr=-1.00 err=26.8   off=2376      (coasting out to d=421)
cycle2 t=2876 pos=(450.9,904.7, 45.5) v= 0.4 d=415.6 m=0x14  thr=-1.00 err=35.7   off=36        (stopped, pivot to face the bay)
cycle2 t=2916 pos=(450.8,904.7, 47.5) v= 5.6 d=413.5 m=0x118 thr= 1.00 err=34.9   off=35        (Enter|NoDodge|Roll: charge in)
cycle2 t=2976 pos=(449.9,905.4,104.6) v=31.0 d=356.4 m=0x118 thr= 1.00 err=11.9   off=23        (closing on the sphere)
                            … docked when d crossed 321.2, tick 2997
```

The masks are the native `GotoPositionMask` bits (`common.cpp:1140-1149`): `0x0` seek, `0x80` dodge ships,
`0x81` kill throttle, `0x14` pivot|no-dodge, `0x118` enter|no-dodge|roll.

## Native against the port

**1. How the AI ship enters a station.** Native takes the `c_oEnter` objective to an `OT_station` target into
`Waypoint::GetGotoPosition`'s station branch (`Igc/common.cpp:1505-1552`): it takes the station type's landing
slots for the hull class (`:1513-1515`), builds world bay centres/directions from plane 0
(`:1528-1531`), and calls `DoApproach` (`:1157-1320`). `DoApproach` stages the ship on the approach line at
`myRadius = shipRadius + stationRadius + 10` (`:1170,1180-1196`), then either coasts (`c_gpmKillThrottle`), pivots,
or **charges**: `c_gpmEnter | c_gpmNoDodge` with the *bay plane* as the goal (`:1282-1318`). `GotoPlan::SetControls`
turns `c_gpmEnter` into **throttle = 1** (`Igc/common.cpp:2116`) — the ship flies *on through* the landing
point. The station case adds only `c_gpmRoll` (`:1546-1550`); unlike the asteroid case (`:1424-1431`) it does
**not** add `c_gpmFinished`, so a station plan never "completes" at the bay.

The port does exactly this: `Allegiance.Core/Sim/Ship.NativeGotoPlan.cs:86` resolves the bays
(`NativeBays`, `:301-315`: plane 0 of each slot rotated by the station orientation, fighter vs
cap-land count), `Allegiance.Core/Sim/NativeGotoPlan.cs:230-234` forwards station/carrier targets to
`Approach` and adds `Roll` only (Finished for asteroids only, `:217-224`), `Approach` (`:241-275`) is the same
staging/goal/coast/pivot/charge arithmetic, and `Execute` (`:157-161`) sets throttle 1 with the roll for `Enter`.
Port `Ship.NativeGotoPlan.cs:172-177` gives the sell station the `Enter` objective under the same capability gate
as native `ResetWaypoint` (`Igc/shipIGC.cpp:4020-4048`).

**2. When the server counts the ship as docked.** Native docks inside the ship↔station *collision* handler:
`CshipIGC::HandleCollision`, `case OT_station` tests `pStation->InGarage(this, GetPosition() +
GetVelocity()*tCollision)` and only then calls `DockWithStationEvent` (`Igc/shipIGC.cpp:843`); `InGarage` is the
half-space test against the station type's landing planes (`Igc/stationIGC.cpp:385-436`). The collision itself is
between the ship's hit test and the station's hit test, i.e. a real hull contact, computed in the cluster
collision pass (`Igc/clusterIGC.cpp:298-315`).

The port's dock pass (`Allegiance.Core/Model/Sector.cs:4934-5026`) runs per tick instead of inside a collision:
for a resolvable bay it requires `d² ≤ contactRadius²` with `contactRadius = rt.Radius + 0.5·ship.HullType.Length`
(`:5017-5018`, the bounding-sphere stand-in for "the ship's hull touched the station's hull" — the code says so at
`:5014-5016`) and then `rt.InGarage(ship, ship.Position, bay)` (`:5022`). `Station.InGarage`
(`Allegiance.Core/Sim/Station.cs:364-400`) is the same plane test on the same cached geometry the planner used.

**3. Which distance does the docking test use?** Native's effective distance is the *hull contact* along the ship's
approach; its upper bound is the two bounding radii, `shipRadius + stationTypeRadius` (321.2 here). The port uses
exactly that bound as a sphere and then the same `InGarage`. So the port's trigger is **at least as permissive** as
native's — it can admit a ship native would not yet have collided with, never the other way round. Widening it
further would not match native, and narrowing it to a hull contact would make the leg *harder*, not easier.

**Conclusion: the port already does what native does** (`Igc/common.cpp:1513-1550` + `Igc/common.cpp:2116`
against `Sim/NativeGotoPlan.cs:230-234,157-161`; `Igc/shipIGC.cpp:843` + `Igc/stationIGC.cpp:385-436` against
`Model/Sector.cs:5013-5022` + `Sim/Station.cs:364-400`). The hover 400 units out, the pivot and the re-charge are
native's own behaviour, not a port divergence: nothing was changed in the game.

The one place the port genuinely differs, for the record (neither is the stall, both are *more* permissive, so a
repair there would not match the brief's rule "don't widen a radius to make the test pass"):

- native passes the **predicted** position (`GetPosition() + GetVelocity()*tCollision`) to `InGarage`
  (`Igc/shipIGC.cpp:843`), the port passes `ship.Position` (`Sector.cs:5022`).
- native *bounces* a friendly ship off its own station whenever `InGarage` is false (the `OT_station` block falls
  through to the `OT_asteroid` bounce, `Igc/shipIGC.cpp:868-960`); the port excludes same-side pairs from the
  bounce pass entirely (`Sector.cs:3663`, `IsDockOrBoardCandidate`). So a port ship that charges past a bay flies
  *through* the station instead of being stopped on its hull. That is a plausible way for a real match to keep a
  ship beside a station, but I did not observe it as the cause of any failure here, so I did not touch it.

## Numbers before and after

There is no "after": nothing changed. Before (all runs in this session, load average 35–50):

| Run | Result |
| --- | --- |
| `P817NativeMinerDecisionCycleLiveTests` alone | 3/3 pass (19 s) |
| `MinerDecisionCycleLiveTests` + child alone, 3× | 6/6, 6/6, 6/6 (19 s each) |
| `P817NativeMinerDecisionCycleLiveTests`, 4 at once × 6 rounds | 24/24 pass |
| Whole file (6 tests), 4 at once × 6 rounds | 23/24 (the fail is the ledgered parent RTB test) |
| Trace probe of the three-cycle leg, 4 at once × 8 rounds total | 32/32 docked 3/3 cycles; dock leg 529 / 2000–4800 ticks |
| Every test with `Dock`, `NativeGoto`, `Miner` or `Constructor` in its name, once | 361 pass, 2 skipped, 0 fail (3 m 29 s) |

## Which other AI ships are affected

Every NPC whose travel goes through the same `Enter`-to-station plan and the same dock pass:

- the miner's sell leg (`Sim/Ship.NativeGotoPlan.cs:170-178`) — the reported case;
- any ORDER_CHANGE return-to-base or `Goto` order to a station (`:152-169`, `NativeOrderTarget :249-258`);
- repair/rescue returns to a repair station (`:145-149`), the `IsRunningAway` retreat when the repair target is a
  station, get-ammo returns to a carrier (`:150-151`) and carrier landings (`:316-327`, the hull bay cache);
- the legacy (non-native) path shares the same `DockApproach` routine (`Sim/Ship.cs:7178-7232`), which is the path
  whose RTB test failed once above.

Because the repair is "none", the exposure is unchanged for all of them: the fragile quantity is the time a ship
spends stopping on the approach line, turning to the bay and charging back in.

## What I did not check

- I never captured a *permanent* stall of `P817NativeMinerDecisionCycleLiveTests.Idle_npc_repeats…`; 24 whole-file
  instances at four-way concurrency all passed, so MT1's 2-of-12 rate did not reproduce on this host at load 35–50.
- `IsDockOrBoardCandidate`'s exclusion of friendly stations from the bounce pass (above) was not tested: it is a
  real port-vs-native difference, but changing it is neither small nor shown to fix a failure, so I left it.
- The `InGarage` predicted-position difference was read, not measured.
- No fast suite, no bot match, no `tools/build-tools.sh`, no AOT publish, per the brief. Claude runs the gate.
- `docs/TEST_FLAKES.md` and `docs/parity/*.csv` were not edited.

## Other finds (one line each)

- The bay a miner must use for this station type sits at 113 units from the centre with the entry direction along
  the station's local X axis, while the ship usually arrives from the rock with a ~90° heading offset — the
  approach is a hard turn, not a straight line, which is why the leg is slow.
- The port's dock pass admits a dock purely on the bounding sphere plus `InGarage` (`Sector.cs:5017-5022`); native
  can only dock on a hull contact (`shipIGC.cpp:843`), so the port is the more forgiving of the two.
- The parent RTB test (`MinerDecisionCycleLiveTests.Accepted_return_to_base_slot_cleared_on_dock`) spawns its NPC
  *at* the station centre and still fails 1 in 24 under four-way load (`docs/TEST_FLAKES.md:16`).

## Added at the review

Open question for a later task: native stops a friendly ship on its own station's hull when it misses the bay (`Igc/shipIGC.cpp:868-960`); in the port it flies
through (`Sector.cs:3663`). The general rule is to match the original, so this needs its own measurement before a change.
