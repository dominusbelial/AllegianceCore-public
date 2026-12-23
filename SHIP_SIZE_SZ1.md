# SZ1: every ship at native's size

**Date:** 2026-12-23 · **Base:** `2afe73d9b` · Nothing is committed.

## What a player gets

- **Every ship now has the size it has in the original game.** Most grow a little: half of them were drawn at 93 % or less of
  native's size. The Heavy Scout was at 74 % and looks clearly bigger.
- **Shots start at the guns you see.** The Heavy Scout's shots used to start in front of its nose.
- **A few ships get smaller.** The largest change is the miner `utl19`, now 61 % of its former size (see "Needs a person").
- **Probes are at native's size too.** They had the same fault.
- **The hull inspector shows ships at the intended distance.** They were twice as far away as they should be.

What you can hit, where shots start and what the server does are unchanged. The browser client gets the same sizes.

![Six ships](docs/reports/SZ1_assets/ships.jpg)

*Pairs, before then after, same camera. Lifepod and Heavy Scout; Adv Fighter and Heavy Bomber; miner `utl19` and Attack Carrier.*

![Shots](docs/reports/SZ1_assets/shots.jpg)

*Rounds held at the server's firing points, before (left) and after (right). Heavy Scout above, Adv Fighter below.*

![Inspector](docs/reports/SZ1_assets/inspector.jpg)

*Hull inspector, before (left) and after (right). The grey box is the hull's length and did not move.*

Also captured in an [800x600 window](docs/reports/SZ1_assets/small-window.jpg).

## Needs a person

1. **The miner `utl19` ("Adv Miner" and five other hulls).** Its coarsest level of detail was made 1.75 times too large. Native counts that
   level when it scales the ship, so native draws the miner at 57 % of its collision size. I matched native, as the brief says.
   If you prefer a sensible-looking miner, that is a deliberate departure from native.
2. **Asteroids have the same fault, and I did not touch it.** The 12 rock models are drawn at 64 % to 81 % of native's size, so you hit
   a rock before you seem to touch it. Fixing it changes how every sector looks, so it needs its own decision.
3. **The crystal fighter `cryfig01` must be rebuilt with 3.504** as the radius in its collision file, instead of 3.845. Until then its shots and
   collision shape sit about 9 % too far in, compared with the drawn ship. I did not change the file.
4. **A look on a real graphics card and in a real browser.** My captures use software rendering, and the browser client is covered by tests only.

## Measurements

All 447 hulls of the stock core (179 models), measured on the models the client loads:

| | Smallest | Median | Largest | More than 2 % off |
| --- | --- | --- | --- | --- |
| Old size / native | 0.592 | 0.933 | 1.650 | 393 hulls |
| **New size / native** | **1.000** | **1.000** | **1.000** | **0** |
| Old probe size / native (17 models) | 0.597 | 0.882 | 1.088 | 17 |
| New probe size / native | 1.000 | 1.000 | 1.000 | 0 |

343 hulls grew by more than 2 %, and 48 shrank. The brief's range of 0.69 to 1.65 covered only the 196 hulls with engine points.
The full table, with old, new and native size and the gun distances, is [ship-sizes.csv](docs/reports/SZ1_assets/ship-sizes.csv).

| Hull | Old size | New size | Native | New / native |
| --- | --- | --- | --- | --- |
| Lifepod (`utl100`) | 1.908 | 2.000 | 2.000 | 1.000 |
| Heavy Scout (`fig05`) | 4.207 | 5.700 | 5.700 | 1.000 |
| Adv Fighter (`fig30`) | 7.889 | 8.220 | 8.220 | 1.000 |
| Heavy Bomber (`bom05b`) | 11.179 | 11.605 | 11.605 | 1.000 |
| Miner (`utl19`) | 22.097 | 13.390 | 13.390 | 1.000 |
| Constructor (`utl11`) | 40.755 | 42.500 | 42.500 | 1.000 |
| Attack Carrier (`cap503`) | 140.678 | 150.000 | 150.000 | 1.000 |

Size here means the farthest point of the ship from its centre, levels of detail included. For `utl19` that point is in the coarse level; the
miner you normally see reaches 7.65.

### Guns

113 hulls have gun points in both the model and the collision file. This is the worst gun of each, as a share of the ship's radius:

| | Median | Largest | Hulls over 2 % | Hulls over 10 % |
| --- | --- | --- | --- | --- |
| Before | 7.5 % | 66.5 % | 106 | 42 |
| Now | 0.3 % | 66.5 % | 28 | 6 |

**What is left is native's own remainder**, equal to native's for all 113 hulls. It has two causes, and I kept both:

- **The collision file and the model can have different radii.** The ratio is within 1 % for 89 of 179 models, and runs from 0.571 to 1.190.
- **Some models have a gun point in another place than their collision file:** `tecdev` (66.5 %), `fig02ops1` (38.8 %) and
  `wc_gcbmbx` (15.0 %).

Two models moved slightly further from their guns, because native is further off too: `bom20` (8.1 % to 9.0 %) and `utl92a` (2.0 % to 4.7 %).

## The fault and the fix

- **Native** divides half the hull's length (`Allegiance/src/Igc/shipIGC.cpp:1419`) by the farthest vertex from the model's origin
  (`Allegiance/src/effect/thinggeo.cpp:1053,1185-1187`, `Allegiance/src/engine/geometry.cpp:408-418`). Levels of detail count (`geometry.cpp:1748-1758`), and
  they decide the size of 27 models. Pods, miners, constructors and capital ships all take this path. So do probes
  (`Allegiance/src/Igc/probeigc.cpp:118`).
- **The client** divided by half the diagonal of the bounding box. Both clients now ask one function, `ScaleForLength`
  (`src/Allegiance.ClientCore.Game/Rendering/NativeShipRenderer.cs`).
- **The inspector** subtracted the camera position from each object and then used a view that subtracted it again. The view now only turns
  (`src/Allegiance.ClientCore.Game/Game1.Inspector.cs:1035`). This also corrects its stations, smoke, glows and stars.

## What depends on the drawn size

`Game1.*` and `Rendering/` are in `src/Allegiance.ClientCore.Game`; `Browser/` is `src/Allegiance.ClientCore.Game.Browser`.

**Follows the drawn ship** (it reads the same scale, so it needed no change of its own):

| What | Where |
| --- | --- |
| Hull, cloaked hull and damage wear | `Game1.TargetPreview.cs:413`, `Game1.Rendering.cs:647` |
| Depth pass for soft smoke | `Game1.Rendering.cs:2111` |
| Engine glow, both styles | `Game1.Rendering.cs:1360-1367` |
| Motion trail | `Game1.Rendering.cs:228`, `Game1.FlightInput.cs:2879` |
| Shield flare shape | `Game1.Rendering.cs:2845-2859` |
| Docked view (the camera stays put) | `Game1.Rendering.cs:3051-3062` |
| Hull inspector | `Game1.Inspector.cs:1204,1234,1383,1533` |
| Probes, by their own radius | `Rendering/ProbeRenderer.cs:106`, `Game1.Rendering.cs:1153` |
| Browser: hull, glow, trail | `Browser/Game1.Flight.cs:548,757` |
| Browser: hangar, flare, probes | `Browser/Game1.Hangar.cs:491-497`, `Browser/Game1.Combat.cs:131,199` |

**Stays as it is** (it already used half the hull's length, which is now also the drawn size):

| What | Where |
| --- | --- |
| Chase and external cameras | `Rendering/ChaseCamera.cs:192`, `Game1.Director.cs:131-190`, `Game1.FlightInput.cs:2624` |
| Damage smoke, exhaust smoke, warp sparks | `Game1.FlightInput.cs:2812,2870,2873` |
| Running lights | `Rendering/NavStrobeLayout.cs:49-66`, `Game1.FlightInput.cs:2877` |
| Level of detail and distance checks | `Game1.Rendering.cs:586,604` |
| Openings the cockpit interior leaves for ships | `Game1.CockpitInterior.cs:127` |

**Stays for another reason:**

| What | Where | Why |
| --- | --- | --- |
| Gun, turret and loadout markers | `Game1.TargetCommit.cs:158`, `Rendering/LoadoutV2Hardpoints.cs:33` | They use the collision file, as native does |
| Hit flashes | `Game1.Rendering.cs:1487` | The hit point comes from the server |
| Cockpit eye | `Rendering/CockpitCamera.cs:44` | A fixed distance, and your own hull is hidden. MA-029 covers it |
| Target pane, Classic and Modern | `Game1.TargetPreview.cs:284` | It fits every ship to the pane and already used the right radius |
| Asteroids | `Game1.Rendering.cs:752,2156` | Not ships; see "Needs a person" |
| Meshy stand-in models | `Rendering/ShipRenderScale.cs:93` | Not native models, and the pack is optional |

## Choices

- **A remodel is drawn at its classic model's scale, not its own.** Its guns, engines and collision all come from the classic files, so any other
  scale would pull the hull away from them. It would also make a remodel with a longer antenna smaller everywhere. The existing look
  check covers this with a remodel larger than its classic ship. No real remodel pack was available to test with.
- **Glows and flares keep their look relative to the ship.** Both are defined in the model's own units, so they scale with it. The Attack
  Carrier's full glow goes from 33.68 to 35.92, which is native's value.
- **The running lights still float beside some ships.** They are the port's own, placed by radius and not read from the model. The gap is
  smaller now where a ship grew.
- **No plan entry exists for SZ1** in `MODERN_ALLEGIANCE_PLAN.md`. I followed the brief and the code.

## The server did not change

- No file of the server, the shared core or the network code changed.
- `Allegiance.Core.dll`, `Allegiance.Server.dll` and `Allegiance.ClientCore.dll` are byte-identical before and after. They hold the hit tests,
  the firing points and the messages.

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | All 245 tools built |
| New and touched tests, 3 runs alone | 178 desktop and 42 browser tests passed, every time |
| Fast suite, one run | **FAIL**: 19,212 passed, 2 failed, 9 not executed; 30 tests over the time limit |
| Glossary, parity and port-additions checks | Pass |

- **Both failures were there before.** They are the `P1091HudOverlapTests` picture hashes listed in `docs/TEST_FLAKES.md`, with the same values,
  and they fail alone 3 times out of 3. The run is recorded in that file.
- **One of the 30 slow tests was mine:** `Every_hull_is_drawn_at_natives_size` took 20.7 s while other sessions loaded the machine. I then split it
  into six parts of under a second each. The table's 3 runs are from after the split; I did not repeat the suite, since the brief allows one.
- **Changed tests:** the glow and flare tests that pinned the old scale now pin native's. The new tests check every hull on both clients.
- **Changed tools:** five older proof tools used the old scale or made up for the inspector's double distance. They compile; I did not run them again.

To repeat: `tools/sz1-ship-size-proof` has the modes `table`, `pictures`, `inspect` and `sheet`.
