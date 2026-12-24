# BROWSER_LINES_BR1 — the server list lines that were cut off in a small window

## The problem

In the server browser (`DrawLobby`, `src/Allegiance.ClientCore.Game/Game1.Session.cs:916`) three
lines were drawn longer than a small window, with no wrap:

- the sort-header bar `"[STATUS] GAME RUNNING … (LEFT/RIGHT choose, SPACE sort)"`, drawn at a
  fixed `x=56, y=98` (the header block is `Game1.Session.cs:1003-1015` now);
- the password line — the edit segment (`Rendering/JoinPasswordPrompt.cs:58` `EditLine`) plus the
  remember segment (`JoinPasswordPrompt.cs:91` `RememberLine`) — drawn on one line at `y = h-66`,
  the remember segment 40 px after the edit segment's measured width;
- the bottom key hints ("ENTER join   F find   L filters …"), centred at `y = h-40` (desktop) or
  above the bottom safe-area inset (connect screen, `Connect/ConnectScreenLayout.cs:43` `SafeBottom`);
- and in the GAME DETAILS panel, the `ADDRESS:` line (`ServerListing.cs:305`) was drawn raw at the
  panel's inner width, so a long address ran wider than the panel at 800x480.

At 800x480 all three lines lost text (the key hints on both sides); the details panel's address was
wider than the panel.

## Font metrics — the brief's "11 px per letter" is not the real face (checked)

The brief asked to check "14 px DejaVu Sans Mono, 11 px per letter at the screen's size". Checked
against the bundled face (`src/Allegiance.ClientCore.MonoGame/Content/HUD.spritefont`, size 14,
`Content/Fonts/DejaVuSansMono.ttf`): the glyph advance is 1233/2048 em = **8.43 px per glyph** at
14 px, and the font is monospace (every advance identical). 11 px is the *deliberately wider*
test face `MinimapLayoutTests` uses (`tests/…/MinimapLayoutTests.cs:19-21`), not the real one — the
repo's own audit says "≈8.4 px per glyph" (`tests/…/Skins/P1042cScreenChromeTests.cs:218-219`).
The test parses the bundled ttf and asserts the real width
(`tests/Allegiance.ClientCore.MonoGame.Tests/BR1BrowserLinesTests.cs:66`), and **sweeps both
widths (8.43 and 11)** so the wrap holds either way. Consequence of the real width: at 1024x768
the header and the key hints actually *fit* at 8.43 px/glyph (the report was written against the
wider face); at 800x480 they wrap at both widths, which is what the tests pin down.

## What changed

All decisions are pure functions in a new file,
`src/Allegiance.ClientCore.Game/Connect/LobbyBandLayout.cs` (same pattern as GD1's `DetailsPanel`;
no MonoGame types, no graphics device needed):

- `WrapFooter` (`LobbyBandLayout.cs:105`) — the key hints, per variant (`FooterHints`, :81),
  wrapped to at most `MaxLines = 2` (:72), greedily **between** hints, never inside one; the
  three-space separator keeps the single-line output byte-identical to the pre-BR1 footer.
- `WrapHeader` (:135) — the header cells and the suffix as atomic hints; one line while it fits
  (byte-identical to `LobbyGameSort.HeaderText()`), otherwise two. The second line is only allowed
  while the filter/find line (y=122) is free — with that line active the header stays on one line
  and drops hints instead, so header line 2 and the filter line can never overprint.
- `Layout` (:173) — the whole bottom band: the footer's bottom line keeps its pre-BR1 anchor
  (`h-40` desktop / above the safe-area inset on connect; constants :56-58), extra footer lines
  grow **upwards**; the password edit line keeps `h-66` and the remember segment takes the line
  **above** it when the two segments do not share `w-80` px; the requirement line (`h-96`) moves up
  only as much as it must to clear the password block; `Top` is the band's new top.
- `FitAddressLines` (:219) — the details panel's `ADDRESS:` line: when it is wider than the
  panel's inner width, the address takes a line of its own (label above, indented value below); if
  the value alone is still too wide it is shortened with a trailing `...`, the same ellipsis the
  list's rows use (`Rendering/TeamPaneRenderer.cs:107` `Fit`). Other lines are untouched; a line
  that fits is returned unchanged.
- `LobbyGameSort.HeaderText` was split into `HeaderCells()` + `HeaderSuffix`
  (`LobbyGameSort.cs:216-244`); `HeaderText()` joins the parts exactly as before (test :253).
- `ConnectScreenLayout.DetailsBandTop` / `DetailsPanel`
  (`Connect/ConnectScreenLayout.cs:76,102`) gained an optional `grownBandTop` parameter: the
  details panel ends above the grown band top too (the effective top is the higher of the grown
  top and the pre-BR1 formula, which still wins over the button row on the connect screen). Null
  keeps the pre-GD1/BR1 geometry exactly — the existing GD1 tests pass unchanged.
- `DrawLobby` wiring: metrics measured from the loaded font
  (`Game1.Session.cs:926`, monospace advance from `MeasureString`), header wrap (:1009), band
  layout before the panel is sized (:1043), address fit + `grownBandTop` (:1060, :1070), and the
  band's own draw (:1170-1206). Classic and Modern share this one path (the HUD style changes
  fonts/colours, never this text or these rules), and the desktop and connect screens share it too
  (the `connect` flag only moves the footer anchor and the band top).

## The drop order (chosen, and written down)

When two lines are not enough, hints are left out least-important-first; the brief's keepers
(ENTER, F, I, ESC) never go:

- default footer — keep `ENTER join`, `F find`, `I details`, `ESC`; drop `R refresh`, `C reset`,
  `ARROWS+SPACE sort`, `P player`, `L filters`, `UP/DOWN` (conveniences first; the browser's
  primary actions last; navigation stays as long as it fits). `LobbyBandLayout.cs:91-97`.
- filter footer — keep `ENTER join`, `ESC clear`; drop `UP/DOWN select`, `BACKSPACE delete`,
  `TYPE to filter`.
- connect footer — keep `TAP a row or BUTTON`, `A/CONNECT join`, `B back`; drop `X EDIT`, `Y ADD`
  (it fits at every tested size; the order only matters for a pathological window).
- header — the cells are data and stay; drop the `(LEFT/RIGHT choose, SPACE sort)` suffix first,
  then the right-hand cells (`SETTINGS`, `CORE`, …).

## Tests

`tests/Allegiance.ClientCore.MonoGame.Tests/BR1BrowserLinesTests.cs` (13 tests): 800x480,
1024x768, 1280x720, 1920x1080 × the real and the wide glyph width × line spacings 14/17/18/22/23
(the real face's spacing is a draw-path input; swept like GD1 does):

- no text outside the window (side margins, panel edges), no two lines on top of each other
  (footer stack, password vs footer, requirement vs password);
- hints never split, never lost; the single-line output is byte-identical to the pre-BR1 strings;
- at 1920x1080 every position is the pre-BR1 one and the details panel rectangle is unchanged;
- the drop path keeps ENTER/F/I/ESC at a 400 px window and drops `R refresh` first;
- the address line splits onto its own line and then ellipsizes like the list.

Ran 3× alone (with `ALLEGIANCE_PLAYER_SETTINGS` pointed at a temporary `player.json`): 13/13
passed each time. The existing `GD1DetailsPanelLayoutTests` + `ConnectScreenLayoutTests` (13
tests) pass unchanged. **No pictures were taken** — this machine has no graphics, per the brief.

Builds: `src/Allegiance.ClientCore.Game` and the test project, 0 warnings 0 errors (only the
projects touched were built; no fast suite, no bot matches, per the limits).

## What was not checked / not done

- No screenshots or visual capture (forbidden here; Claude takes the real ones).
- The real face's `LineSpacing` value: not verifiable without a graphics device (the HUD.xnb parse
  was inconclusive); the tests sweep 14–23 px like GD1 does.
- The full gate (fast suite, `build-tools.sh`, both client projects) — left to Claude per the
  brief's limits.
- The connect screen's key-hint footer never wraps at the tested sizes (62 chars), so its wrap and
  drop paths are exercised only through the pure functions, not through a wrapped connect footer.

## Other finds (one line each)

- On the connect screen at 800x480 the password line (h-66 = y 414) overlaps the button row
  (y 376–416) — pre-existing, untouched (out of scope).
- A wrapped connect-screen footer would reach the button row — unreachable at the tested sizes,
  noted only.
- Other details-panel lines (e.g. the PASSWORD/CONNECT sentences) can also exceed the panel's
  inner width at 800x480 — pre-existing; only the address was in scope.
- The MA-042 terms sentence can sit flush against a lifted requirement line at small line
  spacings — no overlap, 0 px gap at worst; left as is.

## Added at the review

Real client pictures at 800x480 (Classic, Modern) and 1024x768 showed that the orange sentence about a missing pack still kept its old place and ran over the
wrapped password lines. It now ends above the grown band. In the client a letter is 11 px wide, not 8.43, so 1024x768 wraps too.
