# MA031: VR comfort options and a safe way back to the flat screen

Base: `8aa6c8988` (integration), branch `claude/MA031`. Changes are left uncommitted in the working tree.
**Nobody has looked at this in a headset.** Everything below was checked with a fake headset and software OpenGL. The
last section lists what a person must judge.

## What a player gets

**Two new choices, both off.** They are the last rows of the settings panel (Ctrl+F6), shown only when the game was
started in VR, and are saved per player in `player.json`.

- **Darken the edges in hard turns: Off, Low, Medium, High.** While the ship turns or accelerates hard, the edges of the
  view go dark, and they clear when it stops. Only space, ships and the hull go dark. The reticle, contact brackets,
  warnings, gauges and panels keep their full brightness.
- **Snap turn: Off, On.** Ctrl+NumPad 4 and 6, two new joystick commands, or a click of the left or right
  thumbstick turn the player's view in the cockpit by 30°. The ship keeps its course and the reticle stays on its nose.
  Recentring looks straight ahead again.

| Off | High, full strength |
|---|---|
| ![Classic, left eye, off](docs/reports/MA031_assets/classic-plain-left.jpg) | ![Classic, left eye, high](docs/reports/MA031_assets/classic-high-left.jpg) |

More: [Low](docs/reports/MA031_assets/classic-low-left.jpg), [High, right eye](docs/reports/MA031_assets/classic-high-right.jpg),
Modern [off](docs/reports/MA031_assets/modern-plain-left.jpg), [High left](docs/reports/MA031_assets/modern-high-left.jpg) and
[High right](docs/reports/MA031_assets/modern-high-right.jpg). One step to the right: Classic
[left](docs/reports/MA031_assets/classic-snap-left.jpg) and [right](docs/reports/MA031_assets/classic-snap-right.jpg) eye,
[Modern](docs/reports/MA031_assets/modern-snap-left.jpg). The red panels in Classic are the same on the base commit.

**If the headset fails, the match goes on.** The game carries on in its window, still connected, with one message for 20
seconds:

![The message at 1920x1080, Modern](docs/reports/MA031_assets/modern-notice-1920x1080.jpg)

Ctrl+Home, the joystick's recentre button, or a row in the [settings panel](docs/reports/MA031_assets/modern-settings-1920x1080.jpg)
tries again. The row stays after the message has gone. The message also shows when VR was asked for and no headset was
found, which until now only the log said. Same message: [Classic](docs/reports/MA031_assets/classic-notice-1920x1080.jpg),
[Classic 800x480](docs/reports/MA031_assets/classic-notice-800x480.jpg),
[Modern 800x480](docs/reports/MA031_assets/modern-notice-800x480.jpg). In the 800x480 window it sits above the reticle but
covers the top of the gauges.

**With both options off, both eye images are the same bytes as on the base commit**, in Classic and Modern.

## Choices I made

- **The vignette is placed by direction, not by pixel.** One ring is drawn in both eyes around where the head faces, very
  far away. A point in space is therefore equally dark in both eyes, also in headsets whose displays are angled apart.
- **It is drawn after the scene and before everything of the HUD**, so it cannot cover any HUD layer.
- **It follows the ship, not the head.** It starts at 15°/s and is full at 45°/s (hulls turn at 30 to 60°/s), or from 12
  to 30 m/s² of acceleration. It takes about 0.12 s to come and 0.4 s to go. Jumps (alephs, server corrections) are
  ignored, and outside cameras have none. These numbers are my starting values.
- **Snap turn changes only the two eye positions the game is given.** The ship, aim, flight command and HUD never read it.
  The menu pointer does, because it must point where the player sees it.
- **With snap turn on, a thumbstick click no longer recentres.** Holding the menu button still does, and so does Ctrl+Home.
- **The keys are Ctrl+NumPad 4 and 6.** I first used the plain keys; the suite showed that this takes keys players may have
  bound themselves.
- **Ctrl+Home doubles as "try again"** while VR is off, when there is nothing to recentre.
- **Native has none of this**, so there is no native rule to match. The three rows are in `docs/PORT_ADDITIONS.md`.

## Two faults the forced failures found

MonoGame's release build says nothing in either case, so the game now checks for itself.

1. **An image OpenGL could not create.** Drawing into it only gives black. Each new image is now cleared to a colour and one
   pixel is read back. This happens once per image, not per frame.
2. **An image that is gone.** Drawing into it is silent too. The game now asks at each step of the frame, and draws the same
   frame again flat.

The plan (P5) says the game ends if the images cannot be allocated. On this machine's OpenGL that is not what happened: the
base commit kept running with images that did not exist. An error thrown by MonoGame would still have ended it, as the plan
says. The plan's line that the zoned HUD works "only near 1280×720" is out of date since MA030.

## Checks

`tools/ma031-vr-comfort-proof` runs the real game against a loopback server with a fake headset. It takes about 15 s and is run
by `MA031VrComfortTests`.

| Required | Result |
|---|---|
| Both off, same bytes | both eyes, Classic and Modern, equal to a build of the base commit |
| Vignette never covers the HUD | with High at full strength, the HUD's own light is identical in every pixel; the scene behind it is as dark as its angle says, within 2 of 255 |
| Both eyes, no seam | the same holds for each eye, also with displays angled 6° outwards; the ring mesh has no open edge |
| Ship, aim, command | identical with the options off, on, and on with the view turned |
| Snap turn | one step per press; a step back gives the original bytes; nothing while typing chat or when off |
| Images cannot be created | flat in the same frame, one message, still connected; twice in a row, then a retry that works |
| Images lost during play | left eye, right eye and HUD image, each lost between frames, while drawing, and after the scene: flat, one message, still connected, retry works |
| Headset throws or gives up; retry itself fails | the same |
| No per-frame allocation | 0 bytes in 1,000 frames of the new code, options on and off |

An image lost after the scene is drawn leaves that one frame without a flat picture; the window shows an eye's picture instead.

## Gate

| Step | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors, also after the last change |
| `tools/build-tools.sh` | all 245 projects built, before the last small changes below |
| New tests, 3 times alone | 27 of 27 each time, on the final code |
| One fast suite | 19,237 cases, 15 failed (see below); 23 slow tests over the time limit, none of them new |

**Ten of the 15 failures were mine and are fixed.** Six came from the plain NumPad keys, three from the menu pointer in a
test that builds only part of the game, and one from a test's list of joystick commands, which now names the two new ones.
I changed the keys, the pointer code and the text of one settings row after the suite. I did not run the suite again, as the
brief asks for one. Instead I ran the client's key, input, binding, catalog, settings, preferences and VR tests (1,453
passed, 3 skipped) and the `MA030` tests with the real game; all pass.

The other five are in `docs/TEST_FLAKES.md`: `P1091HudOverlapTests` at 1920 in Classic and Modern, with the ledgered hashes,
and `BS1BenchmarkSharingTests`, `DroneSpawnLoadoutTests` and `DockedStationUpdateLiveTests`, whose classes pass 3 of 3 alone.

One existing assertion changed: `VrFrameSinkHostTests` compared the headset frame by reference; the frame is now a plain
value, so that it costs no allocation, and the test compares its contents.

## What still needs a person

**In a headset, on the desktop (the plan asks for at least two people):**

1. **Vignette strength.** Is Low noticeable, and is High bearable? High takes 95% of the light
   beyond 42° from the centre, so ships there nearly vanish; their brackets stay.
2. **When it comes.** Do 15 to 45°/s and 12 to 30 m/s² feel right, or does it flicker in ordinary dogfighting?
3. **How fast it comes and goes** (0.12 s and 0.4 s).
4. **Both eyes together.** Is there any seam, shimmer or edge that only one eye sees? Look left and right while it is on.
5. **Does it help?** Fly the same turns with it off and on.
6. **Snap turn.** Is 30° the right step, and is the jump comfortable? Does leaning after a turn feel natural?
7. **Reading the HUD after one, two and three steps**, and finding the way back to straight ahead.
8. **Thumbstick clicks.** Are they made by accident while flying? Is losing click-to-recentre acceptable?
9. **A menu opened while the view is turned.** Can it be found, and does the pointer hit what it points at?
10. **A real failure.** Unplug the headset, or stop its runtime, during a match. Is the message seen, does the window keep
    going, and does Ctrl+Home bring VR back? Starting OpenXR a second time in one run has never been tried.
11. **Starting with no headset**, then switching it on and pressing Ctrl+Home.

**On a Quest or other Android headset:** the message shows without "try again", because the Android app offers no retry. The
Android app could not be built here (the workload is not installed), so its build with the changed shared code needs checking.
When the headset's own system ends the session, the Android app still pauses the match, as before.
