# RZ1: asteroids at native's size, and the miner at the size of its hit shape

**Date:** 2026-12-23 · **Base:** `17ee1ea9c` (SZ1 is in it, HS1 is not) · Nothing is committed.

## What a player gets

- **Asteroids are as large as in the original game.** They were drawn at 64 % to 81 % of that size. You hit a rock when you seem to
  touch it, no longer a few ship lengths before.
- **The miner `utl19` is as large as what you can hit.** It is the model of six hulls named Miner, Enh Miner and Adv Miner. It is 1.75 times larger than
  after SZ1, and larger than in the original game, on purpose.
- **The camera on a target no longer sits inside large rocks.** It assumed that a rock is 25 units large.

Where rocks are, how they turn, what you can hit and what the server does are unchanged. Classic and remodelled rocks have the same size, and
the browser client gets the same changes.

![A ship touching a rock](docs/reports/RZ1_assets/touch.jpg)

*Before (left) and after (right). In every picture the fighter's hit shape touches the rock's. Uranium rock classic and remodelled, then a helium
rock.*

![A crowded sector](docs/reports/RZ1_assets/crowd.jpg)

*120 rocks, before and after. Classic above, remodelled below. The rocks are placed by the proof tool, denser than in a real map.*

![The miner](docs/reports/RZ1_assets/miner.jpg)

*The miner beside an Adv Fighter, before and after: close, at 900 units, and at 2,000 units with its coarsest level of detail (the last two rows enlarged).*

More: [every kind of rock](docs/reports/RZ1_assets/kinds.jpg), [1024x600 window](docs/reports/RZ1_assets/small-window.jpg).

## Needs a person

1. **Six rock kinds still end 8 % to 12 % inside their hit shape, as in native.** They have the miner's fault in a small form: a coarse level of
   detail is larger than the close one. It is the gap in the helium rock picture above. I kept native, as the brief says. Only `bgrnd55` (helium)
   is over the 10 % limit.
2. **Done since (HS1).** Rocks were still hit unturned in this base. Until then the drawn rock and its hit shape agree in size, but not in attitude.
3. **A look on a real graphics card and in a real browser.** My pictures use software rendering, and the browser client is covered by tests only.

## Rock sizes

For a rock of radius 200. "Gap" is the mean distance from the drawn surface to the surface of the hit shape, in % of the radius, with both in the
same attitude.

| Model | Old size | New size | Native | New / native | Gap before | Gap now | Gap in native |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `bgrnd03` | 162.2 | 200.0 | 200.0 | 1.000 | 11.2 % | 1.2 % | 1.2 % |
| `bgrnd05` | 138.8 | 200.0 | 200.0 | 1.000 | 29.6 % | 7.2 % | 7.2 % |
| `bgrnd50` | 127.5 | 200.0 | 200.0 | 1.000 | 29.7 % | 1.3 % | 1.3 % |
| `bgrnd51` | 133.3 | 200.0 | 200.0 | 1.000 | 26.6 % | 0.3 % | 0.3 % |
| `bgrnd52` | 140.1 | 200.0 | 200.0 | 1.000 | 29.6 % | 6.7 % | 6.7 % |
| `bgrnd53` | 140.1 | 200.0 | 200.0 | 1.000 | 29.6 % | 6.7 % | 6.7 % |
| `bgrnd54` | 148.2 | 200.0 | 200.0 | 1.000 | 25.6 % | 7.3 % | 7.3 % |
| `bgrnd55` | 133.2 | 200.0 | 200.0 | 1.000 | 39.9 % | 11.7 % | 11.7 % |
| `bgrnd56` | 140.1 | 200.0 | 200.0 | 1.000 | 29.6 % | 6.7 % | 6.7 % |
| `bgrnd57` | 144.6 | 200.0 | 200.0 | 1.000 | 19.6 % | 7.8 % | 7.8 % |
| `drgrock` | 162.2 | 200.0 | 200.0 | 1.000 | 11.2 % | 1.2 % | 1.2 % |
| `tacrock` | 133.3 | 200.0 | 200.0 | 1.000 | 26.6 % | 0.3 % | 0.3 % |

- **What is left of the gap is native's own remainder.** Dents in the rock count too, because hit shapes have none; `bgrnd57` is a ring.
- **`nbgrnd03` and `nbgrnd05` were drawn 24 times too large.** Their files put the rock far from the model's origin. The map generator never uses them.
- Full table: [rock-sizes.csv](docs/reports/RZ1_assets/rock-sizes.csv).

## Generated maps

56 maps (14 map types, 4 seeds each), 528 sectors, 16,154 rocks. Drawn surfaces were compared at 12 moments of each rock's spin:

| Pair | Pairs | Cut before | Cut now | Cut in native |
| --- | --- | --- | --- | --- |
| Rock and rock | 243,008 | 0 | 0 | 0 |
| Rock and station | 4,340 | 0 | 0 | 0 |
| Rock and aleph | 49,120 | 0 | 0 | 0 |

The smallest free space between two bounding spheres was 566 units. "In native" means native's drawn size on the port's maps. Hand-made map files were
not counted.

## Speed

120 rocks in view, software rendering, old and native size taking turns in one run:

| Window | Picture covered by rocks | Median frame time | Fastest tenth |
| --- | --- | --- | --- |
| 1920x1080 | 24.0 % to 37.2 % | 18.2 to 20.7 ms | 13.6 to 15.4 ms |
| 1024x600 | 24.4 % to 37.9 % | 10.6 to 11.4 ms | 7.8 to 8.4 ms |

Other sessions were loading the machine, so read this as "about a tenth slower". A real graphics card should notice it less; I could not measure one.

## The miner

- **Cause.** Native scales a ship by its farthest vertex over all levels of detail (`Allegiance/src/effect/thinggeo.cpp:1053,1187`,
  `Allegiance/src/engine/geometry.cpp:1748-1758`). The coarsest level of `utl19` reaches 1.751 times as far as the close mesh, so native draws
  the miner at 0.571 of its hit shape.
- **The exception** is two small functions that name this one model, `LevelsForRadius` and `FittedLevel` in
  `src/Allegiance.ClientCore.Game/Rendering/NativeShipResolver.cs`. The first leaves the levels out of the radius. The second shrinks the coarse
  level to the size of the close one.
- **Glow, trail, shield flare, hangar and target pane follow it,** because they read the same radius.
- **With default settings the coarse level is never drawn.** It starts under 8 pixels, and the far-away sprite takes over from 12. It shows only when
  `ALLEGIANCE_LOD_FAR_PX` and `ALLEGIANCE_LOD_ENTER_PX` are lowered, as I did for the last picture row.

**Models with the same kind of fault**, of the 169 models in the artwork that have levels of detail:

| Model | Largest level / close mesh | Native draws it at | Used by | Now |
| --- | --- | --- | --- | --- |
| `utl19` | 1.751 | 0.571 | Hulls 436, 437, 438, 836, 837, 838 | **Size of the hit shape** |
| `bgrnd55` | 1.135 | 0.881 | Helium rock | Native |
| `bom20` | 1.111 | 0.900 | Hulls 304, 389, 390 (Bomber, Hvy Bomber, Gunship) | Native |

## What depends on the drawn size of a rock

`Game1.*` and `Rendering/` are in `src/Allegiance.ClientCore.Game`; `Browser/` is `src/Allegiance.ClientCore.Game.Browser`.

**Changed:**

| What | Where |
| --- | --- |
| Colour pass | `Game1.Rendering.cs:752` |
| Depth pass (soft smoke, flares hidden by rocks) | `Game1.Rendering.cs:2155-2157`, `Rendering/NativeAsteroidRenderer.cs:184` |
| Remodelled rock: the classic model's scale, both passes | The same lines; its own radius is never asked |
| Browser | `Browser/Game1.Flight.cs:825` |
| Camera on a target, command camera on a target | `Game1.Director.cs:254`, `Browser/Game1.CommandState.cs:125` |

**Already used the rock's real radius, so it now matches the drawn rock:**

| What | Where |
| --- | --- |
| View culling, view range | `Game1.Rendering.cs:732,733,2146`, `Browser/Game1.Scene.cs:33` |
| Choice of mesh for remodelled rocks | `Game1.Rendering.cs:2140`, `Game1.RockRemodel.cs:20-30` |
| Openings the cockpit interior leaves for rocks | `Game1.CockpitInterior.cs:116` |
| Distance text and target brackets, Classic and Modern | `Game1.RadarRoster.cs:771,793`, `Game1.TargetHud.cs:199,560`, `Game1.VrHud.cs:310` |
| Building effect: its shell starts at the rock's radius | `Rendering/BuildingEffectRenderer.cs:86,90` |
| Rocks that hide ships from view | `Game1.MiningBolt.cs:112`, `Game1.TargetHud.cs:967` |
| Texture loading order in the browser | `Browser/Game1.SectorArt.cs:129` |

**Does not depend on it:**

| What | Why |
| --- | --- |
| Target pane | It fits every rock to the pane (`Game1.TargetPreview.cs:314`) |
| Mining beam | It starts at the ship and is 100 units long, as in native (`Rendering/MiningBoltGeometry.cs:56`) |
| Docking | Rocks play no part in it |
| Dust | It is placed around the camera |
| Hull inspector | It shows no rocks |
| Stand-in rocks, used when a model is missing | Already scaled to the real radius (`Rendering/ImportedRockMeshLoader.cs:147`) |

## Choices

- **The camera fix goes a little beyond rocks.** Native backs off by the target's own radius for every kind of target
  (`Allegiance/src/WinTrek/WinTrek.cpp:7105,7513`). The port did so for ships only. It now does so for rocks, stations and alephs too.
- **I left the mesh limits of the remodelled rocks alone.** They are in pixels of the rock's real radius, so the drawn rock now has the size they name.
  I measured the switches again: the mean difference is 0.7 to 3.1 of 255 at the close switch and 2.0 to 8.7 at the small one, about double AS2's,
  because the rock now fills about twice as much of the measured square. I still cannot see the close switch, and the small one still shows only
  slight speckle.
- **No plan entry exists for RZ1** in `MODERN_ALLEGIANCE_PLAN.md`. I followed the brief and the code.
- **One detail in the brief:** native sets the rock's radius at `Igc/asteroidigc.cpp:39`.

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | All 246 tool projects built |
| New tests and SZ1's, 3 times alone | 15 of 15 desktop and 14 of 14 browser, every time |
| Core, Server and ClientCore DLLs | Identical to the base build |
| One Fast suite | **FAIL**: 19,258 tests, 19,245 passed, 5 failed, 8 not executed; 12 over the time limit, none of them new tests |

All five failures were in `docs/TEST_FLAKES.md` before, and this sweep is recorded there:

| Failed test | In the suite | Alone, 3 times |
| --- | --- | --- |
| `P1091HudOverlapTests`, 1920 Classic and Modern | The two picture hashes that are in the ledger | Fails 3 of 3, same hashes |
| `BS1BenchmarkSharingTests.Timeout_retains_payload...` | 6.9 s, limit 5 s | Passes 3 of 3 |
| `P855TrapHackTests.Out_of_range_wing_id...` | 9 events, limit 8 | Passes 3 of 3 |
| `BallotVotingLiveTests.Draw_end_to_end...` | Empty collection | Passes 3 of 3 |

After the suite I corrected one code comment and built again (0 warnings, 0 errors). The suite was not repeated.

To repeat: `tools/rz1-rock-size-proof` has the modes `table`, `levels`, `maps`, `shots`, `cost` and `sheet`. The remodelled rocks in the pictures come
from a test pack made with `tools/as2-rock-proof/make_pack.py`; it is not in the tree.
