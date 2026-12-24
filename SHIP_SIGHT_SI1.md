# SI1: an enemy ship appears when it enters your scanner range

**Date:** 2026-12-24 · **Base:** `b787c0ba5` · Nothing is committed.

## What a player notices

- **An enemy appears at the moment your own scanner reaches it.** Before, you waited for the server's next check: 0.27 s on average and
  up to 0.5 s, plus the network. Two fighters flying at each other closed up to 100 m in that time.
- **You no longer see enemies across the whole sector before anyone has met them.** This was a second, larger fault. Until the
  server had reported a ship once, the client drew it at any distance. When your side then met it and lost it, it vanished, and
  later it came back "out of nowhere".
- **Your scanner is weak behind you.** It reaches a quarter as far astern as ahead, as in the original. You can be followed without
  knowing it, and you can follow others. Stations and probes still see equally far in all directions.
- **The ship, its marker, the radar, targeting, the target pane and the contact sound now agree.** They all ask one question.
- **A ship you lose stays for half a second**, so it does not flicker at the edge of your range.
- **New option, off by default:** new markers fade in over 0.3 s (Options, visuals). The ship itself, targeting and sound never wait.

How far a ship sees a target of normal signature (1.0, for example a fighter), in metres:

| Your ship | Ahead and to the side | Behind |
| --- | ---: | ---: |
| Interceptor, Light Interceptor | 400 | 100 |
| Heavy Interceptor | 500 | 125 |
| Fighter | 600 | 150 |
| Enhanced Fighter | 700 | 175 |
| Advanced Fighter | 800 | 200 |
| Fighter/Bomber | 1000 | 250 |
| Light Stealth Fighter, Troop Transport | 1200 | 300 |
| Bomber, Gunship, Stealth Fighter | 1600 | 400 |
| Advanced Stealth Fighter, Stealth Bomber, Heavy Bomber, Corvette | 2000 | 500 |
| Scout, Miner, Carrier, Frigate | 2400 | 600 |
| Advanced Scout, Heavy Scout | 3000 | 750 |
| Cruiser, Assault Ship | 3600 | 900 |
| Lifepod | 200 | 50 |

*Core `PCore001`, without technology or civilization bonuses. Add half the length of both ships ahead, a quarter of that behind.
Multiply by the target's signature: Advanced Scout and Stealth Fighter 0.5, Scout 0.75, Miner 1.5, Bomber 2, Cruiser 4. Firing and boosting raise it, a cloak lowers it.*

![Head-on approach, Classic](docs/reports/SI1_assets/classic-ahead.png)

*Real client, 1920x1080, Classic: one Advanced Scout ahead of another, at 1.50, 1.05, 0.97 and 0.80 of the scanner's reach (1367 m). Rows: before and
after for a ship never met; before and after for one met earlier. Before, a ship never met shows at every distance, and one met earlier
is still missing at 0.97.*

![Modern](docs/reports/SI1_assets/modern-first.png)

*The same in Modern, for a ship never met: before (top), after (bottom).*

![Fade](docs/reports/SI1_assets/fade.png)

*The optional fade, Classic above and Modern below: first frame, 0.32 s, and after it has ended.*

A [1280x720 window](docs/reports/SI1_assets/small-window-1280x720.png) shows the same.

## Needs a person

1. **Fly it over a real connection.** All timings are on one computer. The own check does not wait for the server's sight report, but it does use the
   positions the server sends.
2. **Listen to the contact sound.** It now follows the instant check. Nobody has judged the new timing by ear.
3. **Judge the fade** on a real graphics card, and decide whether it stays an option.
4. **Decide about the Rust server.** Its side sweep and wingmen still see equally far behind. See "Left open".
5. **Look at the browser client.** Tests cover it; I did not open it in a real browser.

## Measured delays

Seconds and distance from "inside my range" by the rule to the first frame with ship and marker. Fighter against Fighter with a scan factor of 0.9: reach 557 m
ahead, 139 m behind. 60 frames a second, 12 runs each, simulated clock, no network delay.

| Situation | Before: mean (min to max) | Distance, mean / max | After: mean (min to max) | Distance, mean / max |
| --- | --- | --- | --- | --- |
| Head-on, never met | shown at any distance | | 0.017 s | 3 m |
| Head-on, met earlier | 0.266 s (0.083 to 0.500) | 53 / 100 m | 0.022 s (0.016 to 0.033) | 4 / 7 m |
| Crossing | 0.291 s (0.083 to 0.500) | 25 / 43 m | 0.033 s (0.016 to 0.050) | 3 / 4 m |
| From behind | too early, 12 of 12 | | 0.033 s (0.016 to 0.050) | 3 / 5 m |
| Out of an aleph, in range | 0.258 s (0.050 to 0.450) | 8 / 14 m | 0.050 s | 2 / 2 m |
| Only a teammate sees it | 0.258 s (0.083 to 0.500) | 8 / 15 m | 0.291 s (0.083 to 0.500) | 9 / 15 m |

- **What is left on the own check** is one to three frames: the drawn position runs a little behind the rule's exact one.
- **Contacts by a teammate or probe are unchanged**; 0.258 and 0.291 s are the same thing within the spread. They come only from the server's sweep: every 10th pass at
  20 passes a second, so up to 0.5 s, plus the network. A probe takes the same path, so I did not time it separately. Native also sweeps every 10th pass (`Igc/clusterIGC.cpp:347-357`), but its client runs
  its own sweep (`WinTrek/trekigc.cpp:2057-2197`) once per frame-driven pass: about 0.17 s at 60 frames a second. **The port is up to 0.33 s slower here, plus
  the network.** I found no fault in it: no contact waited for an extra pose or for `IsGone`. Closing the gap needs a faster server sweep.

## How it works

Native paths below are relative to `Allegiance/src/`.

**The rule.** `CshipIGC::InScannerRange` (`Igc/shipIGC.h:341-378`) puts the target into the scanner's own frame and multiplies z by four when it is
negative, which is behind, because forward is -z (`zlib/orientation.h:83-91`). Stations (`Igc/stationIGC.h:308-333`) and probes (`Igc/probeigc.h:163-191`) have no
such step, so they are round, as the brief expected. The port now has the step once, in `VisibilityMath`, and callers pass the ship's heading.

**The client's own check.** `ClientWorld.UpdateOwnSight` runs once per frame, as native does (`Igc/shipIGC.h:380-389`; `WinTrek/WinTrek.cpp:7969`, `:8047`).
The answer is `ShipEntity.Seen`: own side, or my side sees it, or my scanner does. It only adds sight, and nothing new is sent.

- **Gunners** use the carrier's scanner, as in native (`WinTrek/WinTrek.cpp:7729`).
- **Looking at another sector** gives the side's knowledge only, as in native: the rule needs both ships in one sector.
- **Bots** do not run the pass and read what they read before.

### Which callers use a ship as the scanner

| Caller | Scanner | Heading |
| --- | --- | --- |
| Server side sweep, with its line-of-sight pre-filter (P835) | ship, station, probe | **added** for ships; the pre-filter stays correct because the full sphere contains the rear shape |
| Treasure sight | ship, station, probe | **added** |
| Construction sites and "does any scanner see it" | ship, station, probe | **added** |
| Training visibility and training sight (`Sector.TrainingVisibility.cs`, `TrainingHost.cs`) | ship, station, probe | **added** for ships |
| Training arena (`TrainingHost.Arena.cs`) | ship | had its own copy; now the shared rule |
| NPC and wingman sight (`Ship.NpcUpdates.cs`) | ship | had its own copy; now the shared rule |
| Autopilot (`Ship.NativeGotoPlan.cs`) | ship | had its own copy; now the shared rule |
| Command and cluster checks on the server (`ServerHost.GetCluster`) | ship | **added**, with two more native parts: a flag carrier is always seen, and a boarded ship scans nothing itself |
| Client: ship sight, order arrows, targeting, target pane | own ship or carrier | **added** |
| Probes | probe | none, round |
| "Simple eye" for used-up rocks (`Igc/clusterIGC.h:493-545`) | any | none, round in native too |
| Missile lock and launch (`Ship.cs`, `Weapon.cs`) | none: side's knowledge only | see "Left open" |

### What the client knows about a foreign ship

| Input | Known? | Cost when unknown |
| --- | --- | --- |
| Hull, half length, position, asteroids | yes | none |
| Mounted parts | yes, from the ship's export; an unknown part counts as nothing | seen slightly later |
| Firing | yes; for one gun, not which one, so the quietest counts | seen slightly later |
| Booster | yes, from its power | none |
| Cloak | only that it is on, not how far | a cloaking ship waits for the server, as before |
| Scan and signature factors of a side | the civilization's own, then each update sent when a development completes | a late joiner misses developments finished before joining: my reach is up to one upgrade short, or a quieter enemy is seen a little early |
| Flag carrier | yes: always seen in the same sector | none |

Except for that last late-joiner case, an unknown never shows a ship before the server would.

### Who read `Unknown`, and what they read now

| Reader | Now |
| --- | --- |
| Drawn ships, spectator, director and command cameras, target preview | `Visible` |
| Radar, minimap, HUD markers, side tags, ship count | `Visible` |
| Targeting, target commit, target pane, selection pane, order arrows, mining bolt | `Seen` / `Visible` |
| New-contact sound | becomes seen, by either path |
| Chat subjects | still `Unknown`: they ask who is in the mission, not who is in sight |
| Bots | still `Unknown` |

`Seen` is the answer above; `Visible` also requires that the ship is neither dead nor gone.

### Losing sight

Native has no margin at the edge. Its own check can switch every frame, but its client sweep keeps `SeenBySide` until the next sweep, and your ship is one of the scanners in that sweep. That hides
the flicker. The port has no client sweep, so the own check holds for 0.5 s, one server sweep. This is our addition, listed in `docs/PORT_ADDITIONS.md`. A ship that dies, docks, leaves the sector, or stops
sending positions is not held.

### Asteroids

Nothing needed fixing. The test (`Igc/common.cpp:2324-2398`) uses a radius that native sets once (`Igc/asteroidigc.cpp:39`). The port uses the same number from the map. It does not shrink as helium is
mined, and it does not depend on the drawn model, so RZ1 and remodelled rocks change nothing. A test compares random scenes with native's formula, and another mines a rock empty.

## Cost

- **Client:** 200 enemies and 60 rocks take 0.010 to 0.014 ms a frame (95th percentile 0.018 ms) and allocate 0 bytes.
- **Server sweep, 200 ships, 12 alternating pairs:** steady 2.34 ms before and 2.41 ms after; first contact 3.62 and 3.39 ms. The differences are within the noise. The rule alone first made
  the sweep about 20 % slower; testing the full sphere first removed that.

## Bot matches

One 10-minute match each, same map and seed, run side by side on a heavily loaded machine.

| | Before | After |
| --- | ---: | ---: |
| Contacts | 103 | 128 |
| Kills | 32 | 30 |
| Stuck ships | 9 | 5 |
| Share of time enemies were in sight | 24.4 % | 14.1 % |

The drop in sight is what the rear rule should cause: ships lose what is behind them, then meet it again, which also gives more contacts. One match per side cannot
show whether kills or stuck ships changed.

**No bot baseline needed a refresh.** The `P928` Live goldens passed 3 of 3 unchanged.

## Left open

- **The Rust server still sees equally far behind.** I tried the change and took it back. It makes 25 recorded process tests fail, and they cannot be recorded again now, because C# and
  Rust already differ in a field that has nothing to do with sight. `tools/rs-visibility-oracle` would now report a difference for ships astern.
- **Missile lock and launch use the side's knowledge only.** Native also asks the ship's own scanner (`Igc/magazineigc.cpp:132`, `Igc/weaponIGC.cpp:235`). A lock can therefore start up to half a second after the ship appears.
- **`ServerHost.ModelSightGeometry` ignores the target side's signature factor.** Older than SI1.
- **The browser client never plays the new-contact sound.** Older than SI1.

## Where the brief and the plan differ from the code

- The brief says `Unknown` is cleared by the status message. It starts cleared, which is why ships never met were shown everywhere.
- NPCs, the autopilot and the training arena already had the rear rule. The side sweep did not.
- `docs/plans/MODERN_ALLEGIANCE_PLAN.md` has no task or pillar for scanner sight, so there was nothing to follow or correct.

## Gate

| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | 263 projects, 0 failed. Run before the last two-line fix in `ShipEntity.cs`; no signature changed |
| New tests alone, 3 times | all passed: 10 rule tests, 18 client tests, 5 HUD tests on desktop and the same 5 on the browser client |
| Fast suite, once | 20,110 cases, 4 failed: 2 known picture hashes, 2 caused by SI1 (below) |
| Fast tests of the three client projects again, after the fix | 4 failures: the 2 known hashes, and 2 that pass 3 of 3 alone |
| `P928` Live goldens, 3 times | passed, unchanged |
| Training with artwork | the third repeat ran into the time limit; the reviewer ran the lessons once on the current base (`docs/TEST_FLAKES.md`) |
| Desktop Live tests, once (not required) | 7 of 52 failed. All of them fail in the same way on the untouched base |
| Browser client | builds; 680 of 680 tests |
| Glossary links, port additions, parity tables | passed |
| Publish guard | not run, because it reads commits only. I searched the changed files for home paths, addresses and secrets: none |

**Two failures came from SI1:**

- **A real fault, fixed.** After you changed sides, new teammates stayed hidden until their next status. Your own side is now always seen, as in native.
- **A test that relied on the round scanner.** In `P698StaleShipsLoopbackTests` the observer had its back to the ship it had to detect. It now faces it.

A bot-match Live test, `P682b`, fails every time, also on the untouched base. Someone should look at it. The details are in `docs/TEST_FLAKES.md`.

**Repeat the measurements:** `tools/si1-sight-delay` (delays; `cost` for the client pass) and `tools/si1-sight-proof` (the pictures).
