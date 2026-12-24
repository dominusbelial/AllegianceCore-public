# CONNECT_SCREEN_BR2 — the connect screen and the details panel in a small window

BR1 (`BROWSER_LINES_BR1.md`) wrapped the server list's long lines and noted two
more faults at 800x480. Both are fixed here; the fixes are pure functions in
`src/Allegiance.ClientCore.Game/Connect/LobbyBandLayout.cs` and
`Connect/ConnectScreenLayout.cs`, wired in `Game1.Session.cs` (`DrawLobby`),
exactly like BR1. No pictures were taken (this machine has no graphics; Claude
takes the real ones).

## The problems (checked in the code)

1. **Connect screen:** the button row is anchored above the bottom safe-area
   inset: `ComputeButtons` put it at `y = h - SafeBottom(h) - 40`, height 40
   (`Connect/ConnectScreenLayout.cs:176` pre-change; `SafeBottom` at :43 is
   `max(64, h*0.084)`). At 800x480 that is y 376..416, while the password edit
   line was drawn at `h-66` = 414 (`Game1.Session.cs`, via
   `LobbyBandLayout.Layout`, `LobbyBandLayout.cs:186`) — on the row. The
   requirement line (`h-96` = 384) lay on the row too; the brief only named
   the password line. At 1024x768 (buttons 663.5..703.5, password 702) and
   1280x720 (buttons 616..656, password 654) the same overlap exists. At
   1920x1080 the row is 949.3..989.3 and the password line 1014 sits BELOW
   it — no overlap there.
2. **Details panel:** only the ADDRESS line was fitted (BR1's
   `FitAddressLines`, `LobbyBandLayout.cs:246`). The other lines can be wider
   than the panel: the PASSWORD sentence is 49 characters
   (`ServerListing.cs:311`) and the CONNECT sentence 44 (`ServerListing.cs:321`);
   the panel's inner width is `min(400, w*0.34) - 28` (`Game1.Session.cs:1062`
   call site, panel at `ConnectScreenLayout.cs:102`): 244 px at 800x480
   (28 characters at 8.43 px, 22 at 11 px), 372 px at 1920x1080 (44 / 33).
   So those sentences ran past the panel's right edge — at every tested size,
   at both widths.

## Font widths

The brief: "in the client a letter is 11 px wide, not 8.43". BR1 measured
8.43 px from the bundled ttf (`BR1BrowserLinesTests.cs:66`). Both are swept in
every test — 11 first, as the brief says, 8.43 second — with BR1/GD1's line
spacings (14/17/18/22/23). The client still measures the width from the loaded
font (`Game1.Session.cs:926`); nothing hard-codes either value.

## What changed

- `Connect/ConnectScreenLayout.cs` — `ButtonRowHeight` (:171) and
  `ButtonsTop(viewportHeight)` (:173) are new pure functions; `ComputeButtons`
  (:176) derives the row from them, so what the band clears is what gets
  drawn. The row's geometry itself is untouched (test: the buttons never
  move).
- `Connect/LobbyBandLayout.cs` `Layout` (:186) — on the connect screen, when
  the password block would land on the button row, the whole block lifts to
  end directly above it (`buttonsTop - lineSpacing`; :210-221). The lift fires
  only on an actual overlap: at 1920x1080 the pre-BR2 line sits below the row,
  so nothing moves there. The requirement line, the orange sentence and the
  details panel stack above the block in turn through `band.Top` (the
  requirement line follows `passwordTop`; the panel already receives
  `grownBandTop: band.Top`, `Game1.Session.cs:1072`; the sentence now takes
  its bottom from `TermsBlockBottom`, :278, wired at `Game1.Session.cs:1184`).
- `Connect/LobbyBandLayout.cs` `WrapDetailsLines` (:296) — every panel line
  wider than the panel wraps BETWEEN WHOLE WORDS; continuation lines are
  indented like their value (the column the value starts in — the panel's own
  continuation convention, `         (missing)`); when that column cannot hold
  the longest word the indent falls back to 2 spaces (`WrappedValueMinIndent`,
  :76 — the address value's indent); a word wider than the panel even at 2
  spaces is shortened with a trailing `...`, so no text ever shows outside the
  panel. The ADDRESS line keeps BR1's rule: `WrapDetailsLines` runs
  `FitAddressLines` first (:246). Lines that fit come back byte-identical —
  the same list instance. `DrawLobby` now calls it
  (`Game1.Session.cs:1062`), so the page count fed to `DetailsPanel`
  (`Game1.Session.cs:1070-1072`) and the "1-N of M PageDown" indicator count
  the WRAPPED lines.
- `GLOSSARY.md` — a BR2 entry after BR1's.

## Where the brief and the code disagree

- **"At 1920x1080 every position and every line stays exactly the same."**
  The band does: every anchor (h-66, h-96, the footer, the panel rectangle)
  is the pre-BR2 one and the lift never fires there (tested). But the PASSWORD
  (49 chars) and CONNECT (44 chars) sentences are wider than the 400 px panel
  at BOTH widths — 413/371 px at 8.43, 539/484 px at 11, against 372 px of
  inner width. They never fit at ANY size, so they wrap at 1920x1080 too; that
  is fault (2) working where it was always broken. Every line that fits, and
  every position, is unchanged.
- **Pre-existing 1920x1080 connect overlaps, frozen by "1920 unchanged":** the
  requirement line (h-96 = 984) grazes the button row (ends 989.3) and the
  connect footer (995.3); the footer (995.3 + line spacing) reaches the
  password line (1014) at spacings ≥ 22; the orange sentence (bottom
  `band.Top - 6`) sits on the button row. All four are pre-BR1 anchors
  (h-96, h-66, h-SafeBottom+6, the button row); BR2 changes none of them. The
  tests name these pairs as the only permitted overlaps, at 1920x1080 only.
- The brief's "password line (h-66, y 414) lies on the row (376 to 416)" is
  confirmed; the requirement line lay on the row too (384), fixed by the same
  lift.

## Tests

`tests/Allegiance.ClientCore.MonoGame.Tests/BR2ConnectScreenTests.cs` (10
tests), pure functions, no graphics device, no pictures. Matrix: 800x480,
1024x768, 1280x720, 1920x1080 × desktop and connect × with and without a
password × with and without the orange sentence × char widths [11, 8.43] ×
line spacings [14, 17, 18, 22, 23]. The orange sentence is the REAL refusal
`GameTermsCheck.Refusal` writes plus the crystal-pack clause; the panel
content is GD1's longest listing.

- the button row never moves;
- on the connect screen at the lift sizes the password block ends directly
  above the row, the requirement line above the block, the sentence above the
  band's top, the panel above both;
- at 1920x1080 the connect band keeps its pre-BR2 anchors and the lift never
  fires;
- no two texts on top of each other and no text on a button (the frozen
  1920 pairs excepted, named in the test);
- nothing outside the window or the panel; every wrapped line fits the inner
  width;
- every too-wide line wraps between whole words, indented like its value
  (column or the 2-space fallback), no content lost (lines re-join to the
  original), the address keeps BR1's own-line-then-`...` output exactly;
- the page count counts the wrapped lines, and paging reaches the last wrapped
  line;
- when everything fits, the same list instance comes back and the anchors are
  the pre-BR2 ones.

Ran 3× alone (with `ALLEGIANCE_PLAYER_SETTINGS` pointed at a temporary
`player.json`), together with `BR1BrowserLinesTests`,
`GD1DetailsPanelLayoutTests` and `ConnectScreenLayoutTests`: 36/36 passed each
time. Builds: `src/Allegiance.ClientCore.Game` and the test project, 0
warnings 0 errors (only the touched projects; no fast suite, no bot matches,
no `tools/build-tools.sh`, per the limits).

## What was not checked

- No screenshots or visual capture (forbidden here; Claude takes the real
  ones), so the lift and the wraps are proven on the geometry model only.
- The real face's `LineSpacing`: not verifiable without a graphics device;
  swept 14–23 like BR1/GD1.
- The 11 px letter width is the brief's measurement of real pictures, not
  re-measured here; both widths are swept anyway.
- The full gate (fast suite, `build-tools.sh`, both client test projects,
  AOT) — left to Claude per the limits.

## Other finds (one line each)

- The server row list paints to the window bottom, so at small heights rows
  can run under the lifted password block and the footer band — pre-existing,
  untouched (out of scope).
- A panel label wider than the panel would overflow its first line; the
  longest label today ("FRIENDLY FIRE: ", 15 chars) fits everywhere.
- The connect footer's key hints never wrap at the tested sizes (BR1 noted
  the same), so its wrap path stays exercised only through the pure functions.
- `ExpansionPack.Explain` appends the crystal-pack clause by reading the
  artwork folder; the test reproduces its shape but not its file lookup.