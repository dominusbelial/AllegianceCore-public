# How to edit a core, step by step

A core is the game's data file: every ship, gun, station, price and research item. The stock one is `PCore001.igc`, in
the artwork folder. This page changes **one value** — the damage of one common gun — and shows you how to keep the
original safe. You need no programming: two commands do all the work.

- `tools/core2txt` turns a core into text files you can read and edit, and turns them back into a core.
- `tools/corecheck` checks a core, and says what changed between two cores. Its own page: `docs/CORE_CHECKER.md`.

The tools are in this repository. Run every command from the repository folder with the .NET 10 SDK (`dotnet`).

What we change: **PW Gat Gun 1**, a common small gun, from damage 3.2 to 4.2.

Two useful facts before you start:

- The gun and the shot it fires are different rows in different tables. `Weapons.csv` holds the gun; its
  `PROJECTILE TYPE ID` column points at a row in `TypesOfProjectiles.csv`, which holds the damage (`POWER`). PW Gat Gun
  1 is gun 33 and fires shot 39.
- A core file is original game data. Keep your copies out of the repository, and never commit one.

## Step 0 — a folder of your own

Make a work folder outside the repository (for example beside your artwork folder) and put the stock core in it:

    WORK=/some/folder/of/yours
    cp <artwork folder>/PCore001.igc "$WORK/PCore001.igc"

Everything below uses `$WORK`. The artwork folder's own `PCore001.igc` is never touched.

## Step 1 — record the checksum

    sha256sum "$WORK/PCore001.igc"

    f73aa7bbce7414140f6691366f8829ea58829727660a8a86c114b29a83a55de8  .../PCore001.igc

Write this line down (or keep the output). At the end it must be the same: that is how you know the original survived.

## Step 2 — get the text out

    dotnet run --project tools/core2txt -- Core2Text "$WORK/PCore001.igc" "$WORK/MyCore"

    wrote text to .../MyCore

`MyCore/` now holds one tab-separated file (`CSV`) per table — `Weapons.csv`, `TypesOfProjectiles.csv`,
`TypesOfShips.csv`, `Developments.csv` and the rest — with the game's own column titles, and a hidden `.coremeta` file.
**Do not delete `.coremeta`**: it remembers the core's version number and the bytes the text does not carry, so an
unedited row comes back exactly as it was.

## Step 3 — find the row

Open `MyCore/TypesOfProjectiles.csv` in a plain text editor (see mistake 2 for why not a spreadsheet). The first line
names the columns. Find the row whose `ID` is 39; its name is in the last column, `COPY OF NAMES`. The stock row looks
like this (one row; the tabs appear as wide gaps):

    ID  POWER  BLAST POWER  BLAST RADIUS  SPEED  LIFE SPAN  DAMAGE TYPE  ABSOLUTE  DIRECTIONAL  WIDTH  ...
    39  3.2    0            0             600    1          2 (Gattling) false     false        0      ...

`POWER` is the damage a hit does.

## Step 4 — change the one value

Change `3.2` to `4.2`, on that row only:

    -39  3.2  0  0  600  1  2 (Gattling)  ...
    +39  4.2  0  0  600  1  2 (Gattling)  ...

Nothing else: same row, same tabs, same number of columns.

## Step 5 — make a new core under a new name

    dotnet run --project tools/core2txt -- Text2Core "$WORK/MyCore" "$WORK/MyCore.igc"

    wrote .../MyCore.igc

`MyCore.igc` is a new file; `PCore001.igc` is still there, untouched. Both are 648118 bytes long.

## Step 6 — check it

    dotnet run --project tools/corecheck -- check "$WORK/MyCore.igc"

    MyCore.igc: no errors, 104 warnings.

104 warnings is what the stock core gives too (the list is shortened here; run `check "$WORK/PCore001.igc"` to see the
same count). What matters is that your core has **no errors**, and no *more* warnings than the core you started from.

## Step 7 — compare with the original

    dotnet run --project tools/corecheck -- compare "$WORK/PCore001.igc" "$WORK/MyCore.igc"

    Shot (1)
      Shot "PW Gat Gun 1" (number 39): POWER: 3.2 -> 4.2

    1 change from PCore001.igc to MyCore.igc.

Exactly one value changed, in exactly the row we edited.

## Step 8 — the bytes, and proof the original is intact

    sha256sum "$WORK/PCore001.igc" "$WORK/MyCore.igc"
    f73aa7bb...a55de8  .../PCore001.igc      <- the same as step 1
    8a72abc9...85c019  .../MyCore.igc        <- the new core

    sha256sum <artwork folder>/PCore001.igc
    f73aa7bb...a55de8  .../PCore001.igc      <- the game's copy is unchanged

    cmp -l "$WORK/PCore001.igc" "$WORK/MyCore.igc" | wc -l
    18

The two files are the same length; 18 bytes differ, all inside the one row we edited. Besides the number itself, those
bytes are leftovers the game never reads (the tail of an old name, and fill bytes), which the tool writes as zeros for a
row it has to rebuild. That is expected: `tools/core2txt/README.md` says an edited row "is built from the tables alone".
Every other row keeps its original bytes. The checker reports it as one change because that is all the game reads.

## Step 9 — play it in a skirmish

The Skirmish screen has no "load a core file" row. Its **Content** line offers only cores that add a race
(`src/Allegiance.Core/Content/ExpansionCore.cs:38-52`), and this one adds none. So give the game a second artwork folder:
links to all the original files, plus your core under the usual name.

    ART=<artwork folder>
    mkdir "$WORK/art"
    find "$ART" -mindepth 1 -maxdepth 1 ! -name PCore001.igc -exec ln -s {} "$WORK/art/" \;
    cp "$WORK/MyCore.igc" "$WORK/art/PCore001.igc"

`$ART` must be a full path. On Windows, copy the whole artwork folder and replace `PCore001.igc` in the copy.

Then start the client the way you always do, with that folder:

    ALLEGIANCE_ARTWORK_PATH="$WORK/art" <your usual start command>

and play a skirmish with **Content: Standard**. The server, the bots and your ship all read this folder.

Tried with a skirmish against nine bots, once with each folder: the gun's damage was 3.2 with the original and 4.2 with the edited core. That was a test
without the game window; the window reads the same setting.

**Only for playing alone.** On somebody else's server your game would show other numbers than the server uses. To play an edited core together, the host starts
the server with `--staticcore MyCore.igc` and the file in the artwork folder, and every player needs the same file. We haven't tried that.

## Step 10 — go back to the original

Start the game without the changed `ALLEGIANCE_ARTWORK_PATH`. Nothing else has to be undone: the original `PCore001.igc` never changed (step 8). You can delete
`$WORK/art`; it holds only links and your own core.

---

## Three mistakes people make

**1. Changing the gun row instead of the shot row.** The damage is not in `Weapons.csv`. If you change a column there
(e.g. `ENERGY PER SHOT` 0 -> 1 for gun 33) and build the core, the checker shows the gun change and the shot is still
3.2:

    Gun (1)
      Gun "PW Gat Gun 1" (number 33): ENERGY PER SHOT: 0 -> 1

    1 change from PCore001.igc to PGatW2.igc.

There is no `Shot` line, so the gun still does 3.2 damage. Follow `PROJECTILE TYPE ID` from the gun to the shot.

**2. Saving the table from a spreadsheet.** A spreadsheet usually saves comma-separated text, or adds quotes. `Text2Core`
now stops before it writes anything, and says what is wrong:

    dotnet run --project tools/core2txt -- Text2Core "$WORK/MyCore" "$WORK/MyCore.igc"

    error: TypesOfProjectiles.csv:2: the line has 1 column. Good: 17 columns with one tab between them
    error: TypesOfProjectiles.csv:3: the line has 1 column. Good: 17 columns with one tab between them
    ...
    error: and 89 more.
    core not written: 99 faults in the tables of .../MyCore.

It shows the first ten faults, then how many more there are, and writes no file. Each line names the file, the line, and
(for a fault in one cell) the column: a table saved with quotes around its cells reads

    error: TypesOfProjectiles.csv:2: column 'ID': '"32"' is not a number the game can read. Good: a whole number, for example 100

Keep the tabs and leave the quotes off: edit in a plain text editor, or use a spreadsheet's "save as tab-separated", then
run the command again. A line may be one column short (a last column left empty ends its line with a tab, which the game
drops), but a line with any other number of columns stops the build.

**3. A decimal comma.** If you type `4,2` instead of `4.2`, the tool no longer takes the number up to the comma. It stops,
and it says what the game would have used:

    error: TypesOfProjectiles.csv:8: column 'POWER': '4,2' is read as 4, because the game stops at the first character it cannot use in a number. Good: a point, not a comma: 4.2, not 4,2
    core not written: 1 fault in the tables of .../MyCore.

Write `4.2` and run it again. This check is `Text2Core`'s own: the game and the server read a table the way they always
did, so a core made before this check still loads.

## Good to know

- **Warnings.** The stock core has 104; most are old items switched off on purpose (`docs/CORE_CHECKER.md`). Compare
  your count with the count for `PCore001.igc`, not with zero.
- **Name length.** A core that the Skirmish screen is to offer must have a name of at most 12 characters before `.igc`;
  the mission message has a 13-byte field for it (`src/Allegiance.Core/Content/ExpansionCore.cs:18-19`).
- **A folder beside a file.** If `MyCore.igc` and a folder `MyCore` sit in the same place, the game uses the `.igc`
  file — and so does `corecheck`. The checker reminds you.
- **Only the tables you edited differ.** Rows you leave alone come back byte for byte, through `.coremeta`.
