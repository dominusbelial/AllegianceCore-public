# MESSAGES_HM1 — critical tips overlapped each other at the top of the screen

The 2026-12-24 report: four red "<pilot> has discovered a Helium 3 asteroid in sector …"
lines at the top centre, each covering part of the next (Modern HUD, 3840x2128).

## 1. Where the lines are placed and drawn, and why they overlap

The messages are critical tips (`ClientWorld.MissionEntry.cs:152-171` builds the text and
the critical flag; `Game1.Feedback.cs:85` → `Game1.HudFeedback.cs:24-55` routes them into
the four critical slots). Both skins drew them with the native 14 px slot step:
`HudConsoleFormat.CriticalTipTop` (`HudConsoleText.cs:208-209`, step constant
`CriticalTipSpacing = 14` at `:190`, from dialog.mdl:2075-2077) at
`HudRenderer.cs:1422` (Classic) and `ModernHudRenderer.cs:814` (Modern), pre-repair.

Why they overlap: the text is drawn taller than the 14 px distance between lines. Native's
14 px step fits native's 14 px medBoldVerdana; the port's Modern font (`Content/HUD.spritefont`,
DejaVu Sans Mono baked at Size 14 — MonoGame sizes are points, so em = 18.67 px,
`docs/reports/FONT1_NATIVE_HUD_FONTS.md:24-27`) has a baked line of ≈21-22 px. Both step and
text scale together in Modern (× `_scale`), so the overlap is a fixed fraction at every window
size and HUD scale — at 2× desktop density (the 3840x2128 case) ≈15 px of a ≈43 px line, the
"half a line" in the report. Classic does **not** overlap: it draws the native-classic
medBoldVerdana bake (`Game1.Lifecycle.cs:329-334`, DejaVu Sans Bold em 12 → LineSpacing 14,
`FONT1_NATIVE_HUD_FONTS.md:37,104-106`), which equals the 14 px step, and Classic's TextScale
is fixed at 1 (`HudRenderer.cs:730`). So: **Modern, every window size and scale; Classic, none.**

## 2. How the original places them

- Four slots only, newest in slot 0, older ones scroll up: `WinTrek/console.cpp:590-593,
  726-729, 1047-1060`. Each expires after 7.5 s (30 s in training): `console.cpp:913-932`.
- Placement: the group hangs at SideTop, its Y offset −50 − 12·NumChatLines:
  `Artwork/dialog.mdl:5173, 5176, 5341`; each line is a centred 620-wide red medBoldVerdana
  StringImage (`dialog.mdl:2039-2070`); slots 1-3 translate up by 14/28/42 px
  (`dialog.mdl:2072-2078`) — 14 px because native medBoldVerdana is 14 px tall.
- Width limit: text wider than 620 px wraps, and native inserts a blank tip after it as an
  explicit hack (`console.cpp:1067-1072`). The port has no counterpart (fitted by
  `DrawMeasuredText` instead — `FONT1_NATIVE_HUD_FONTS.md`, "Critical-tip wrap check").

(The brief names `Allegiance/src/WinTrek/`; on this machine the native tree is at
`/srv/corpus/Allegiance/src/WinTrek/` and `/srv/corpus/Artwork/`.)

## 3. The repair

New pure rule `HudConsoleFormat.CriticalTipLineTops` (`HudConsoleText.cs:211-235`): the block
keeps the native newest-line anchor (50 + 12·chatLines)·scale and the native four-slot limit
(console.cpp:590-593 — not a new limit), steps by the **tip font's own drawn line height**
(LineSpacing × pane scale), and shifts the whole block down when its top would run into the
chat pane, which ends 126 px below the top edge in both skins (dialog.mdl:5394,
`ChatPaneLayout.BottomFromTop`). Used by Classic (`HudRenderer.cs:1418-1432`), Modern
(`ModernHudRenderer.cs:809-814`) and the matching reserve pass (`HudRenderer.cs:988-997`).
The block therefore stays between the chat lines above and the crosshair (screen centre) below;
`CriticalTipTop` itself is unchanged (parity pins).

## 4. Tests

`tests/Allegiance.ClientCore.MonoGame.Tests/HM1CriticalTipTests.cs` — 1, 4 and 8 messages at
960x540, 1920x1080 and 3840x2128 in both styles, line-height brackets 14/17/21/23 px:
no two lines overlap, the block clears the chat pane and the crosshair; plus the native-anchor
and old-step defect pins. 20 tests, run 3× alone, all pass (`ALLEGIANCE_PLAYER_SETTINGS` set to
a temp `player.json`). Red check: with the old 14 px step restored inside the new function,
13 of 20 fail; before the repair the test file could not compile (new API) — the defect itself
is pinned by `The_old_fixed_14px_step_overpainted_the_line_above`.

## 5. Pictures

The Mac lane has no OpenGL, so the pictures were made at the merge with `tools/hm1-proof` (offscreen, software GL): four messages with a
full chat pane, Modern at 3840x2160 (display scale 2), 1920x1080 and 960x540, Classic at 1920x1080. No line touches another and none
touches the chat pane. At 960x540 the lines cross the ammo and energy arcs, which sit that high in so small a window. The tool draws
Classic with the general HUD font (line 22 px), not the native bake (14 px) the game uses. The pictures are not in the tree.

## Other stacked lines with the same fault (named, not repaired)

- Ordinary tips at the bottom: fixed 11 px step (`HudRenderer.cs:1451`,
  `ModernHudRenderer.cs:827`) with the same tall Modern font — same overlap class at the
  bottom edge (Jet's tip stack measures its pitch and is fine).
- Vote banner (`VoteTop`, dialog.mdl:5174): the shifted critical block can reach the vote row
  in small windows while a vote is up.

## Not checked

- The baked HUD font has LineSpacing 22 (printed by the tool); it lies inside the tested brackets.
- Jet skin's caution stack layout (own pitch logic, outside the brief's matrix).
- Full gate (fast suite, both-skins captures, Live lessons) — per the brief's limits, only the
  touched projects were built and only the new tests run.
