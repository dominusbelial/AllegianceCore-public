# TC1 — `Text2Core` stops on a damaged table

The core editor's second command (`tools/core2txt Text2Core`) now reads every table before it writes. A table that would
have given a broken core without a word — commas instead of tabs, quotes added by a spreadsheet, `4,2` for `4.2`, a line
with the wrong number of columns — gives one plain message per fault and no output file.

## What changed

- `tools/core2txt/Program.cs:53-71` — `Text2Core` runs `CoreTextCheck.Run` first. With faults it prints `error: …` per
  fault (ten, then `and N more.`), a `core not written: N fault(s) in the tables of …` line, and returns 1. Only a clean
  folder reaches `File.WriteAllBytes`, so there is never a half-written core.
- `src/Allegiance.Core/StaticCoreText/CoreTextCheck.cs` — the check (`Run` :27) and the message shape (`Message` :54,
  `Lines` :70). It reads the folder through the game's own importer, so the cells checked are exactly the cells the game
  reads, in table order then line order. Message:
  `TypesOfProjectiles.csv:8: column 'POWER': '4,2' is read as 4, because the game stops at the first character it cannot
  use in a number. Good: a point, not a comma: 4.2, not 4,2`
  File, line, column title, what is there, and a good value — the column title comes from the native header
  (`TypeCodec.cs:16-80`).
- `CoreTextProblems.cs:26` — a `Strict` flag on the collector. `Text2Core` turns it on; the game and `corecheck` leave
  it off.
- `TextCore.cs:250` (`Leftover`) and the three numeric readers: `I` :259 (a whole-number cell must be nothing but the
  number), `FloatToken` :274 (same for a float cell and for one token of a `1 1 1` cell), `TokenInt` :298 (the number
  before a comment, `"6 (Gattling)"`, must be whole). The strict check uses `NumericPrefixLength`
  (`CoreTable.cs:166`) and the new `FloatPrefixLength` (`CoreTable.cs:139`), which is the length native
  `atoi`/`atof` actually consumes.
- `TextCore.cs:168` — "the line has 1 column" instead of "1 columns" (corecheck shows the same message, so this is the
  one wording change outside `Text2Core`).
- `docs/EDIT_A_CORE.md` mistakes 2 and 3 — the old "it writes a broken core / the core gets 4" text is replaced with the
  real messages, quoted from runs on the stock core.
- `tools/core2txt/README.md` — one paragraph on the check.
- Tests: `tests/Allegiance.Core.Tests/TC1CoreTableCheckTests.cs` (new). `SmallCore`, the small complete text core that
  needs no artwork, moved out of `MA049CoreCheckerTests` into `tests/Allegiance.Core.Tests/SmallTextCore.cs` so both
  suites use it.

## The native rules it follows

- A table is tab-separated, and `std::getline(…, '\t')` drops a trailing empty field
  (`Allegiance/src/Igc/missionigc.cpp:530-545`) — so the last column may be missing from a line.
- Numbers are read with `atoi`/`atof` and stop at the first character they cannot use
  (`missionigc.cpp:616`, `:678`, `:688`; `GetToken().GetInteger()` is `zlib/zstring.cpp:485,592`). That is what turns
  `4,2` into `4` and a comma-separated row into one wide cell.

## What the stock tables really contain, and the rules I did not make

Every static core in the corpus (100 of them) was exported and its tables counted per column: **every row of every
table has exactly the header's number of columns** (e.g. `TypesOfProjectiles.csv` 17, `TypesOfShips.csv` 44,
`Constants.csv` 3). So these rules reject nothing real:

- A row may be the header's width or one short. One short is native's own `std::getline` behaviour for a last column
  left empty (a line ending in a tab), which the game reads as an empty last cell. Anything else is a fault:
  `Weapons.csv:2: the line has 22 columns. Good: 24 columns with one tab between them`.
  An interior cell removed also leaves a line one short, and looks the same as the empty-last-column case, so it cannot
  be told apart; the reader is native-tolerant there and the message would not be honest. Said plainly: a line one
  column short is accepted.
- Empty cells, `6 (Gattling)`, `1 1 1 1`, hex tech masks and names are not numbers read whole, so they are not checked
  as numbers. Only the cells a codec reads as one number are.
- No stock table broke the rule: the corpus run below reports zero faults.

## The game's own read is unchanged

`StaticCoreCache.ImportText` (`src/Allegiance.Core/Model/StaticCoreCache.cs:73-80`) passes no collector and no strict
flag, and `Text2Core`'s build path (`StaticCoreRoundtrip.ImportBody(..., runtime: false)`) sets no row location, so the
old per-cell strictness never applied there — that is exactly why the editor was silent. I kept the runtime reader as
tolerant as it was, because native is, because a table that loads today must keep loading, and because `corecheck`
shows what the game really reads (`tools/corecheck/CoreChecker.cs:56-68`). One finding: the runtime reader already
refuses a *float* cell it cannot read whole (`invalid finite number '4,2'`), but reads a *whole-number* cell up to the
comma (`1,2` → 1), as native `atoi` does. Both behaviours are untouched and a test pins them.

## Verification

All runs in this worktree, `.scratch/` inside it, `ALLEGIANCE_PLAYER_SETTINGS` set to a temporary `player.json`.

- `dotnet build tools/core2txt/core2txt.csproj` and `dotnet build tests/Allegiance.Core.Tests` — 0 warnings, 0 errors.
- `TC1CoreTableCheckTests` 3× alone: **8/8 passed each time** (comma file, quotes, decimal comma, missing column,
  one-short tolerance, ten-then-more, good core builds the same body as before, stock-core text has no fault and
  `Text2Core` returns the original bytes).
- `MA049CoreCheckerTests` 3× alone: **94/94 passed each time** (1 m 22 s, 1 m 18 s, 1 m 18 s).
- `P870Core2TxtTests` (the text-core round trips, including all shipped cores) 3× alone: **29/29 passed each time**
  (26 s each).
- Corpus: all **100 shipped static cores**: `Core2Text` then the new `Text2Core` → **0 faults**, and the written core
  is **byte-identical** to the original (`cmp`).
- By hand, on the stock core: a comma-saved `TypesOfProjectiles.csv` → 99 faults, ten shown then `and 89 more.`, exit 1,
  no file; `POWER` 39 set to `4,2` → exactly 1 fault at line 8, exit 1, no file; a folder without `Constants.csv` →
  1 fault; an empty folder → 22 faults (ten then `and 12 more.`).
- Build and run logs are kept outside the repository: `~/allegiance-evidence/TC1/runs.txt`,
  `~/allegiance-evidence/TC1/corpus-check.log`.

## Not checked

- No whole-solution build, no fast tier, no `tools/build-tools.sh`, no AOT publish, no bot matches: the brief replaces
  the usual gate with the runs above, and Claude runs the full gate.
- No screenshot: this is a command-line message, so there is nothing to look at.
- `corecheck` was not re-run as a suite beyond `MA049CoreCheckerTests`; its own reading path is unchanged.
- Other finds, one line each: `ExpansionBuilder` (`tools/core2txt/ExpansionBuilder.cs`) has its own fault list and does
  not go through `Text2Core`, so it was left alone; `TextRow.B` still turns a non-boolean cell into `false` silently (a
  third class of silent damage, out of this brief's scope).
