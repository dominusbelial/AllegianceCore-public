# SERVER_LIST_VP3 — the Find Server list fits the window and keeps its server

## What was wrong

`DrawIntroFindServer` (`src/Allegiance.ClientCore.Game/Game1.IntroScreen.cs:871`) drew every
found server from y 120 in steps of 26, through the password line (h - 74), the F8 checkbox
line (h - 52) and the hint (h - 26), and over the password requirement line (h - 104) when
the selected game needs one. The cursor was a row number, `_introFoundIndex` (gone; the field
is now `_introFindWindow` at `:76`), while the list is re-filtered and re-sorted on every
display pass (`:876-882`) and the scan keeps adding servers (`:662-668`, `:699-710`). A row
number therefore pointed at a different server as soon as one with an earlier name arrived.

Native has neither problem: its list is a scrolling `ListPane`
(`WinTrek/introscreen.cpp:804`, painter and list at `:815-818`) that keeps the selected item
in view (`effect/listpane.cpp:412-450`, `VerifyScrollPos`: the selection is moved to the
window's bottom when it is below it and to its top when it is above), and `FindGames`
updates its items in place instead of copying the list "to make sure scrolling an selection
work" (`WinTrek/introscreen.cpp:935-967`), matching old to new by session GUID
(`:950-951`); unmatched items are removed (`:963-965`).

## Room at the bottom (brief item 1)

Fixed block, in 14 px HUD font (`Content/HUD.spritefont`), measured down from the height:

| item | y | drawn at |
| --- | --- | --- |
| password requirement line (only when the selected game needs one) | h - 104 | `Game1.IntroScreen.cs:952-954` |
| password edit line with its character count | h - 74 | `:965-973` |
| F8 "remember password" checkbox line | h - 52 | `:962-964` |
| hint | h - 26 | `:975-978` |

A row's band is y - 3 .. y + 17 (step 26), so the rows keep 4 px clear of whichever line is
highest. Rows that fit (`IntroFindServerWindow.Capacity`, `src/Allegiance.ClientCore.Game/IntroFindServerWindow.cs:95`):

| window | without the requirement line | with it | when scrolling (one row spent on the sign) |
| --- | --- | --- | --- |
| 800x480 | 11 | 10 | 10 / 9 |
| 960x540 | 13 | 12 | 12 / 11 |
| 1280x720 | 20 | 19 | 19 / 18 |
| 1920x1080 | 34 | 33 | 33 / 32 |

Two lines above the password block also take room, as VP1's detail block does: the MA-042
ruleset warning (wrapped upward from h - 82, or h - 110 with the requirement line,
`Game1.IntroScreen.cs:899-909`) and the join refusal line at h - 132 (`:980-981`).

## What changed

- New pure model `src/Allegiance.ClientCore.Game/IntroFindServerWindow.cs`: the window
  (`Scroll`, `:171`), the bottom block (`RowsBottom`, `:90`; `Capacity`, `:95`), the
  "^ more above / v more below" sign (`Sign`, `:102`) and the cursor by
  `DiscoveredServer.HostPort` (`Follow`, `:119`; `Move`, `:143`; `Select`, `:152`;
  `Server`, `:160`). The clamp is the challenge list's / VP1's
  (`ChallengeScreenModel.Window`, `OptionsMenuModel.Scroll`) and native's `VerifyScrollPos`.
- `Game1.IntroScreen.cs:926-945` draws only the window's rows, at y = `FirstY` (120) with
  step 26 — the same loop, so anything that fits is at the old geometry — and puts the sign
  2 px under the last drawn row. `:331-342` moves the cursor over the filtered list
  (before, wrapping used `_introFound.Count`, the unfiltered count).
- The cursor is the server: `SyncFindServerPasswordFocus` (`:744-751`), `JoinIntroFound`
  (`:766-776`), the F8 checkbox key (`Game1.HostLan.cs:54-63`) and the draw (`:893`) all go
  through `_introFindWindow.Server(list)`.

**Why `OptionsMenuModel.Scroll` was not reused:** it is bound to that menu — it reads
`Rows(state)` and the model's own `Row0`, and applies `LayoutRows`' first-row formula and its
112 px scroll top. Giving it a servers list would mean a fake `OptionsState`, a per-frame
row array and a 120 px top: three bends. The part worth reusing is the clamp, and it was
copied rule for rule (as VP1 itself copied it from the challenge list).

## Which server stays selected (brief item 3)

Confirmed: only the row number was kept, so the effect was real (a server arriving with an
earlier name took the row under the cursor, and ENTER then joined it). Identity is
`HostPort` — exactly what `IntroFindServerList.FilterAndSort` de-duplicates by
(`src/Allegiance.ClientCore.Game/IntroFindServerList.cs:43`, the key built at
`Discovery/DiscoveredServer.cs:82`). The cursor follows its server through refreshes,
re-sorts and additions; when its own server vanishes it stays on the row that took its
place (the next server, or the last row when it was the last one), and with nothing chosen
it takes the first row.

## Mouse (brief item 4)

No click selects a row here today: `_introClick` / `_introPointerMoved` are used only by the
main menu, the challenge list, Quick Skirmish, the skirmish arrows and the options pages
(`Game1.Challenges.cs:57-58`, `Game1.SkirmishStart.cs:102,139`, `Game1.SoundOptions.cs:85-89`);
the Find Server case has no hit-test (`Game1.IntroScreen.cs:331-360`). Nothing was added.
(Native did: a selection event enabled its Join button and a double-click joined,
`WinTrek/introscreen.cpp:811,813-814,1026-1030`.)

## A list that fits, and the browser (brief item 5)

A list within the capacities above gives `Scrolls == false`, first row 120, step 26, every
row, no sign — the same numbers the drawer reads, so the same pixels. The browser head does
not compile this screen at all (`Game1*.cs` and `Discovery/**` are excluded from
`src/Allegiance.ClientCore.Game.Browser/Allegiance.ClientCore.Game.Browser.csproj:39-97`);
`IntroFindServerWindow.cs` is excluded beside `IntroFindServerList.cs` (`:77-78`) and the
browser project builds clean.

## Verification

- `dotnet build` of the test project (which builds the Game project, the browser head and the
  browser tests) with `--disable-build-servers -nodeReuse:false -p:UseSharedCompilation=false`:
  0 warnings, 0 errors.
- `tests/Allegiance.ClientCore.MonoGame.Tests/VP3FindServerListTests.cs`, 39 cases: the
  capacity table; ten servers fit and sixty scroll at all four sizes; the selected row always
  inside the window for 0, 1, 10 and 60 servers at each size, with and without the
  requirement line; first and last row with the sign; nothing drawn over the password line,
  checkbox, hint, requirement line or the two lines above them; a fitting list at the old
  geometry (including 60 rows on a 2160-high window); the cursor follows its server when
  others appear above or below, when the order changes and when its own server vanishes;
  wrapping; a stable window between frames. **39 of 39, three times alone.**
- The test I touched, `P970JoinPasswordUiTests` (its reflection set of the old field became a
  fresh `IntroFindServerWindow`): 18 of 18, three times alone. The neighbouring intro tests
  once (P757, P883, P946, VP1 scroll, IntroLayout): 53 of 53. Logs were kept on the build machine.
- `ALLEGIANCE_PLAYER_SETTINGS` pointed at a temporary `player.json` under `.scratch/`.

## Not checked

- Pictures were taken in review with `tools/p970-join-password-proof --servers N --row K`: 800x480 whole, and the bottom left
  800x480 of 960x540, 1280x720 and 1920x1080 (the off-screen driver draws no more than that).
- No real client run: keys, the scan's arrival order and the feel of the window moving are
  tested at the model level and by build, not in the running intro.
- The browser's own server-browser screen (`BR3`) is not this screen and was not touched.
- Sizes between the four tested (e.g. 1024x600) and a window shorter than ~200 px, where one
  row is drawn regardless (the `Max(1, …)` guard).
- The scan never removes a server from `_introFound` today (only adds), so "a server vanishes"
  comes from the max-player filter or the lobby refresh; the model handles it and the tests
  cover it, but I did not see it happen in a live scan.
- The parity row for the intro LAN popup gained one VP3 sentence (native's `ListPane` scroll
  and in-place update); `scripts/parity-scorecard.py` still validates.

## Other finds (one line each)

- `Game1.IntroScreen.cs:331-342` wrapped with `_introFound.Count` (unfiltered) while drawing the
  filtered list — fixed by moving over the filtered rows.
- `DrawIntroFindServer` used to clamp the row number inside the draw call; that state change now
  lives in `IntroFindServerWindow.Follow`.
- Native draws 14 px rows (`ServerItemPainter::GetYSize` returns 14, `WinTrek/introscreen.cpp:747-750`); the
  port keeps its 26 px step so a fitting list stays pixel-identical.

## Review

Three picture tools set the removed `_introFoundIndex` by name and would have stopped there: `tools/p883-join-proof`,
`tools/ma042-terms-proof` and `tools/p970-join-password-proof`. They now set `_introFindWindow`; all three build, only the last was run.
