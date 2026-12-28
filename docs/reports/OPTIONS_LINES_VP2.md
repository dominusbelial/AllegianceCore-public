# OPTIONS_LINES_VP2 — long options-menu lines are cut in small windows

VP1 (`OPTIONS_SCROLL_VP1.md`) made the options pages scroll; the lines themselves were still
painted whole and ran out of the window on the right at 800x480 and 960x540, taking the
`  (K)` key with them. This change cuts a line that does not fit, keeps the selected row's
whole explanation visible, and fixes the Sound page's double-acting M (SD1).

## 1. What does not fit (brief item 1)

A row's drawn text anchors at x 72 and the selection band ends at `width - 60`
(`OptionsMenuModel.Band`, `src/Allegiance.ClientCore.Game/OptionsMenuModel.cs:67`), so a
line has `width - 132` px. Measured with a real `SpriteFont.MeasureString` — the HUD font is
DejaVu Sans Mono baked at 14 px (`src/Allegiance.ClientCore.MonoGame/Content/HUD.spritefont`),
a monospace with a 1233/2048-em advance, so 8.43 px per glyph; the tests build that font
headlessly the way `Hud15CommandIconTests.cs:176-183` does, and the screen itself measures
with the live `_hudSmall` (`Game1.OptionsMenu.cs`, `DrawPrivacySettings`). Which rows are cut
(Visuals-page state as in the VP1 tests; every other page fits every width tested):

| Window | Rows cut (all on the Visuals page) |
| --- | --- |
| 800x480 | New sun; Sky light; Planets; Instant build hand-off; What is this for?; Aleph bomb pulse; **Glow from thrust keys**; Engine glow fade; Explosion ejecta; Station damage wear; Cockpit display (+ its "inactive" note); Contact marker fade |
| 960x540 | What is this for?; Cockpit display (+ note); Contact marker fade |
| 1280x720 | Cockpit display (+ note) — the only line past 1148 px |
| 1920x1080 | none |

Rows without an explanation ("Music Volume Up", the volume rows) cannot be cut and none of
them overflow at these widths.

## 2. What changed (brief items 2-4)

- `OptionsMenuModel.cs`: `Row` carries a `Detail` — the explanation after the " - " that
  follows the name and state (`:288`); the Visuals rows, the Sky and Sun-glare rows set it
  (`VisualPageRows`). `ClipLine` (`:154`) cuts a line that does not fit: name and state
  whole, the explanation cut at a word and ended in "...", the `  (K)` key re-attached at
  the very end; a line with no explanation, or whose name alone overflows, is left whole.
  `WrapWords` (`:184`) wraps the selected row's whole explanation at word boundaries. `Scroll`/`HitRow` take an optional
  `detailRoom` (`:98`, `:126`): the room comes off the scroll window's bottom, and only
  where something was cut — a page where nothing was cut passes 0 and keeps the pre-VP1
  pixels exactly (brief item 3).
- `Game1.OptionsMenu.cs` `DrawPrivacySettings`: measures every row with
  `_hudSmall.MeasureString` (`:422`), draws the clipped line (`:437`), and for a cut
  selected row wraps its whole explanation into the free space at the bottom of the page
  (`:443`, placed under the sign/hint/sharing line at `:454-471`). The room is cached
  (`_optionsDetailRoom`, `:17`) so the pointer hit-test uses the same window
  (`Game1.SoundOptions.cs:84`).
- The browser client compiles the same files and still builds
  (`Allegiance.ClientCore.Game.Browser`, 0 warnings); its share line is off, so the detail
  block simply sits under the hint.

## 3. The Sound page's M (brief item 5)

Confirmed and fixed, one small change: the Sound page's first row is native's
`idmToggleMusic` with hotkey 'M' (`OptionsMenuModel.cs`, Sound rows; WinTrek.cpp:4492), and
`UpdateOptionsMenu` ran the row hotkey and then the global
`if (Press(Keys.M) ...) OptionsMusic.Toggle();` — two toggles, so nothing happened
(SD1, `SOUND_LARGE_BATTLES_SD1.md:224`). The global toggle now yields when the page used the
letter as a row hotkey: `Press(Keys.M) && !hotkeyRan && ...` (`Game1.OptionsMenu.cs:224`).
M still toggles the music on every page that has no M row.

## 4. Tests

`tests/Allegiance.ClientCore.MonoGame.Tests/VP2OptionsMenuLinesTests.cs` (8 tests, run 3x
alone, all pass; the 215 existing options/visuals/sound tests pass with them):

- which rows are cut at 800/960/1280 (the tables above) and that nothing is cut at
  1920x1080 on any page;
- for every cut row at every width: name and state whole, the kept explanation a whole-word
  prefix of the original, the line ends "..." then the key, and the cut line measures inside
  the window;
- the wrapped explanation stays inside the window and loses no word;
- the scroll window reserves the detail room only where something was cut, and a page where
  nothing was cut keeps the pre-VP1 geometry;
- the M key: the Sound row owns 'M', and the source guard `!hotkeyRan` is in place.

## 5. Added in review

- The room at the bottom is that of the page's longest cut explanation, whichever row is
  selected; before, the list moved each time the selection passed a cut row.
- At 1920x1080 the first rows of the Visuals page ran through the title (older than VP1).
  Rows that would start under the title no longer count as fitting, so that page scrolls.
- Pictures looked at: 800x480 (first, tenth and last row), 960x540, 1280x720, 1920x1080
  (`tools/p979-visual-proof -- ui --row N`).

## 6. What I did not check

- The browser run (build only), the `_hudSmall.LineSpacing` value on a real device (the
  detail block's spacing is font-driven, not hard-coded), and a click on a scrolled page
  with the detail block showing (the room is shared through `_optionsDetailRoom`, but I did
  not exercise the pointer path headlessly).

## 7. Other finds (not touched)

- Find Server draws every server from y 120 without scrolling (`Game1.IntroScreen.cs:886-897`),
  so a long server list overflows there exactly as the options page used to (VP1 noted it too).
- The desktop em-dash replacement happens per row before cutting, so a cut line can never
  contain a glyph the HUD font lacks; the wrapped detail goes through `FontText.Safe` in the
  painter as before.
