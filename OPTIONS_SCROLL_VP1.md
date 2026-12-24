# OPTIONS_SCROLL_VP1 — the Visuals options page fits a small window

**Merged with SD1 (2026-12-24):** SD1 had given the same menu a pointer and a pad of its own, with the volume bars. The merge keeps SD1's input
(`Game1.SoundOptions.cs`) and VP1's scrolling, drawing and row finding. The line numbers below are those of the lane.
The pictures the lane could not take were taken and looked at here (first and last row, both HUD styles); they are not in the repository.

## The problem

The options pages drew every row from one layout: `OptionsMenuModel.LayoutRows`
(`src/Allegiance.ClientCore.Game/OptionsMenuModel.cs:59-63`) puts the first row at
`min(height*0.36, height - count*step - 54)` with a 24 px minimum step, and
`DrawPrivacySettings` painted all of them (`Game1.OptionsMenu.cs`). The Visuals page
has 41 rows (36 flag rows — one range flag takes three — plus sky, sun glare and
antialiasing; `Rendering/VisualFlags.cs`). At 960x540 that is 41 x 24 = 984 px of rows
starting at y = -498: the top rows ran off the screen and over the title, as
`ALEPH_LOOK_AL1.md:178` recorded.

## How the other long lists scroll (brief item 1)

- **Challenge list (MA-037)** — the intro's long list: a window of rows that follows the
  highlight (`ChallengeScreenModel.Window`, `ChallengeScreenModel.cs:183-190`: the
  selected row is never above the window's first or below its last), the mouse wheel walks
  the selection (`Game1.Challenges.cs:54`, wheel read at `:142`), and a click hit-tests the
  **drawn** row rectangles (`ChallengeScreenModel.cs:199-204`, used at
  `Game1.Challenges.cs:56-58`). This is the pattern I reused; no new kind of list.
- **Key bindings** — the in-flight controls list keeps a `firstRow` window around the
  selection (`Rendering/KeyBindingRenderer.cs:96`).
- **Find Server** — does **not** scroll: it draws every server from y = 120
  (`Game1.IntroScreen.cs:886-897`), so a long list overflows there exactly as the old
  options page did. Nothing to copy from it (noted under finds below).
- The "there is more" sign follows GD1's details panel, which spends a reserved last line
  on "X-Y of N" plus the page key (`Game1.Session.cs:1142-1148`).

## What changed

- `OptionsMenuModel.cs`: a `ScrollWindow` record and `Scroll(...)` (`:74-113`) — the
  challenge list's clamp, a scroll top of 112 px under the title/subtitle (`:81`), and a
  fit check that keeps the whole P982 `LayoutRows` geometry whenever the page fits;
  `HitRow(...)` (`:118-130`) hit-tests the very bands the drawer paints (x 60..width-60,
  30 px tall from the row's y - 4). A new page opens at its top (`Open`, `Reset`, `Back`).
- `Game1.OptionsMenu.cs`: `UpdateOptionsMenu` takes the wheel
  (`:78`), the pad's cross/A/B (edge-latched like the keys) and a click, which selects the
  row **drawn** under the pointer and activates it as ENTER does (`:83-85`);
  `DrawPrivacySettings` (`:424-467`) draws only the window's rows, adds the
  "^ more above / v more below" sign under the rows, and keeps the hint and the
  benchmark-sharing line free. A page that fits draws the identical loop at the identical
  geometry — the pre-VP1 pixels (brief item 3), including the 1920x1080 case (41 rows fit:
  y 42..1026, hint at 1044).
- `Game1.IntroScreen.cs:389-393`: the Settings view now feeds `GamePadNavNow()` to the
  menu, so the pad walks it like the challenge list already does.
- Wrap-around is unchanged (`OptionsMenuModel.Move`, `:251`): past the last row the
  selection returns to the first, and the window follows.

## Which pages fit and which scroll (brief item 4)

Asserted by `VP1OptionsMenuScrollTests.Only_the_visuals_page_overflows_a_small_window`
with a desktop client's state (sky, sun glare, AA, voice captions, recordings rows on):

| Page | 800x480 | 960x540 | 1280x720 |
| --- | --- | --- | --- |
| Root (5 rows) | fits | fits | fits |
| Sound (6) | fits | fits | fits |
| Game (10) | fits | fits | fits |
| Chat (2) | fits | fits | fits |
| Mouse (2) | fits | fits | fits |
| **Visuals (41)** | **scrolls** | **scrolls** | **scrolls** |

The Visuals page is longer than all three windows, so it scrolls at every size checked;
at 1920x1080 and larger it fits and is pixel-identical to before. The browser head's
Visuals page has fewer rows (no sky/sun/AA/recordings rows) but the same shape.

## Tests (brief item 5)

`tests/Allegiance.ClientCore.MonoGame.Tests/VP1OptionsMenuScrollTests.cs`, 10 cases:
scroll to the last row (in view, window ends at the last row, sign says more above);
wrap-around still wraps and the window follows to the top and back; a click hits the last
drawn row when scrolled (and nothing above the window or outside the band column); the
selected row is always in view at 480/540/720 for every row of the page; a fitting page
does not scroll and keeps `LayoutRows`' geometry; the fit/scroll inventory above.
**10 of 10, three times alone**, with `ALLEGIANCE_PLAYER_SETTINGS` in a temp file. The
existing options tests (P806, P979, P982 — 51 cases) pass once against the change.
`dotnet build` of the Game, Browser and test projects: 0 warnings, 0 errors.

## Pictures (brief item 6) — not taken; this machine has no display

**I could not take or look at any picture, so none are in `docs/reports/VP1_assets/`.**
This machine has no GPU, no X server and no system Mesa/SDL; the repo's own visual tests
are `[SkippableFact]` for that reason. I extended `tools/p979-visual-proof` (the P979
harness that photographs the production Options → Visuals page from the real backbuffer)
with `--row=last` (`tools/p979-visual-proof/Program.cs`) so it can photograph the page
scrolled to the bottom, and it builds. What I tried here: SDL offscreen (no GL context),
the borrowed Xvfb/Mesa tree in `/tmp/hm1-libs` (its X server never registers GLX — the
module path `/usr/lib/xorg` is not writable without root, and a dlopen/stat redirect shim
did not make the server load it), bwrap/userns (cannot create the module path either),
and the browser/Chromium proofs (playwright and Chromium are not installed here).
On a machine with a display, the four pictures are:

```sh
dotnet build src/Allegiance.ClientCore.MonoGame tools/p979-visual-proof  # the proof pulls the Game project in
for style in classic modern; do for row in first last; do
  SDL_VIDEODRIVER=x11 LIBGL_ALWAYS_SOFTWARE=1 ALSOFT_DRIVERS=null \
  ALLEGIANCE_PLAYER_SETTINGS=$(mktemp -d)/player.json \
  dotnet run --project tools/p979-visual-proof -- ui --style $style --width 960 --height 540 --row $row
done; done
# then move the four p979_visuals_* PNGs into docs/reports/VP1_assets/ (under 1 MB total)
```

## Not checked

- Real wheel, pad and mouse-click feel: no display here, so the input paths are tested
  only at the model level (`HitRow`, the clamp) and by build.
- Pixel identity at 1920x1080 by eye: argued from the unchanged fit geometry and covered
  by the geometry test, not photographed.
- The browser head's rendering of the scrolled page (it builds; its pointer/pad paths are
  compiled out, keys only).
- Pages between the tested sizes (for example 1024x600), and in-flight Visuals pages with
  a rock pack installed (one more row; the window maths is row-count driven).

## Other finds (one line each)

- Find Server has no scroll: more servers than fit overflow the bottom the same way the
  options page used to overflow the top (`Game1.IntroScreen.cs:886-897`).
- The intro ignores `HudStyle` by design (P946; `IntroScreenPainter.cs` header), so the
  Classic and Modern Visuals pages are the same pixels once drawn.
- With benchmark sharing available, its line draws off-screen at 1080p on the long Visuals
  page (pre-VP1 behaviour; the fit check deliberately keeps that pixel-identical).
- `VP1_BRIEF.md` lies untracked in the tree, like `AL1_BRIEF.md`; keep it out of any commit.