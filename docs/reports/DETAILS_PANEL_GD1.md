# GD1 — the GAME DETAILS panel and the footer

## The bug

On the server browser, `I` opens the GAME DETAILS panel. Its rectangle was sized
`30 + lines * LineSpacing + 12` high from `ListTop` (174) with no bottom clamp, so
at 800x480 a long panel (23 lines for the longest listing) reached y=607 — over the
password line (h-66), the requirement line (h-96) and the key-hints footer (h-40),
and off the window (480). See `docs/reports/P1191_assets/p1191_details_classic_800x480.png`
and the `before` pictures below.

Code, before the fix: `src/Allegiance.ClientCore.Game/Game1.Session.cs` DrawLobby —
the panel was sized at old lines 1003-1009 (`bh = 30f + lines.Count * LineSpacing + 12f`,
no clamp) and every line drawn at old lines 1049-1051. The footer elements it ran over
are drawn at `Game1.Session.cs:1131` (requirement line, h-96), `:1146` (password edit
line, h-66) and `:1162` (key-hints footer, h-40 desktop / above the safe inset on
connect). The lines themselves come from `ServerDirectorySearch.DetailsLines`,
`src/Allegiance.ClientCore.Game/ServerListing.cs:297`.

## The fix

- `src/Allegiance.ClientCore.Game/Connect/ConnectScreenLayout.cs:71` — new
  `DetailsBandTop(viewportHeight, connect, passwordRequired)`: the highest y the bottom
  band is painted at (button row and footer text on the connect screen, the password
  line, the requirement line when the selected game needs one). Pure geometry, next to
  the existing `ConnectScreenLayout` constants. The MA-042 terms sentence is not part of
  the band: it is routed to the LEFT of the panel (`Game1.Session.cs:1135`), so it can
  never overlap the panel horizontally.
- `ConnectScreenLayout.cs:95` — new `DetailsPanel(...)`: the panel rectangle plus the
  window of lines it shows. While every line fits above the band the rectangle is
  exactly the pre-GD1 one (right column, `ListTop`, `30 + n*spacing + 12`), so
  1920x1080 is unchanged. When the lines do not fit, the last body line becomes an
  indicator ("1-8 of 23  PageDown") and the body pages: no line is dropped
  silently and no text is made smaller.
- `Game1.Session.cs:1027` — DrawLobby sizes the panel through `DetailsPanel`;
  `:1070` draws the visible window; `:1073-1082` draws the indicator on the reserved
  last line.
- `Game1.Session.cs:651-666` — PageUp/PageDown page the panel while it is open. Both
  keys are free in this context: the catalogue binds them only to CHAT, COMMANDED SHIP,
  CAMERA, LOCAL SKIRMISH, FREE-CAM and SYSTEM (`Rendering/InputActionCatalog.cs:257,424,
  456-459,584,587,614-615`), never to the LOBBY group, and no raw-key handler in the
  Lobby state reads them (grep-verified). The scroll resets when the panel opens
  (`:647`) and when the selection moves (`:546`, `:552`).
- `Game1.cs:1521-1523` — the three new private fields.

Free space first: I checked starting the panel higher and widening it. Higher is not
free — the top band (title 16, polling 52, header 98, filter 122, banner 146) spans the
full width including the panel's column (`Game1.Session.cs:905-960`, the banner fits to
`w - 120`), so a higher panel would cover the banner. Wider does not help: the lines are
one fact per line, so width never removes a line. Paging is the only honest option at
800x480, and it is what the panel now does.

Classic and Modern share DrawLobby; the panel path uses only `_hudSmall` and the shared
geometry, so both styles get the fix.

## Tests

`tests/Allegiance.ClientCore.MonoGame.Tests/GD1DetailsPanelLayoutTests.cs` — 7 tests,
pure geometry (no graphics device), following how `MinimapLayoutTests` measures text and
`P1091HudOverlapTests` reasons about layout:

- the longest listing (password, ruleset, TWO content packs — a core and its own models
  are ONE item per `GameTermsCheck.Items`, P1191 — plus hosted/location/games/starts and
  the full P806/P856 game block) really carries 23 lines;
- at 800x480, 1024x768, 1280x720 and 1920x1080, for line spacings 14/17/18/23, connect
  and desktop, with and without a password: the panel ends above the footer band, stays
  inside the window, every painted line (and the indicator) stays inside the panel box,
  and paging reaches the first and the last line;
- at 800x480 the longest panel really pages (the bug case is covered);
- at 1920x1080 everything fits and the rectangle equals the pre-GD1 formula exactly.

Run 3 times alone with `ALLEGIANCE_PLAYER_SETTINGS` pointed at a temporary
`player.json` (the project's `TestPlayerProfile` module initializer also isolates it):
`Passed! - Failed: 0, Passed: 7` three times.

## Pictures

The task's machine has no graphics, so its stand-in pictures and the tool that drew them were left out at the review. The review took real
client pictures with `tools/ma042-terms-proof` (new step `details_end`) at 800x480 in Classic and Modern, and at 1024x768 and 1920x1080 in
Classic: the panel ends above the bottom lines, both pages show every line, and the larger windows show no page line.

## Changed at the review

- One key press moves a whole page (it moved one line, although the text said page), and pressing on at the end no longer has to be undone.
- The two keys are now actions in the key list (`LobbyDetailsUp`, `LobbyDetailsDown`), so a player can change them; the full suite refused raw keys.
- The page line names only the key that helps now ("1-8 of 23  PageDown", on the last page "PageUp"), so it stays inside the panel at 800x480.

## Not checked / missing

- Paging is keyboard-only: no touch or gamepad control.
- A long address can still be wider than the panel at 800x480, as before.

## Other finds (one line each)

- The MA-042 terms sentence box already avoids the panel horizontally
  (`Game1.Session.cs:1135`), so it needed no change.
- At 800x480 the fixed panel shows 8 of 23 lines for the longest listing; every size in
  the brief's test list fits the longest listing without paging except 800x480.
- `DetailsLines` can emit a state line ("         (missing)") whose 9-space indent is a
  magic constant in `ServerListing.cs:318`; left alone.
