# MESSAGES_HM2 — the tips at the bottom overlap each other, and the vote line can be covered

HM1 (`MESSAGES_HM1.md`) repaired the red critical messages at the top and named two
places it left. Both are repaired here.

## 1. Ordinary tips at the bottom

**The fault.** The three ordinary (joiner/leaver/money) tips were drawn with a fixed
step of 11 px: `fromBottom = 14 + slot·11` (`HudRenderer.cs:1447` — the loop at
`:1441-1452`; the brief names `:1451`, the draw call — and `ModernHudRenderer.cs:827`,
pre-repair). The native slots sit at 14 / 25 / 34 px
above the bottom edge (`Artwork/dialog.mdl:5347-5349`, `TipTextImage` / `…1` / `…2` on
`SideBottom Point(-300, 14/25/34)`) because the native slot fonts — medBoldVerdana,
medVerdana, smVerdana (`dialog.mdl:2006-2031`) — are ~14 / ~12 / ~9 px tall. The port
draws one tall font (Modern: the 14 pt mono bake, LineSpacing ≈ 21-22; Classic: the
native-classic bake, LineSpacing 14 — `MESSAGES_HM1.md` §1), so the 11 px step
overpainted every line above it, the same fault class as HM1. The port's uniform 11 px
also did not match the native 11-then-9 step.

**The repair.** New pure rule `HudConsoleFormat.OrdinaryTipLineTops`
(`HudConsoleText.cs:273`): the newest line keeps its native place — its box bottom is
`OrdinaryTipAnchorFromBottom` = 14 native px above the viewport bottom
(`dialog.mdl:5349`) — the native three-slot limit holds (`OrdinaryTipSlots`,
`dialog.mdl:5347-5349`; `Game1.HudFeedback.cs:12,61` already caps the list at three),
newest stays at the bottom, and each older line steps up by the real drawn line height
(font LineSpacing × pane scale). Classic passes the tallest of its three slot fonts
(`HudRenderer.cs:1459-1464`) so per-slot fonts can never intersect; Modern passes
`_small.LineSpacing·_scale` (`ModernHudRenderer.cs:838-845`). The reserve pass is
untouched for tips (they are not reserved; radar labels avoid them as free-zone
placement) — only the vote reserve changed (§2).

**What stands below and above.** Below the block: the viewport bottom edge — nothing
draws under the tips, and the native anchor keeps 14·scale of clearance. Above it: the
centre HUD cluster — the crosshair at the screen centre, the gauge rings around it
(Modern: `ModernHudRenderer.GaugeCenter`, `ModernHudRenderer.cs:204-208`, rings of
32·scale radius), and Classic's speed readout at h−108 (`HudRenderer.cs:485-487`).
The block is at most three lines; the worst tested case is Classic 960×540 with the
tallest bracket (23 px): the block top is 83 px above the bottom edge, the speed
readout 108 px — clear. The tests assert the block never crosses the screen centre at
every tested size, scale and line-height bracket.

## 2. The vote line

**The fault.** The vote anchor is 85 + 12·NumChatLines px from the top
(`dialog.mdl:5174`, `VoteTextImageYOffset`; drawn at `HudRenderer.cs:1414` /
`ModernHudRenderer.cs:806`, pre-repair). The critical block's newest line hangs at
50 + 12·chat lines (`dialog.mdl:5173`) — only 35 native px above the vote line, less
than the port's ~22 px line — and HM1 shifts the whole block down when its top would
run into the chat pane (which ends 126 px below the top, `dialog.mdl:5394`). In small
windows (e.g. Modern 960×540, scale 0.75, four criticals, default 7-line pane) the
shifted block's bottom reaches ≈189 px while the native vote anchor sits at ≈127 px:
the block covers the vote. Pinned by
`The_old_fixed_vote_anchor_sits_inside_the_shifted_critical_block`.

**The repair — the vote line moves.** New rule `HudConsoleFormat.VoteLineTop`
(`HudConsoleText.cs:297`): the native anchor when the block leaves room, otherwise the
block's bottom + a 4·scale gap (`VoteClearsCriticalBlockGap`). Why the vote and not
the block: the block cannot move — the chat pane pins it above (HM1) and the native
newest-line anchor below — while below the vote line lies open space down to the
crosshair at the screen centre, and the vote is a single transient line whose whole
point is being readable. Used by Classic (`HudRenderer.cs:1427`), Modern
(`ModernHudRenderer.cs:814`) and the free-zone reserve (`HudRenderer.cs:1000`). The
native `VoteTop` stays for the parity pins, exactly as HM1 kept `CriticalTipTop`.

## 3. Tests

`tests/Allegiance.ClientCore.MonoGame.Tests/HM2TipStackTests.cs` — 960×540,
1920×1080 and 3840×2160 in both HUD styles with 1, 4 and 8 messages (the ordinary cap
is 3, the critical cap 4, so 4 and 8 also pin the limits), line-height brackets
14/17/21/23: no two lines overlap, the newest ordinary line keeps the native bottom
anchor, the block never crosses the screen centre, and the vote line is free of the
block and above the centre. 39 tests, run 3× alone, all pass
(`ALLEGIANCE_PLAYER_SETTINGS` set to a temp `player.json`). They must fail before the
repair: like HM1, the file does not compile against the pre-repair code (new API), and
the two defect pins (`The_old_fixed_11px_step_overpainted_the_line_above`,
`The_old_fixed_vote_anchor_sits_inside_the_shifted_critical_block`) pin the pre-repair
behaviour itself.

## 4. Pictures

No graphics on this machine, so no pictures. `tools/hm1-proof` is extended with
`--normal-tips N` (ordinary bottom tips) and `--vote TEXT` (the vote banner); it builds
with 0 warnings and prints the baked font LineSpacings as before. Claude makes the
pictures.

## Other finds (one line each, not repaired)

- The Jet skin keeps its own tip pitch and the native `VoteTop` anchor
  (`JetHudRenderer.Console.cs:471-488, 857`) — outside this brief's two skins, as in
  HM1.
- Classic now places tip lines by top = anchor − lineHeight instead of by measured
  text height; slots whose font is shorter than the tallest (smVerdana) sit at the top
  of their step. Visual only; no overlap either way.
- No parity CSV row added: the native anchor, limit and order are kept and the step
  change is visual-only, following HM1's precedent. GLOSSARY.md untouched (no new
  system or term).

## Not checked

- The full gate (fast suite, bot matches, both-skins captures, Live lessons) — per the
  brief's limits only the three touched projects were built and only the new tests run.
- The pictures themselves, and the baked LineSpacing values against the brackets
  (HM1 measured ≈21-22 for the Modern bake, inside the tested range).
- Whether the vote line should also clear the chat pane when the pane is configured
  short (native places it at 85 + 12·chatLines regardless; the pane is on the left and
  the vote centred, so they do not actually collide).

## At the merge

The first pictures showed the bottom lines twice as far apart as intended: the label placement moved each one away from its
neighbour. They are now fixed in place like the red ones (`fixedAnchor`). Checked by eye at 960x540 and 1920x1080 in both styles.
Left as it was: at 960x540 the Classic gauge panel covers the left part of the red, white and blue lines.

## HM3 (2026-12-27): the bottom lines and the target pane

Native draws the three bottom tip lines and the target pane at the same bottom edge. With the port's larger text the Modern HUD
showed them on top of each other: "Hammer_bot ejected" lay over the target's name, its armour and shield, and the speed row, in
the default 1280x720 window. While a target pane is up, the Modern HUD now ends the lines just above the pane
(`HudConsoleFormat.OrdinaryTipLineTopsAbovePane`). Where the own-ship readouts leave too little room, the oldest lines give way and
the newest stays. Without a target nothing changes. The Classic HUD keeps the native place.

Checked with `tools/hm1-proof --target 1` at 800x600, 1280x720, 1920x1080 and 3840x2160.
