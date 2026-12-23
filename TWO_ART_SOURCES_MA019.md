# MA-019: two art sources in memory, and one ship that swaps looks in place

## What a player gets
**In a match, nothing changes yet.** Flight, the hangar and the target preview still draw the classic ships.

What is new is in the Hull Inspector (`--inspect`). If you have a folder with remodelled ships, name it in `local.env`:

```
ALLEGIANCE_REMODEL_PACK_PATH=/path/to/AllegianceCore-remodel
```

Then **M** swaps the ship on screen between its classic and its remodelled look, without moving it or restarting anything.
**S** shows both side by side. The damage smoke and engine glow stay where they were, and the hull's textures and wear
change with the look. A ship that has no remodel stays classic, and the `look:` line says so.

Without that setting the game draws exactly what it drew before.

![Small ship](docs/reports/MA019_assets/fig05-1920x1080.jpg)

*Heavy Scout, 1920x1080 with HD lighting. Top: classic, then remodelled. Middle: the same two at 10 % hull with the engine on;
only the remodel shows wear. Bottom left: the remodel, lit from another side. Bottom right: side by side.*

Also captured: [the large ship](docs/reports/MA019_assets/cap401-1920x1080.jpg) and
[both ships in an 800x600 window](docs/reports/MA019_assets/both-800x600.jpg).

## Needs a person
1. **Try it with real remodels.** There was no remodel pack on this machine, only loose bakes. I built a test pack from them in
   a temp folder, with made-up panel seams for the wear. None of that art is in the repository.
2. **Brightness.** With HD lighting on, the test remodels look clearly darker than the classic ships. That may only be these
   bakes, but it affects how easily a ship is seen. MA-023 and MA-024 should check it before anyone plays with it.
3. **Timing on a real graphics card.** All times below come from software rendering on a busy, shared machine.

## The pack folder
| Path | Content |
| --- | --- |
| `<model>.mdl` | The remodelled mesh, under the classic model's name and in its coordinates and size |
| `<texture>.mdl` | Its texture. If the mesh names a texture the pack does not have, the classic one is used |
| `hd/` | Optional HD pack for those textures, in the same format as the existing HD pack |

## Choices
- **A look can change models and textures, nothing else.** `LookAssetSource` has a short list of file types a look may replace.
  Anything else, including `.cvh` and `.igc`, comes from the classic art, and one log line says if the pack contained any.
  Native does the same: a mod folder can replace a model (`Allegiance/src/WinTrek/WinTrek.cpp:2755-2784`), but a `.cvh` is only
  read from the main art folder (`Allegiance/src/_Utility/HitTest.cpp:671`, `Allegiance/src/_Utility/Utility.cpp:105-128`).
- **Positions are always the classic ones.** `.mdl` files also hold the engine and trail positions, so blocking `.cvh` alone
  would not be enough. Scale, engine and trail positions, nozzle size and the shield shape are read from the classic model in
  both looks. A remodel with different proportions would therefore show its glow in the classic place.
- **A remodel loads completely or not at all.** A missing or damaged mesh or texture means the classic ship, with one log line.
  A remodel's own texture never gets the classic HD maps.
- **A look cannot add a ship** that the classic art does not have.
- **Both looks stay loaded.** Caches use look and name as the key. Native keys them by name only
  (`Allegiance/src/engine/modeler.cpp:2590-2598`), as this client did; the plan was right about that.
- **M keeps its old job in two cases:** without a remodel pack, and in the HD comparison (**H**), where it switches the material.
  If the Meshy pack is installed too, M goes classic, remodelled, Meshy.
- **K does not save the remodelled look.** Saving a look is MA-021.
- **`docker-compose.yml` is unchanged.** Only the client reads this setting, and the sky and HD pack settings are not there either.

## Measurements
Small ship: Heavy Scout (`fig05`, 1024-pixel HD maps). Large ship: Attack Carrier (`cap401`, 2048-pixel HD maps).

| | Small | Large |
| --- | --- | --- |
| Graphics memory, classic | 0.30 MiB | 1.02 MiB |
| Graphics memory, remodelled | 5.52 MiB | 21.77 MiB |
| Graphics memory, both | 5.82 MiB | 22.79 MiB |
| Added by the remodel's HD maps | 5.33 MiB | 21.33 MiB |
| Loading the remodel, without HD maps | 19 ms | 71 ms |

Frame times in the real inspector with HD lighting. The ranges cover two runs, 1920x1080 and 800x600:

| | Small | Large |
| --- | --- | --- |
| First swap | 18–28 ms | 78–105 ms |
| Worst of the next 60 frames, first ship shown in the run | 402 ms | 378 ms |
| Worst of the next 60 frames, second ship shown | 37 ms | 95 ms |
| Later swaps to remodelled, median | 33–40 ms | 43–71 ms |
| A normal remodelled frame, median | 32–43 ms | 51–70 ms |
| Later swaps to classic, median | 3–7 ms | 2–5 ms |

- **A typical later swap costs no more than a normal frame of that look.** Single swaps were slower at worst: 179 ms on the
  small ship and 116 ms on the large one, against 109 ms and 77 ms for the worst frames without a swap. With other work running
  on the machine, I cannot tell how much of that is the swap.
- **The long pause of about 0.4 s happens once per run**, on whichever ship is swapped first. It is probably the HD lighting
  shader being used for the first time.
- **100 swaps leave no trace:** the same number of graphics resources and the same memory. Swapping back gives the identical picture.

### Estimate for a whole match
Every ship the two sides could own, with both looks loaded. The remodels are stand-ins, so a finished pack will differ.

| Match | Ships | Classic | Remodelled, extra | Extra main memory | Load time for the remodels | HD maps, extra |
| --- | --- | --- | --- | --- | --- | --- |
| Smallest pair measured (civs 0 and 2) | 14 | 24 MiB | 116 MiB | 68 MiB | 0.4 s | 107 MiB |
| Largest pair measured (civs 1 and 18) | 42 | 53 MiB | 390 MiB | 208 MiB | 1.1 s | 373 MiB |
| Six sides (civs 1 to 6) | 88 | 153 MiB | 887 MiB | 482 MiB | 4.2 s | 843 MiB |

A two-sided match looks affordable on a desktop. With six sides the HD maps exceed their 512 MiB budget, so detail would drop.
Browser and Quest were out of scope, and these numbers would be a problem there.

## Proposal for MA-020: no hitch in a match
1. **Read and prepare the remodels on background threads** while the match loads. Most of the load time is processor work.
2. **Upload in small slices**, through the upload budget the HD maps already use, for the ships the match can contain.
3. **Swap ship by ship.** A ship stays classic until its remodel is ready.
4. **Draw once with the HD lighting shader** during loading, to take the 0.4 s pause there.
5. **Preload HD maps for one look only**, and keep within the 512 MiB budget.
6. **Free the prepared copy in main memory** after upload. That is the "extra main memory" column.

MA-020 also has to add the look to four places that still assume classic: the per-ship reference cache, the hangar and target
preview cache, the distant-ship sprites, and the HD preload.

## Gate
| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 233 tool projects built |
| New tests, 3 times alone | all 14 passed each time, including the check on real OpenGL |
| Fast suite, once | **Failed:** 18,646 passed, 29 failed, 7 not executed, and 7 never ran because the test host crashed |
| Glossary and port-additions checks | pass |

- **22 of the 29 failures were mine, and are fixed.** `NG2BFlareShapeTests` reaches into the ship cache whose key I changed. I
  updated its setup, and it now passes 3 of 3 in both client projects. I did not repeat the whole suite, since the brief allows one.
- **The other 7 failures and the crash are in the flake ledger already.** Details and reruns are in `docs/TEST_FLAKES.md`.
- **The crash deserves a fix of its own.** The client can send a keep-alive ping just after its connection closes, and nothing
  catches the error (`src/Allegiance.ClientCore/Session/ConnectionSession.cs:638`). Seven `BotFixRegressionTests` cases reproduce
  it in 6 of 14 runs here and 5 of 14 with the code from before this task.

What the new tests and the OpenGL check cover: cache keys, fallback with one log line, refusal of `.cvh` and `.igc`, the same
scale, mounts and collision in both looks, each look's own colours in every HD mode, and 100 swaps without a leak.

**Unchanged without a pack:** seven frames from the code before and after are identical, byte for byte. They are five flight frames
(HD lighting with wear, Classic HD with the Modern HUD, and HD off) and two Hull Inspector frames. The flight frames also stay
identical with a pack configured.

The SDK this repository pins (10.0.405) was not installed, so I used a separate copy of it in a temp folder.

To repeat the checks: `tools/ma019-look-proof` has the modes `check`, `inspect` and `memory`, and `make_pack.py` builds a test pack.
