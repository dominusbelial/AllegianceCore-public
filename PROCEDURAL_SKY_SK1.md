# SK1: a new procedural sky per sector

![Every sector of m2xspiderw](docs/reports/SK1_assets/01-contact-sheet-m2xspiderw.jpg)

Every sector of `m2xspiderw`, in the real client, looking at the sector's cloud with a fighter in front.
The second map is in [02-contact-sheet-XXV_simple.jpg](docs/reports/SK1_assets/02-contact-sheet-XXV_simple.jpg).

## What a player sees

- **How to turn it on:** options menu, Visuals page, row **Sky** (key Y), or start with `--sky procedural`. The choice is saved. **It is the default since 2026-12-27.** A settings file from before that, where black was only the old default, changes over once.
- **One cloud per sector.** It stands in one part of the sky; the rest is dark with fine stars. Each sector has one main colour, taken from the picture the original game used there, and a second colour only near the middle of the cloud.
- **Three kinds of cloud:** a bright core with filaments, thin wind-swept wisps, or dark dust banks in front of a dense star field.
- **A simple sun** stands where the light on the ships comes from. The dust near the ship is tinted to match the sector.
- **Gone with this sky:** galaxies and red dots, distant and giant objects, the planet, the moons, the old stars and the nebula domes. Any other setting brings them back.
- **Changing sector:** the new sky is there at once in a softer version and sharpens within seconds. An aleph shows the new sky of the sector behind it.
- **The same for everybody:** all desktop players see the same sky in the same sector.

| | |
|---|---|
| Black against new, the four agreed views | [03](docs/reports/SK1_assets/03-black-and-new-four-views.jpg) |
| All the way round in Alderan, then straight up and down | [04](docs/reports/SK1_assets/04-turn-and-up-down.jpg) |
| Ships of both sides with the HUD, 1920x1080 | [Classic](docs/reports/SK1_assets/05-battle-classic.jpg), [Modern](docs/reports/SK1_assets/06-battle-modern.jpg) |
| The same in an 800x600 window | [07](docs/reports/SK1_assets/07-small-window.jpg) |
| A rejected version (left) next to the final one (right) | [08](docs/reports/SK1_assets/08-rejected-one-hard-limit.jpg) |

There is no remodel pack on this machine, so the ships are the normal models.

## How a sky is made

1. **Description.** `SectorLook.From(cluster)` turns the map's data for a sector into a short description: sun direction and colour, two cloud colours, brightness, kind of cloud, place of the cloud and a seed. Nothing else goes in.
2. **Clouds.** For each direction, `SkyField` walks 18 steps through a cloud of gas and dust. It is a function of direction only, so there is no texture wrapped on a dome, no seam and no pinched pole. The side facing the sun is brighter. The sun itself is never in the stored sky.
3. **Limits.** Each colour goes through a soft ceiling (`SkyLimits`), computed from how bright a sunlit hull is in that sector.
4. **Storage.** Six square pictures of 1024 x 1024, one per side of a cube. Each has a two-texel border that continues the sky past the edge, so filtering never sees an edge.
5. **Stars** are drawn separately as points of a few pixels, so they stay sharp at 3840x2160.
6. **Output.** With this sky the scene is drawn to a float target. `TonemapGrain.fx` adds fine, still grain at the very end. Black stays exactly black.

**No waiting.** A background thread makes a 256-pixel sky for every sector as soon as the map is known. The full sky follows for the sector in view and the one behind the aleph being approached. It is uploaded 1 MB per frame and fades in over 0.4 s.

Native sources: sun direction `Allegiance/src/Igc/clusterIGC.h:306` and `Allegiance/src/WinTrek/WinTrek.cpp:3614-3617, 3639`; light colour `clusterIGC.h:311` and `WinTrek.cpp:3634`; ambient light `clusterIGC.h:331-334`; environment dome `Allegiance/src/Igc/clusterIGC.cpp:42-43`.

## Choices

| Choice | Why | Instead of |
|---|---|---|
| Computed on the processor | The same bits on every machine, and no shader needed for the sky | On the graphics card: results differ between cards |
| Six bordered pictures | No visible edge, works on every head | A cube-map texture: needs its own shader on every head |
| 8 bits per colour, scaled to 0.6 of full brightness | Steps finer than the screen's, hidden by the grain; up to half the memory | 10-bit or float storage |
| Colour table for the native environments | Keeps each sector's mood without loading its picture | Reading the picture: would load what must stay off |
| Own vector maths (`SkyMath`) | The .NET versions gave slightly different results on processors without some instructions | `System.Numerics` helpers |

### Rejected on the way

- **First versions:** fog over the whole picture, with muddy or grey cores. It looked like plain noise.
- **One hard ceiling for brightness** ([picture 08](docs/reports/SK1_assets/08-rejected-one-hard-limit.jpg), left): readable, but the cores went flat. Now only the few degrees around a star inside a cloud may be brighter.
- **A second colour opposite the first:** it only mixed to grey, olive or pink. Now it is a neighbouring colour.
- **Kind of cloud chosen at random:** 9 of 13 sectors in one map came out the same. Now it follows from the sector number and environment.
- **Dust banks placed freely:** some covered the whole cloud and left the sector almost black. Now the bank that lets about two thirds of the light through is chosen.
- **Star band as a flat disc:** seen while turning round, it ended in a dense clump on both sides. This was found in the last round of pictures. The band now runs all the way round and thins out behind the viewer, and a test guards it.

### Next to the target

- **Matches:** one structure, a mostly dark sky, the three families, dust in front of glow, bright stars inside the cloud.
- **Differs on purpose:** reds are held back, there is no haze along an edge (that is SU1's glow), and the dust family is brighter so that ships don't disappear.
- **Weaker than the target:** its brightest cores glow more than ours. Our normal ships are dark, and the hull contrast limit does not allow more.

## Measurements

### Readability

`sk1-sky-proof measure` covers all 38 sectors of the 7 shipped maps. **All pass.**

| | Worst | Limit |
|---|---|---|
| Brightest part of a sky (white = 1) | 0.127 | at most 0.13 |
| Share of the sky that counts as bright (0.06 or more) | 0.6 % | at most 3 % |
| Lead of red over the next colour | 0.23 | at most 0.30 |
| Contrast between a sunlit hull and the brightest patch of cloud | 1.4 | at least 1.35 |
| Colour distance from any HUD marker of either side, Classic and Modern | 0.15 | at least 0.15 |
| Difference between two linked sectors (48 pairs) | 0.48 | at least 0.30 |

The hull and marker values are close to their limits.

**Maps we don't ship:** of all 114 maps in the artwork folder, 41 of 1551 sectors miss a limit.

- Most miss the hull contrast by a little (1.3).
- Twelve sectors with a very dim or strongly coloured light are at 1.0 to 1.2. The hull itself is dark there.
- Four pairs of linked sectors are too alike. The closest pair is Tauceti and Bragi on `m2xibjade`, at 0.17.

### Cost

All numbers are from software rendering on a busy machine (16 threads, load about 50) at 1280x720, entering eight sectors. **They only compare the tiers; they say nothing about a real graphics card.**

| | Black | Procedural |
|---|---|---|
| Typical frame, by sector | 6.5 to 23 ms | 8.6 to 40 ms |
| Worst frame, first sector entered | 840 ms | 389 ms |
| Worst frame, later sectors | 32 to 722 ms | 51 to 113 ms |
| Sky pictures on the graphics card | not measured | 105 MB at most |

- **A frame costs more** than with black. Much of that falls in the seconds while the full sky is still being computed.
- **Time to make a full sky:** 0.4 to 2.5 s in the background; the very first took 7.7 s in this run, while the client was starting.
- **Debug builds are far slower:** 5 to 37 s per full sky on this machine. Players get Release builds.
- These costs were measured just before the last change to the star band. That change moves stars; it does not add any.

### Banding

In the bright view, half of the cloud lies in runs of equal pixels only 1 pixel long, and a tenth in runs of 3 or more. Without the grain those were 3 and 12.

### Combinations looked at

Plain, HDR, HDR with sim palette and bloom, bloom alone, MSAA 8x, FSR Performance, FSR Quality with MSAA 4x, HDR and bloom, the aleph glimpse, and 3840x2160. All looked right.

## Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| All 262 projects of `tools/build-tools.sh` | all build |
| New and changed tests, three runs alone | 71 of 71 each time |
| Fixed results with AVX2, FMA or all processor extensions off | same skies |
| Fast suite, one run, 20,119 tests | 4 failures, see below |

- **Tool build:** the script builds one project after another and would have taken over half an hour. I stopped it part way and built the same 262 projects in one parallel MSBuild call.
- **Fast suite, what failed:**
  - `SimPaletteTests.The_4k_fold_exists...` was **caused by SK1**: it compares a line of source text that I had changed. I updated the expected line; it passes 3 of 3.
  - `P1091HudOverlapTests.Painted_mount_rows...`, 1920 Classic and Modern: the known picture hashes from `docs/TEST_FLAKES.md`.
  - `ConsoleVerbosityLiveTests.Default_gate_off...`: listed in `docs/TEST_FLAKES.md`; passes 3 of 3 alone.
- **Fast suite, time limit:** 66 tests ran over it on the busy machine. One was new (74.6 s); it now does a third of the star work and takes 4 s alone.
- **After the suite** I changed the star band, that test and the expected line. The build and the new tests were repeated; the suite was not.
- **The old tiers are unchanged:** the client check compares a client that switched to the new sky and back with one that never did. Black, native and HD differ by 1 to 3 pixels, from the random dust near the ship. With the new sky on, 770 files were opened, none of them from an old layer.

## For SU1 and SK2

**Description:** `SectorLook` in `Rendering/Sky/SectorLook.cs`. Colours are linear light. Don't work any of these out again; SU1 adds the kind of sun here.

| Field | Meaning |
|---|---|
| `SunDirection`, `HasSun`, `SunColour` | Unit vector toward the sun, whether the map gives one, native light colour |
| `CloudColour`, `SecondColour`, `Brightness` | Main colour, colour near the core, scale of the clouds |
| `Family`, `CloudDirection`, `Seed` | Kind of cloud, its middle, and the number that picks everything else |

The cloud's middle stays at least 56 degrees from the sun wherever possible, so SU1's glow does not land on the core.

**Average light (SK2):** `ProceduralSkyRenderer.Light`, a `SkyLight`; null until the first small sky is ready.

- `Toward(normal)` is the light a surface facing that way receives, `Mean` the average, and `Coefficients` the nine terms for a shader.
- It holds stars and clouds without the sun, in linear light.

**Draw slots (SU1, SK3B):** three properties of `ProceduralSkyRenderer`, each an `Action<SkyDraw>`. The order is clouds, stars, `SunDisc`, `Planet`, `SunGlow`, then space dust and the scene.

- `SkyDraw` carries the sky's view and projection, the description and the average light.
- SU1 replaces `SunDisc` and `SunGlow`; then `ProceduralSun.cs` can go. `Planet` is empty.
- The part of the glow in front of the scene has no slot here. It belongs to SU1.

**Limits:** `SkyLimits` in `ProceduralSky.cs`. The tool measures the stored sky without the sun, so SU1 and SK2 need to extend it for their part.

**Grain:** only in `TonemapGrain.fx`. Add none anywhere else.

**The four agreed views**, all on `m2xspiderw`: dark = Omega (1053), bright = Aurora (1058), coloured = Rigel (1059), sun = Ganymede (1050).

```
dotnet build -c Release tools/sk1-sky-proof
dotnet tools/sk1-sky-proof/bin/Release/net10.0/sk1-sky-proof.dll four <out dir> 1920x1080 [black]
dotnet tools/sk1-sky-proof/bin/Release/net10.0/sk1-sky-proof.dll measure
```

Set `ALLEGIANCE_ARTWORK_PATH` first; without a screen, run the views under `xvfb-run`.

## Limits

- **Browser:** stays black, because it has no background threads to make a sky.
- **Android:** is set to the 512-pixel sky, but could not be built or tried here (no Android workload on this machine).
- **VR:** has no output pass, so no grain and only 8 bits. Dark gradients may show steps.
- **Few processor cores (under 4)** and `--sky-lowres`: the 512-pixel sky.

## What still needs a person

1. **Judge the look** on a real monitor, and decide whether it becomes the default.
2. **Measure on a real graphics card:** frame time, and whether entering a sector is smooth.
3. **Try it on Android and in VR.**
4. **Look at it with the remodelled ships.** If they are brighter than the normal ones, `SkyLimits.LitHull` can go up and the cores can glow more.
5. **Decide about the 41 sectors** on maps we don't ship.
