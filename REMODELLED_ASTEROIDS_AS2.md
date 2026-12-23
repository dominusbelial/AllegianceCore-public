# AS2: the seven remodelled asteroids in the game

## What a player gets
With a remodel pack installed, Options → Visuals has a new line, **Remodelled asteroids**, off by default. Switch it on, in the
menu or with `--visuals asteroids.remodel=on`, and the rocks in the match are the seven approved ones: in flight, in the
target pane, in the command view and far away. The pack folder goes in `local.env`, the same setting as for ships:

```
ALLEGIANCE_REMODEL_PACK_PATH=/path/to/AllegianceCore-remodel
```

Only the looks change. A rock is the same size, in the same place, turning the same way, and is hit, targeted and mined as
before. The ores keep their colours: uranium orange, silicon violet, carbon green, and helium pale blue or dark brown.
Without a pack the line is not shown and the game draws exactly what it drew before.

![The seven rocks](docs/reports/AS2_assets/seven-rocks.jpg)

*bgrnd03, 05, 51 (uranium), 52 (silicon), 53 (carbon), 55 and 56 (helium). Top: classic. Middle: remodelled, default
settings. Bottom: remodelled, with HD lighting.*

![A sector full of rocks](docs/reports/AS2_assets/sector-full-of-rocks.jpg)

*120 rocks, off and on.* More: [target pane, Classic then Modern HUD, each off and on](docs/reports/AS2_assets/target-pane-classic-modern.jpg),
[command view](docs/reports/AS2_assets/command-view.jpg), [1024x600 window](docs/reports/AS2_assets/window-1024x600.jpg).

## Needs a person
1. **Speed: measured on a real graphics card after the merge, and it is fine there.** Intel Arc Pro B50, 120 rocks in view, frame time
   off / on, medians: 3.2 / 4.3 ms at 1920x1080, 2.3 / 3.6 ms with HD lighting, 4.0 / 6.1 ms with HD lighting at 5120x2160. The "distance"
   mesh is still heavy (7,898 triangles, where a classic rock has about 110), so a weak built-in graphics chip is not proven. AS1F makes
   a third mesh of about 1,500 triangles for rocks under 120 pixels; the game does not read it yet.
2. **The final pack (AS1F)** must follow the layout below. I found no finished pack here, so I chose the name `<rock>_lod.mdl` for
   the distance mesh and the way the shadow (AO) map is stored. If AS1F chose differently, one side has to change.
3. **Normal, roughness and AO maps only show with HD lighting on,** and that option is off by default. With default settings a
   player sees the new shape and the new colour map. This is how the existing HD path works for ships too.
4. **With HD lighting the dark rocks (03, 05, 56) are a little brighter in the shade** than the classic ones. They are easier to
   see, not harder, but Domingo should look: bottom row of the first picture.

## The pack
| Path | Content |
| --- | --- |
| `bgrnd52.mdl` | Close mesh, in the classic model's coordinates and size |
| `bgrnd52_lod.mdl` | Distance mesh, using the same texture |
| `bgrnd52bmp.mdl` | Base texture (binary `.mdl`), used until the HD map is loaded and when HD textures are off |
| `hd/` | HD pack, the existing format |

`tools/as2-rock-proof/make_pack.py ROCKS_DIR OUT_DIR` makes this from the `.glb` files and maps. It refuses to write inside the
repository. My test pack is in a temporary folder; none of the art is in the working tree.

**AO:** the existing HD path has no slot for it. The converter stores the inverse of the AO map as "metallic" with neutral
tuning, which darkens the ambient light in the folds and needs no shader change. Highlights in deep folds get slightly stronger;
at these roughness values I saw no effect.

## Choices
- **A rock is used whole or not at all.** A missing or damaged file, a mesh of the wrong size (under 80 % or over 105 % of the
  classic one) or a texture that will not load means the classic rock, and one log line that says why.
- **Mesh limits**, as the rock's diameter in window pixels. Between the two numbers it keeps the mesh it has, so it cannot flicker.

  | Switch | Growing | Shrinking | Mean difference at the switch (of 255) |
  | --- | --- | --- | --- |
  | distance ↔ close mesh | 320 | 256 | 0.3 to 1.2 |
  | classic ↔ distance mesh | 32 | 24 | 1.4 to 4.3; 2.4 to 4.9 with HD lighting |

  The pictures show the same moment on both sides: [close switch](docs/reports/AS2_assets/switch-close.jpg),
  [small switch, enlarged 4x](docs/reports/AS2_assets/switch-tiny-4x.jpg). I cannot see the first. In the second the classic
  rock is slightly more speckled. I began with 20 and 14 pixels and raised them to save triangles.
- **Rocks outside the view use the classic mesh,** because the scene draws those too. Not in VR, where the eyes see different edges.
- **Loading** starts with the sector warm-up. Files are read on a worker thread, and the upload runs in 256 KB steps in the HD
  maps' queue with its limit per frame. The classic rock is drawn until the new one is complete.
- **Releasing:** the plan says to release rocks of sectors no longer needed "as the game does now". The game does not do that:
  classic rocks stay loaded for the match, and only HD maps are dropped when their 512 MiB budget is full. I kept the same rule.
  Switching the flag off frees the remodelled meshes and base textures at once.
- **Haze:** this client has no sector haze for rocks, so there was none to match. The sector light is the same as for classic rocks.
- **What native does:** a rock loads its own model and texture (`Allegiance/src/Igc/asteroidigc.cpp:32-39`), is scaled by its
  radius over the mesh's radius (`Allegiance/src/effect/thinggeo.cpp:1185-1187`) and turned half round
  (`Allegiance/src/effect/thinggeo.cpp:1501-1503`). The remodel keeps the classic mesh's scale and that turn.
- **Shared code, for MA-020:** `HdMaterialRenderer.Streaming.cs` got two one-line methods so rocks can join the upload queue, and
  `Game1.Lifecycle.cs` now opens the remodel HD pack once for ships and rocks. The ship renderer is untouched.

One bug found on the way: MonoGame does not notice that creating an index buffer changes the one bound in GL, so the next draw
could use the wrong triangles for one frame. It is fixed for rocks and checked. Other loaders in the client may have it too; I
did not look.

## Same game, same picture
| Check | Result |
| --- | --- |
| Flag off, pack installed, against the base commit | 60 of 60 frames byte-identical (HD off, HD textures, HD lighting) |
| Flag on, no pack, against the base commit | 60 of 60 byte-identical |
| The whole recorded battle, off against on | Identical: positions, spins, scale, target lists, radar contacts, shots, damage, explosions, ore |

The battle comparison drew every eighth moment, 1,348 in all, with 13,236 remodelled rocks drawn. It covers 208 damage events, 30 ore
changes and a rock destroyed on the way. The recording has few rocks near the camera, so I added 14, and most of the ore changes
are also mine. It compares the client. The server never sees this flag.

`as2-rock-proof check`, run by a test, covers on real GL: missing texture, broken mesh or texture, missing distance mesh,
wrong size, loading stopped at 40 different points (switched off, more rocks asked for as in a sector change, rock gone,
renderer closed), and 50 on/off switches with the same number of graphics objects before and after.

## Loading in a real match
On a loopback server I switched the flag on after launch, three times, in a sector with four or five of the rocks. They were
ready 0.3 to 0.8 s later, over 24 to 27 frames. Upload work per frame was 0.1 to 1.1 ms in the median, but the worst single
frame took 7.0 to 9.4 ms, over the 2 ms limit. The limit stops the next step, not one already running, and the machine was
busy with other tasks. That is worth checking on a real card too.

With the flag on from the start, the rocks loaded through the sector warm-up, right after launch. In that map most rocks were
small on screen, so few used the new mesh. The pictures above come from arranged scenes, not from this match.

## Measurements
**Memory**

| | Per rock | All seven |
| --- | --- | --- |
| Meshes and base texture (measured) | 7.1 MiB | 50 MiB |
| HD maps, HD lighting, rock half a 960x540 window high (measured) | 4.0 MiB | 28 MiB |
| HD maps, HD lighting, full detail (from file sizes) | 16 MiB | 112 MiB |

Triangles: close 28,000, distance 7,898.

**Frame time**, 1920x1080, HD textures, milliseconds, off and on measured in turns:

| Scene | Rock triangles off / on | Off: median / 95 % | On: median / 95 % |
| --- | --- | --- | --- |
| Quiet sector, 8 rocks | 982 / 63,184 | 9.0 / 22.9 | 28.5 / 51.0 |
| Full sector, 120 rocks in view | 13,622 / 969,094 | 14.9 / 20.6 | 290 / 399 |
| 200 ships, 40 rocks | 4,494 / 328,220 | 61.3 / 115.2 | 201 / 364 |
| Full sector with HD lighting | 13,622 / 969,094 | 13.4 / 22.6 | 390 / 488 |

**These times come from software drawing and are useless as a forecast for players** (see point 1 for a real card). Software GL works through every triangle on the processor, which is what a
graphics card is best at. They only show that the cost follows the triangle count. On a machine without a graphics card, leave the flag off.

## Gate
| Step | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | Passed |
| New tests and the two changed classes, three times alone | 43 of 43 each time |
| One Fast suite | 18,933 tests: 18,918 passed, 8 failed, 7 not run |

One of the eight was mine: a source check rejected a variable name in the proof tool. I renamed it, and the check passes; I did
not run the whole suite again. Two are the known HUD picture mismatch, with the same hashes as before this task. The other five
are network and timing tests that passed 3 of 3 alone; four of them were already in `docs/TEST_FLAKES.md`, and
`P974ClientConnectTests.Shutdown_during_connect…` is new there. In one rerun a different test of the reconnect class failed, a
race that is also listed.
