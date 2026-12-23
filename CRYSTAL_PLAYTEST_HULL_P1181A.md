# P1181a — The crystal fighter gets its own hull

**Date:** 2026-12-23 · **Base:** `b6485f92e` · Nothing is committed. This hull is for playtesting; stage 5 replaces it.

## What a player gets

- **The Crystal Fighter no longer looks like a Belters ship.** It is a violet crystal trident: dark core, teal seams with bright
  corners, thin glowing veins, a teal engine crystal, and two gun blades with red tips.
- **Both Lances fire from the red tips.** I checked this in the inspector and in flight.
- **What you hit is what you see.** Eight collision shapes follow the hull, so a shot between blade and body misses.
- **It has no blinking running lights.** The lab version still had the eight lights of the ship it replaced, floating beside it.

Only people with the private files see it. Without them the fighter keeps its stand-in, and stock games are unchanged.

### Try it

```
tools/build-crystal-core.sh --overlay .scratch/crystal-art --art ~/crystal-out/P1181A/art
```

Then start the server and clients as described in `CRYSTAL_CORE_P1157.md`. Turn on `visuals.crystalLance` for the beams.

## Pictures

Captured in the real client window (software GL) and looked at: four sides of the hull with and without collision shapes and gun
points, and both beams in flight, in Classic and Modern. They show unreleased art, so they stay with the private files.

## Measured in the client

| Check | Result |
| --- | --- |
| Gun point to the nearest tip | 0.0000 units, both guns. Before the fix below: 0.73 units, on a ship 16.4 long |
| Collision corners to the drawn hull | 0.0000 units |
| Hull points inside the collision shapes | 420 of 420 |
| Inside-out | No: same face order as the stock `fig30` |
| Two builds of the files | Identical |
| Core | Unchanged, still sha256 `a15cf143…d55a12`. Stock `PCore001.igc` still `f73aa7bb…a55de8` |

## Two faults behind the misplaced beams

1. **The importer brought back the old ship** (fixed in `tools/mdl-to-glb`). It ignored guns, engine points and lights that had been
   moved or deleted in the model. Now the model wins (`SidecarEdits.cs`). After a change of shape, the new option
   `--rebuild-collision` also makes new collision shapes and a new radius. An unedited export of each of the 627 stock models that have
   a collision file still gives the same collision, gun, engine and light data.
2. **The client draws ships smaller than native does** (worked around in the private file). Native scales a ship by its farthest point
   (`Allegiance/src/engine/geometry.cpp:408-418`, `Allegiance/src/effect/thinggeo.cpp:1187`). The client uses half the diagonal of the
   bounding box (`src/Allegiance.ClientCore.Game/Rendering/NativeShipResolver.cs:135`). Guns and collision use the radius in the
   collision file (`Allegiance/src/Igc/hullTypeIGC.cpp:62`). For this hull the two scales are 9.7 % apart, so I wrote the drawn radius,
   3.845 instead of 3.504, into the collision file.

**If someone fixes the client's scale, this hull must be rebuilt** with the native radius; `collide.py` says how.

**Stock ships have the same mismatch.** Of the 127 player ship models with guns in the stock core, 122 are off by more than 2 %, and half
of them by more than 16 %: the ship is drawn smaller than its collision shape, and shots start away from the drawn guns. I did not
change this, because it alters how every ship looks. It deserves its own task.

## Choices I made

- **No game code changed.** Only the importer did, plus tests, glossary, guide and one `PORT_ADDITIONS.md` row.
- **The capture tool is private too,** beside the hull, because the brief allows only an importer fix in the repository.
- **The importer still does not flip faces.** Blender's order is the reverse of the game's; the hull's own script handles it, and the
  guide now says so.
- **The look is the lab's**, not repainted. No detail levels, as the plan says.

## Also found, not changed

**The hull inspector draws every ship at twice the intended distance.** It subtracts the camera position from the ship and then uses a
view that subtracts it again (`src/Allegiance.ClientCore.Game/Game1.Inspector.cs:1219`). My overlay lines take the same path, so
they do line up with the ship.

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | All 241 tools built |
| New tests, 3 runs alone | 3 of 3, every time |
| All importer tests | 108 of 108 |
| Fast suite, one run | **FAIL**: 19,016 passed, 6 failed, 8 not executed; 15 tests over the 10-second limit |
| Glossary and port-additions checks | Pass |

All six failures were already in `docs/TEST_FLAKES.md`, and none uses the importer. Run alone three times: two `P1091HudOverlapTests`
picture hashes fail every time, with the hashes already listed there; `BallotVotingLiveTests.Draw_end_to_end…` passed 2 of 3; the other
three passed 3 of 3. Other sessions were loading the machine during the run. I added this run to the ledger.

## Where things are

Everything private is in `~/crystal-out/P1181A/`: `art/` (the three game files), `MANIFEST.md` (sizes and hashes), `pipeline/` (rebuilds
them), `proof/` (captures and measurements) and `shots/`. `pipeline/client-test/` holds files exported from a stock ship in the lab, so
that folder must stay private.

**Relied on:** hull 1500, model name `cryfig01` and frames `lwepemt` / `rwepemt` (P1158); `--overlay --art` (P1157);
`visuals.crystalLance` (P1164).

## What still needs a person

1. **Fly it** on a real graphics card, and look at it from another player's ship. I only captured the pilot's own beams.
2. **Judge the brightness.** Faces turned to the light look pale pink in the inspector, close to white on the gun blades. In
   flight they stayed violet in my captures.
3. **Judge the cockpit view.** With the guns this far forward and wide, the beams cover much of both sides of the screen.
   That is the beam's approved width, not a fault of the hull.
4. **Decide about the client's ship scale** and the inspector's distance (above).
