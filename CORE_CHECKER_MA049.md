# MA-049 and MA-050: check a core, compare two cores

2026-12-23. A command-line tool. The game itself behaves as before.

## What a player gets

Someone who makes or edits a core can now ask two questions. The guide is [docs/CORE_CHECKER.md](docs/CORE_CHECKER.md).

**"Is anything wrong with my core?"** `corecheck check MyCore` lists every problem at once. Each entry names the item, what is
wrong and what a good value looks like:

    Something points at a number that does not exist (1)
    - Gun "PW Gat Gun 1" (number 33): PROJECTILE TYPE ID is 9999, but there is no shot with that number.
      Good: the number of a shot, for example 32 for "Tower AC Drone".

Errors come first, warnings after them. The exit code is 1 when there are errors, otherwise 0.

**"What did I change?"** `corecheck compare PCore001.igc MyCore` lists the changes by kind and item:

    Ship (1)
      Ship "Scout" (number 210): SPEED: 160 -> 170

Both work on `.igc` files and on folders of tables made by `core2txt`. Neither changes a core.

Real output: [check](docs/reports/MA049_assets/example-check.txt), [compare](docs/reports/MA049_assets/example-compare.txt).

## A fault found in the game (not fixed)

*Fixed later the same day: `LAUNCHER_ROWS_LF1.md`. The checker no longer warns about it.*

**In a text core, the game reads the price, build time, name, description, group and tech of only the first launcher in
`Expendables.csv`.** For every other missile, mine, probe and chaff launcher, an edit silently does nothing. Without the
`.coremeta` file those launchers have no name, cost nothing and need no tech.

- **Cause:** `LauncherDef` in `src/Allegiance.Core/StaticCoreText/codecs/ExpendableCodecs.cs` leaves the row loop at the first line
  of another launcher. The native `break` (`missionigc.cpp:759`) leaves only the loop over the columns.
- **Why no test saw it:** `core2txt` writes a `.coremeta` file that puts the old values back.
- **Now:** the brief says not to change what the game does, so the checker warns about each such edit.

## Shipped cores

All 100 shipped static core files: **no errors**, as `.igc` and as text. Both forms give the same warnings, and comparing the two
forms shows no difference. All of them have warnings, from 11 to 514. The
[full list](docs/reports/MA049_assets/shipped-core-warnings.txt) is saved. What they are:

| Warning | Items | Cores | Why it is there |
|---|---|---|---|
| Nobody can ever buy or build these | 4,547 | 100 | Mostly items that look switched off on purpose: they ask for a tech that nothing gives (often 392, 394, 27, 0 or 191, the last for "Super Cheat"). `racecore` and `Race101` have most. |
| Values that load but look wrong | 210 | 92 | Mostly old drones with pilot type 1, which the game has no job for. Also a few missiles whose lock time or angle is 0, and a gunner mount marked as fixed. |
| Numbers that point at nothing | 141 | 66 | Mostly the drone ".Reserved", whose ship 231 is gone, and ships or launchers whose upgrade is missing or comes later in the file. |
| No ship can carry these | 97 | 38 | Parts whose PART MASK no ship allows. |
| Research that changes nothing | 3 | 2 | It gives no tech and no bonus. |

With `--art`, one more: `ac_12_v1` names a model `wc_gcsf` that is not in the artwork folder.

## Choices made

- **No second parser.** Names and columns come from the code that already writes the text tables. For a text core, the checker writes
  the loaded core back and compares it with the user's cells, which finds everything the game cut off or ignored.
- **The text reader can now collect problems** (`CoreTextProblems.cs`) instead of stopping at the first. The game does not ask for
  that and still stops there; a test holds this.
- **Each error rule names its native line** in `tools/corecheck/CoreChecker.cs`. Many of those lines are `assert`s. A release build of
  the original game leaves them out, and then crashes on the next line or carries on with a broken item. I count both as errors.
  A few text-format errors are refusals by this game's own reader.
- **Only a warning:** a missing upgrade of a part or ship, because native only loses the upgrade. A missing upgrade of a station is an
  error, because native uses it without looking.
- **A drone without a ship** is an error only when some faction can get that drone. Native looks for the ship when the drone is
  built (`shipIGC.cpp:143-144`), and shipped cores have such drones that nobody can get.
- **"Nobody can get this"** follows native `CreateBuckets` (`sideigc.cpp:113-255`), which assumes that a team can capture every kind of
  station.
- **Long tech lists** in `compare` name only the techs that came or went.

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | All 245 tool projects build without a warning or error. The script was stopped by a time limit after 202; I built the rest one by one with the same command. |
| New tests, three times alone | 93 of 93 each time (61 for rules and compare, 32 for the shipped cores) |
| Neighbouring text-core tests | 81 passed |
| One Fast suite | **FAIL**: 19,288 tests, 7 failed, 9 not executed, 1,186.8 s, load average above 30 |
| Glossary links, port additions | OK |
| `scripts/publish-guard.sh` | Not run: it checks commits, and nothing is committed. A search of the changed files for home paths, addresses and emails found nothing. |

**The seven failures do not come from this task.** Five passed three times alone. The other two are the known picture mismatch in
`P1091HudOverlapTests`, with the same hashes as before. Six of the seven were in `docs/TEST_FLAKES.md` already; I added the
`P1065BotIdentityTests` timeout.

**33 tests went over the Fast time limit** (16.6 s in this run). One was mine: a part of the shipped-core test took 27 s. After the suite
I split that test from 16 parts into 32; alone, the slowest part now takes 3 s. That is the only code changed after the suite, and
I did not run the suite again.

## What still needs a person

1. **Decide on the launcher fault.** I recommend fixing it as its own task: it makes editing most launchers impossible. When it is fixed,
   remove the checker's warning about it (`TextEcho.cs`) and the paragraph in the guide.
2. **Let someone who makes cores read the guide** and try it on their own core.
3. **Approve the row in `docs/PORT_ADDITIONS.md`.**
4. **Before a push:** the WIP commit on this branch contains `MA049_BRIEF.md`, and the publish guard refuses a push that adds a brief.
