# TF12 — the station that sometimes survives a missile

2026-12-24. Diagnosis only: no game change, no test change (see "Decision").
`tests/Allegiance.Core.Tests/SideEliminationLiveTests.cs` is byte-identical to HEAD after
the work. Runs: this worktree, `ALLEGIANCE_PLAYER_SETTINGS` on a scratch `player.json`,
artwork from `local.env`, only `tests/Allegiance.Core.Tests` built, host busy.

## The failure, reproduced

`Destroying_last_restart_station_eliminates_side_and_declares_winner` failed **3 of 30** and
**3 of 15** alone (same message as `docs/TEST_FLAKES.md` and the brief's 2 of 3). Temporary
per-tick output (since removed) showed the missile is always made (`FireMissile` has no gate,
`src/Allegiance.Core/Sim/Ship.cs:5034`), flies straight at the station, and **passes through
it without a hit**, then expires past it. Failing run (trace below): missile 5515, fired from
z=-921.865 at vel -50 toward the station centre (0,0,-1000) radius 40; ended `expired` at
z=-1872.76 — 950 units of flight at a 50 u/s, 5 s-life missile.

## The cause, with numbers

The missile type the tests pick (Combo, type 8: speed 50, lifespan 5) **accelerates** ~60 u/s².
Every missile accelerates along its heading once past its ready time, homing or not
(`src/Allegiance.Core/Sim/Missile.cs:288-289`), and integrates the new velocity
(`Missile.cs:294`). The combat detector, however, sweeps each missile's **next** segment from
its post-move position with its post-move velocity (`src/Allegiance.Core/Model/Sector.cs:2358`,
colliders built after the model loop; `src/Allegiance.Core/Collision/CollisionDetector.cs:96-103,120`
— "from the colliders' current positions"). Because the velocity grows inside the tick, the
swept segment ends ~0.15 units (here: 3.55 travelled vs 3.40 swept) **short of the missile's
actual next position**.

In the failing run the station's collision surface falls exactly in that gap:

| tick | missile z | distance from centre |
| --- | --- | --- |
| n=10 | -952.5154 (vel -68) | 47.48 |
| n=10 sweep end | -955.9154 | 44.08 — **0.024 outside** the surface |
| surface (from a good run's hit point z=-955.9397) | -955.9397 | 44.06 |
| n=11 actual | -956.0654 (vel -71) | 43.93 — **0.13 inside** |

So no sweep ever covers the crossing. At n=11 the missile starts the tick already overlapping
the sphere; the narrow phase then reports the overlap at t=0 (`tCollision = tStart` when
`c < 0`, `src/Allegiance.Core/Collision/NarrowPhase.cs:49-100`), and the station branch's P125
"spawned-inside guard" swallows the event — no damage, no termination
(`src/Allegiance.Core/Model/Sector.cs:2652-2667`, `if (ev.TCollision <= 0f) return;`). Every
tick while the missile is inside is swallowed the same way; it sails out the far side and
expires. The ship, probe and asteroid branches have no such guard — only the station branch
tunnels.

It is a race between the random launch jump (`Ship.cs:5066`, speed·random(0.1,0.2) = 5-10
units) and the tick grid: when the sphere surface lands in the ~0.15-unit per-tick gap the
missile tunnels (~10% of runs in my sample); when it lands anywhere else the crossing is seen
mid-sweep (t > 0) and the station dies. That is the whole flake.

## How a real player loses a missile this way

Fire any missile at a base from outside. Every missile accelerates along its heading after its
ready time (`Missile.cs:288`), so every missile has the same per-tick sweep gap. When the
base's collision sphere is crossed inside one of those gaps — the swept segment ends outside,
the next tick starts inside — the missile passes through the base unharmed and flies on, at any
range and any station size. Nothing the player does changes it. The native server has no
equivalent of the P125 guard (the guard's own comment at `Sector.cs:2652-2665` says native
never sees a t=0 station hit), so this is a port-only behaviour a player can hit.

## Decision

**Game, not test.** A real player can lose a missile exactly this way, so per the brief the
game is unchanged and this stops here: no test repair, because there is no test-side cause at
the fault. The test flies a real missile at a real station the way a player does; TF8/TF10
already removed the test-side traps (rocks, aim, seed), and the failure is not an aim error —
a perfectly straight shot tunnels when the phase is unlucky. The other tests in the file
(`Side_with_two_restart_stations_survives_losing_one`, `Debug_mode_elimination_…`,
`Eliminating_side2_…`) share the same `Combo`/`FireGap`/`AimAndFire` geometry and the same
radius-40 station, so they share this cause; I did not re-run them (the ledger already shows
the same message for them).

Step 3 of the brief (20×-alone proof of repaired tests) therefore has nothing to prove: no test
was changed. Before-rates measured: 3 of 30 and 3 of 15 alone.

The natural repair, for whoever owns the game lane: make the spawned-inside guard distinguish
"spawned embedded" from "flew in across the tick boundary" (e.g. only pass through when the
ordnance was already overlapping at its launch instant), or sweep the segment actually travelled
this tick instead of the next one. Both are game changes; out of scope here.

## Other finds, one line each

- The P125 guard cannot tell a round that spawned inside a base from one that flew inside; any
  ordnance overlapping a station at tick start passes through it, and only the station branch
  has the guard.
- The failing runs fired at mission clock 1.0 s while passing runs fired at ~3.0 s — that is
  just the bot-seating pump ending at different ticks; the clock itself is not involved
  (`Mission.LastUpdate` always equals the sector clock here).

## What I did not check

- Did not re-run the other three tests in the file, and did not derive the before-rate for them.
- Did not read the missile type's stats from the core data; the combined radius (44.06) comes
  from a good run's logged hit point, and the acceleration (~60 u/s²) from the velocity trace.
- No fast suite, no bot matches, no `tools/build-tools.sh`, no AOT publish, no whole-solution
  build (per the brief). Only `tests/Allegiance.Core.Tests` was built (0 warnings, 0 errors) and
  the kill test run (one pass after the revert).