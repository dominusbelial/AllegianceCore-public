# MA030: the VR HUD's Classic zones at any window size

Base: `5281669f4` (integration, after NG4C), branch `claude/MA030`. Changes are left uncommitted in the working tree.
Nobody has looked at this in a headset yet; see the last section.

## What a player sees at 1920x1080

![Left eye, before and after](docs/reports/MA030_assets/eye-1920x1080-before-after.jpg)

**Before (left).** The game refused the zones for this window (`zone Comms would scale its text by 0.69`) and put the
whole HUD on one panel below the nose. The chat lay across the bottom of the ring gauge, and the chat, weapon list and
location text were too small to read. The target pane was small.

**After (right).** The same HUD as in a 1280x720 window: chat and weapon lines above the ring, the minimap and location
lower left, the target pane large in the middle, the systems list lower right. Text is at least 0.6° tall.

Every other window size now looks the same too. The left-eye pairs, before and after:
[800x480](docs/reports/MA030_assets/eye-800x480-before-after.jpg),
[1280x720](docs/reports/MA030_assets/eye-1280x720-before-after.jpg) (the HUD is unchanged),
[2560x1440](docs/reports/MA030_assets/eye-2560x1440-before-after.jpg). The asteroids differ between shots because the
server places them at random and the ship is moving.

Other captures: the HUD image at 1920x1080 [before](docs/reports/MA030_assets/hud-image-1920x1080-before.jpg) and
[after, at every size](docs/reports/MA030_assets/hud-image-every-size-after.jpg); the
[starmap](docs/reports/MA030_assets/starmap-1920x1080-before-after.jpg) and
[command view](docs/reports/MA030_assets/command-1920x1080-before-after.jpg) at 1920x1080, before and after; the desktop
[mirror window](docs/reports/MA030_assets/window-mirror-3440x1440-after.jpg) at 3440x1440.

## Option A was built: a fixed 1280x720 HUD image

| | A: fixed 1280x720 image (built) | B: cut-outs from the rectangles really drawn |
|---|---|---|
| Zone table, cut-outs, placement rules | untouched | new cut-outs at every size, new cases to accept |
| 1280x720 result | the same by construction | has to be shown equal |
| Text floor at 1920x1080 and up | always met | likely for text of fixed pixel size; every element that grows with the window has to be checked |
| 800x480 | same as 1280x720 | today's cut-outs overlap there; tighter ones might not |
| Resize | nothing to rebuild | quads and targets rebuilt |
| Cost | pointers must be converted from the window to the image | every draw call must report its rectangle |

The plan leaned to B, which I did not build, so its column is a judgement from the code. A is smaller and passes every
check. In VR the window only shows a mirror of the left eye, so there
is no reason for its size to shape the HUD.

What A gives up: a larger window no longer puts more pixels into the HUD image. It has about 22 pixels per degree, and
the target pane and flight block keep their own images at twice the pixels.

## What changed

- **HUD image** (`Game1.Vr.cs`, `Vr/VrHudZones.cs`): always 1280x720 in a stereo frame.
- **Pointers** (`Game1.VrInput.cs`, `Vr/VrScreenPointer.cs`): hit tests now read `Game1.HudViewport`, the size the last
  frame's screens were laid out in. The controller ray, window mouse and touches are converted to it. This is the bulk of
  the small edits in the other `Game1.*.cs` files. Mouse flight still reads the window's own mouse.
- **Screenshots in VR** (`Game1.GpuBudget.cs`, `Game1.Rendering.cs`): F11 and automatic captures are now taken after the
  mirror is drawn, so they show the left eye. Before, they read the HUD image while it was bound, which no longer has the
  window's size.
- **Log**: `[vr] HUD zones: 10 cut-outs of the 1280x720 HUD image, the same at every window size (now WxH)`.
- **Docs**: `knowledge/vr-hud-design.md` ("Which image sizes get zones", "Pointers", "Evidence", "Known gaps", timeline)
  and `GLOSSARY.md` section 16.

### Side effects to know about

- **Modern and Jet in VR** still use one panel, but its image is now 1280x720 too. In a larger window their text is larger
  than before; in a smaller one it is smaller. I did not capture these two skins in VR.
- **Menus over the scene** (starmap, command view and so on) are laid out at 1280x720, so at 1920x1080 they are larger and
  show fewer pixels.
- **An existing pointer bug is fixed.** In the hangar before the first launch the frame goes out flat, but the pointer was
  aimed at the stereo menu panel. On the base commit the ray hit 2 of 9 test points (3 of 9 at 800x480), at 1280x720 too.
  It now hits 9 of 9.
- If the eye images have no OpenGL name, the game now unbinds the HUD image before it falls back to flat. This path was
  read, not run.

## Checks

The proof tool, `tools/ma030-vr-hud-proof`, runs the real `Game1` against a loopback server with a fake `IVrFrameSink`
and software OpenGL.

| Requirement | Result |
|---|---|
| Zones at 800x480, 1024x768, 1280x720, 1366x768, 1920x1080, 1920x1200, 2560x1440, 3440x1440, 3840x2160 | used at all nine, with the same ten placements |
| Same elements as at 1280x720 | the same seven lit cut-outs at every size: comms, port lines, target, minimap, location, camera, systems |
| No overlap, inside the image, 0.6° floor | the existing rules run on the one layout now used |
| 1280x720 unchanged | placements pinned to the base commit's values; HUD image byte-identical to base for the same model |
| HUD image at 800x480, 1920x1080, 2560x1440 | byte-identical to the 1280x720 one |
| Resize and full screen | the three HUD targets and the quads are kept (nothing to rebuild); all are disposed when the headset goes |
| Starmap | opens whole at every size, and the zones return |
| Controller ray, flat hangar | 9 of 9 points at every size |
| Controller ray, stereo command bar | 3 of 3 verbs at every size |
| Flat HUD | `hud2-proof` against a base capture at 1280x720 and 1920x1080: 44 combinations each, Classic and Modern, 0 pixel differences outside an animated badge that the tool masks |

The other three cut-outs (target notices, orders and badges, systems low) had nothing to show in this scenario, so only
their placement is checked. "No per-frame allocation" is checked for render targets and quads, not with a memory
profiler. The flat check draws the HUD renderers directly; for the whole game, the proof checks that a flat frame is laid
out in the window again.

On the base commit the same proof fails with 32 misses at three sizes, so it does detect the old behaviour.

## Tests

**No existing test was changed or loosened.** `VrHudZones.ClassicLayout` still refuses the image sizes it refused before.
The game just never asks for them now, so the refusal-by-size tests remain valid.

New: `MA030VrHudAnySizeTests`, 27 cases:

- the ten base placements (10);
- window-to-image mapping at nine sizes, and for a same-size and a minimised window (10);
- mouse buttons and wheels kept (1);
- the game's own pointer after a stereo frame, at three points (3);
- the proof above, over the nine sizes in three runs (3, tier Live, because they need artwork and a GL device).

## Gate

| Step | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 232 tool projects build, no warnings. The script was stopped part-way by a time limit; the rest were built with its own per-project command |
| New tests, 3 times alone | 27 of 27, three times |
| One Fast suite (`tools/run-tests.sh --tier fast --no-build`) | 18,675 cases: 18,664 passed, 4 failed, 7 not executed |
| Glossary links, parity scorecard | OK |

The suite's exit status is FAIL. All four failures were already in `docs/TEST_FLAKES.md`:

- `P1091HudOverlapTests` 1920/default, Classic and Modern: the known golden mismatch, with the ledgered hashes. The base
  commit gives the same Classic hash.
- `ShopLauncherMountNumberingLiveTests` (launcher receipt): passed 3 of 3 alone.
- `StationCombatLiveTests.Cross_side_missile_hits_station_shield...`: passed 3 of 3 alone.

19 Fast tests went over the 16.1 s limit on this shared, busy machine. None is new or touches VR.
`scripts/publish-guard.sh` checks commits, so it has not run on this work; I searched the changed text files for home
paths and email addresses and found none. The new images still need the usual media review before a push.

**One departure from the brief:** it asks for `~/.dotnet/dotnet`, but `global.json` pins SDK 10.0.405 and that install has
only 10.0.404, so it refuses to run here. I unpacked Microsoft's 10.0.405 archive (SHA-512 checked) into a temporary
folder outside the repo. The installed SDK and `global.json` are untouched.

## What still needs a person in a headset

1. Classic in flight with a 1920x1080 or larger window: does it look the same as the accepted 1280x720 layout?
2. Sharpness of the chat, systems list and minimap. The HUD image has the same pixels as at 1280x720, but someone used to
   a large window's menus may find the starmap, command view and loadout softer.
3. The controller pointer with a real aim pose: hangar before the first launch, hangar after a flight, command view,
   starmap, settings panel.
4. The window's mouse on those screens in VR with a window that is not 16:9. The window is stretched over the menu panel,
   while the mirror keeps the eye's shape, so the cursor does not line up with the mirrored picture.
5. Resizing and Alt+Enter while the headset runs, for a flash or a dropped frame.
6. Modern and Jet on their one panel with a large window.
7. A Quest, which uses the same code but was not run (tuning is MA-032).
