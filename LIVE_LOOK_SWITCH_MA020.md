# MA-020: switch all ships between Classic and Remodelled, live

This includes the saved setting (MA-021).

## What a player gets
With a remodel pack installed, **Alt+L** switches every ship between its classic and its remodelled look, in flight and in the
hangar. The last row of the graphics menu (**Ctrl+F6**), "Ship look", does the same. The key can be changed in Controls (F6).

- **It covers** ships in the sector, your own ship, pods and drones, the hangar, the target picture and distant ship sprites.
- **Since RM1 also stations, probes, missiles and pickups** (see below). Mines, shots and alephs have no remodel. Asteroids have their
  own option, `asteroids.remodel`.
- **Nothing stops while it switches.** Each ship type keeps its old look until the new one is completely loaded. With 37 ships
  in view, all of them had changed after 18 to 59 frames.
- **A ship without a usable remodel stays classic.** One log line says why.
- **The choice is saved for each player.** New players and existing profiles stay on Classic.
- **Without a pack there is no row and no key**, and the picture is the same as before, byte for byte.

![Remodelled fleet](docs/reports/MA020_assets/fleet-remodelled-1920x1080.jpg)

*37 ships just after the switch, with HD lighting and the Classic HUD. The orange paint is a stand-in: this machine has no real
remodels, so I made a test pack from the classic ships.*

More pictures:
[the same fleet in Classic](docs/reports/MA020_assets/fleet-classic-1920x1080.jpg),
[the menu row](docs/reports/MA020_assets/menu-1920x1080.jpg),
[the hangar](docs/reports/MA020_assets/hangar-remodelled-1920x1080.jpg),
[distant ships and the target picture](docs/reports/MA020_assets/distant-and-target-pane-1280x720.jpg), and at 800x600 with the Modern HUD
[the fleet](docs/reports/MA020_assets/fleet-remodelled-modern-800x600.jpg) and the hangar
[before](docs/reports/MA020_assets/hangar-classic-800x600.jpg) and [after](docs/reports/MA020_assets/hangar-remodelled-800x600.jpg).

## RM1: stations, probes, missiles and pickups
The packs had these models, but until RM1 the game drew the classic ones in both looks.

- **One rule for all.** Their renderers ask the ship renderer first (`NativeShipRenderer.Others.cs`): a remodel is drawn when the look is
  Remodelled and it is loaded whole, otherwise the classic model. The world, the depth pass, the target picture and the Hull Inspector
  use the same renderers, so they always agree.
- **Only the picture changes.** Place, turn, size, lights, engine trails and collision come from the classic model.
- **Loading.** A station's remodel is asked for when its sector loads, everything else when it is first drawn. The classic model stays
  until then. Models with detail levels use them by size on screen, as ships do.
- **Hits.** The glowing patch where a shot hits a hull (`hullHits.look`) needs the model's surface. A loaded remodel keeps it on the graphics card
  alone, so remodelled ships only got sparks. The surface is now read again on another thread at the first hit.
- **Checked** on a real graphics context: each kind draws a lopsided shape in both looks with not one pixel of the outline moved
  (`ma019-look-proof live`), and all 80 station and 17 probe types of the classic core were drawn in both looks with a full pack.
- **Speed.** Eight different stations placed at 3 radii (`nl1-lights-proof ... times=on shots=yard:3`, 800x480, Intel Arc Pro B50): the median frame
  went from 2.0 to 4.8 ms, at 1.5 radii from 1.5 to 2.3 ms.

## Needs a person
1. **Try it with real remodels.** The stand-ins have the classic shapes, so nobody has yet seen how a different shape looks next to
   the classic engine glow and hardpoints.
2. **Time it on a real graphics card.** All times below come from software rendering on a busy shared machine.
3. **Review the pictures before a push.** They show classic game art, recoloured.
4. **Decide about first-run setup.** The plan puts the choice there too (MA-021), but the client has no general first-run setup
   screen, so I added none.

## Does the game stay the same?
I played one recorded battle twice through the real client: once in Classic, once switching every 20 frames (460 switches). All
**9,200 frames were identical** in world state, drawn positions, target, ship radius and scale, engine and hardpoint positions,
shield shapes and hits.

- The recording has up to 31 ships, 50 arrivals, 44 departures (including deaths) and three camera views in different sectors.
- **No bot fired a gun in it.** I therefore added the server's own hit messages at fixed frames, 1,014 in total. That shows the
  client handles hits the same way in both looks. The server decides the hits and never learns about the look.
- Targets were picked by the game's own "next target" function every 30 frames, not by a player.

## Speed
Worst single frame, HD lighting on, two civilizations with 42 ship types:

| | 1920x1080, 37 ships | 800x600, 29 ships | 1920x1080, nothing preloaded |
| --- | --- | --- | --- |
| Classic, no switch | 98 ms | 20 ms | 188 ms |
| **First switch** and the next 60 frames after it finished | **96 ms** | **47 ms** | **108 ms** |
| Remodelled, no switch | 55 ms | 32 ms | 61 ms |
| **Later switches**, 10 | **111 ms** | **107 ms** | **127 ms** |
| Typical (median) frame, Classic / Remodelled | 32 / 38 ms | 13 / 21 ms | 63 / 44 ms |

- **These worst frames mostly show the load on this machine.** Frames without any switch reached 188 ms. In quieter runs the
  worst frame of the first switch was 21 to 48 ms.
- **The 0.4 s pause from MA-019 is gone.** With the driver's shader cache off and no classic HD pack, the worst case, the first
  switch still cost 684 ms after my first attempt. The warm-up now uses the real texture formats and targets, and the worst frame
  is 48 ms. The warm-up itself takes about 1 s in that case and 20 ms otherwise, while the client loads.
- **Pressing the key costs 2 ms**, including saving. It was 36 ms until the first save was prepared ahead.
- **50 switches there and back leave nothing behind:** the same graphics resources, and main memory within 0.3 MiB.

## Choices
- **Key: Alt+L.** No action uses it in either key layout, and native's own key map has no such entry
  (`Artwork/defaultinputmap.mdl`). A test checks both. Plain L (vector lock, launch) does not react to it. I avoided Shift and Ctrl
  because they are boost and missile in the port's layout.
- **The action exists only with a pack.** Otherwise Alt+L would stop counting as L. A key you chose yourself is kept while the
  pack is away.
- **Models and textures of every ship in the match load ahead, in both looks.** That is what makes a switch immediate. HD maps
  load ahead for the active look only, inside the existing 512 MiB budget.
- **Files are read and prepared on background threads,** at most three ships at a time. The upload runs in slices of up to 256 KiB
  through the existing HD queue, with its limit of 2 ms per frame in flight. The prepared copy is then released.
- **A ship waits for its first HD maps too,** or it would flash up in its plain texture. If the budget is full, it switches
  without them and they follow.
- **Size, mounts, glows, shield shape and the size in the target picture stay classic,** as in MA-019.
- **Native has no such switch.** It picks its art folders at start and keeps one model per name
  (`Allegiance/src/WinTrek/WinTrek.cpp:2755-2784`, `Allegiance/src/engine/modeler.cpp:2590-2598`).

## Limits
- HD packs in the older PNG format, and remodel textures that point to an image other than a plain PNG, still load in one go
  and can cause a pause. The documented pack format is not affected.
- The client has no wrecks: a destroyed ship disappears in its explosion.
- Recorded benchmarks and captures load a remodel at once instead of in the background, so that they give the same picture
  every time.

## Gate
| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 241 tool projects built |
| New tests, 3 times alone | 12 of 12 passed each time, including the check on real OpenGL |
| Fast suite, once | **Failed:** 19,024 passed, 3 failed, 8 not executed, 24 cases over the time limit |
| Glossary and port-additions checks | pass |

- **The 3 failures were in the flake ledger already.** Two are `P1091HudOverlapTests` picture comparisons, with the two hashes
  already listed there; they also fail alone. The third, `NpcPilotTypeGateLiveTests`, passed 3 of 3 alone.
- **The 24 slow cases all passed.** One is not in the ledger under its own name: `P1158CrystalFighterLiveTests`, 16.05 s against
  15.9 s. Details are in `docs/TEST_FLAKES.md`.
- **Unchanged pictures:** six flight frames (HD lighting, Classic HD with the Modern HUD, HD off; each at 100 % and 30 % hull) are byte
  for byte the same as before this task, both without a pack and with a pack in the Classic look.

The OpenGL check covers every HD mode: the old look stays whole while the new one loads, the same final picture as a full load,
missing and damaged remodels, a press taken back, 50 switches without a leak, and closing the client during a load.

To repeat: `tools/ma019-look-proof` has the new modes `pack`, `live`, `battle`, `fleet` and `hangar`. `pack` makes the stand-in pack
and needs only the classic art, unlike `make_pack.py`, which needs remodel bakes.

## Texture memory (TM1, TM2, 2026-12-27)

Detailed textures share one amount of graphics memory. What does not fit is drawn with smaller textures, or loaded again each time it comes
close. The amount was fixed at 512 MiB; the full-size pack needs about 1,540 MiB for all ships and stations of two factions.

- **Automatic** (the default): a quarter of the card, at least 512 and at most 2,048 MiB. The driver tells the size on NVIDIA and AMD cards
  and with Mesa; otherwise Linux's device files or the Windows registry do. If nothing tells it, 512 MiB.
- **By hand:** Ctrl+F6, row "Texture memory" (only with a remodel pack): automatic, 512, 1024, 1536, 2048, 3072 or 4096 MB, at once, also in a
  match. Saved in `graphics.json` as `TextureMemoryMib`.
- **For tests:** `ALLEGIANCE_HD_TEXTURE_MIB`, 256 to 8192, wins over both.

Tried on one card only, with Mesa (16 GB, found, 2,048 MiB chosen). The NVIDIA, AMD and Windows ways have not run on real hardware.

Measured with `nl1-lights-proof … shots=tour:3:1.0:3:18` (Arc Pro B50, 800x480, three laps past all of Ga'Taraan and Gigacorp):

| | 512 MiB | 2,048 MiB |
|---|---|---|
| texture sets dropped | 147 | 0 |
| uploaded | 3,478 MiB | 1,537 MiB |
| median frame | 5.08 ms | 5.09 ms |
| 99 % of frames under | 14.85 ms | 12.03 ms |
| frames over 16.7 ms | 28 | 11 |
