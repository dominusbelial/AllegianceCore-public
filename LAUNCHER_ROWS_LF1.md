# LF1: every launcher in a text core counts

2026-12-23. A fix in how the game reads a core made of tables.

## What a player gets

**Someone who edits a core can now change every missile, mine, probe and chaff launcher.** Price, build time, model, icon, name,
description, group and techs in `Expendables.csv` reach the game for each line. Before, that worked only for the first launcher in the
file; for all others the game ignored the edit without a word.

**What you write in a table always counts.** The hidden `.coremeta` file that `core2txt` writes beside the tables can no longer put an
old value or an old order back.

Here "MRM Seeker 1" from the middle of the table has a new name and a price of 321, in the hangar of a real client on a real server:
[Classic](docs/reports/LF1_assets/loadout_classic_1920x1080.jpg), [Modern](docs/reports/LF1_assets/loadout_modern_1920x1080.jpg), and
at 1024x768 [Classic](docs/reports/LF1_assets/loadout_classic_1024x768.jpg), [Modern](docs/reports/LF1_assets/loadout_modern_1024x768.jpg).

Cores in `.igc` form play as before.

## The fault

`LauncherDef` stopped at the first line of another launcher. Native's `break` leaves only the loop over the columns of that line and
goes on with the next line (`Allegiance/src/Igc/missionigc.cpp:746-796` for missiles, `1044-1094` for chaff, `1175-1225` for mines). The
probe block has no `break` at all (`907-953`). Now every line is read, and of several lines for one missile the last one counts.

### Where else I looked

I read every loop in `src/Allegiance.Core/StaticCoreText/` against its native block. **No other place has this mistake.**

| Code | Loop over lines | Native | Result |
|---|---|---|---|
| Missile, mine, probe, chaff | `Expendables.csv` | `746-796`, `1175-1225`, `907-953`, `1044-1094` | **Fixed** (one shared function) |
| Launchers and the five other part tables | each line is one part | `1296-1681` | Same as native |
| Ships | `ShipsSFX.csv` | `1716-1744` | Same: reads all lines |
| Ships | `Hardpoints.csv` | `1792-1824` | Reads all lines, but stops when the ship has MAX WEAPONS mounts. Native goes on and writes extra mounts. On purpose; `corecheck` names the extra line. |
| Stations | `StationsSFX.csv` | `2064-2075` | Same: reads all lines |
| Research, factions | `GlobalAttributes.csv` | `1922-1940`, `2261-2279` | Reads all lines. Also compares the name, a known and documented difference. |
| Treasure sets | entries in one cell | `2204-2224` | Same stop rule. With NUMTREASURES 0 native reads no entry and we read one; `corecheck` reports such a line as an error. |
| Constants, shots, drones | each line is one item or value | `604-641`, `665-723`, `1986-` | Same as native |
| `CoreTable.cs` (tech and part names, lists, CSV lines) | all | `115-545` | No early stop, except where native has one |

## What `.coremeta` did, and does now

It holds three things: the version number, the order of the items, and the bytes of each item that no column was read into. Loading put
those bytes back whenever the reader had left them untouched. That hid the fault: `core2txt` itself had not read the launcher columns, so
it stored the old values as "bytes without a column" and put them back.

| It could override | Now |
|---|---|
| All columns of every launcher but the first | Read from the table |
| `RADIUS` of a mine, the only other column in it | Read from the table |
| The last letter of a name that fills its field | Only for an unedited line |
| The order of the lines. `corecheck` advises moving a line up when an upgrade comes too late, and the move did nothing. | The table decides |

**The rule:** an item gets its old bytes back only while all its table lines are exactly as `core2txt` wrote them. `.coremeta` now has a
fingerprint per item to see that. The fingerprint is of the raw text, so if a reader misses a column again, the value will be visibly
gone instead of silently old.

## Choices made

- **Per item, not per table.** The brief says to keep the old bytes "for unedited tables only". I keep them for unedited *lines*. The
  Crystal core is built by adding lines to stock tables, and its builder refuses the result unless every stock item keeps every byte.
  An edited line gets nothing back either way.
- **Folders made before today** have no fingerprints. They load with the same values and order, but `Text2Core` no longer gives the
  exact original file from them. Running `Core2Text` again fixes that.
- **The mine `RADIUS` column is read**, though native skips it (`missionigc.cpp:1256-1258`). Nothing uses that value: a mine takes
  MINE RADIUS (`mineigc.cpp:103-106`). Without this, `corecheck compare` would show a false change for every edited mine.
- **The checker** no longer warns that launcher columns are ignored, and the paragraph in the guide is gone. If two launchers share one
  missile, it now says that the later line counts. No shipped core has that.
- **New lines** go in front of the known line below them; new lines at the end of a table still come after all known items.

## Proof

| Question | Result |
|---|---|
| Edit price, build time, model, icon, name, description, group and both tech columns of the first, a middle and the last missile, mine, probe and chaff launcher, with and without `.coremeta` | All 24 cases load the new values, and every other launcher keeps its own. On the old code 23 of the 24 fail; the one that passes is the first launcher in the file with `.coremeta`. |
| Edit one line in each of 20 tables (`Constants` and `Hardpoints` are not in this test) | The edited item is exactly what the tables alone give. All other items keep every byte. |
| All 100 shipped cores, `.igc` to text to `.igc` | Every byte the same |
| `corecheck compare` of each core with its text form, `corecheck check` on both | No difference, no errors |
| Real server and client on an edited text core | The hangar offers the last missile launcher of the table with the new name and price, with and without `.coremeta` |
| P928 Live goldens | Pass three times |

With the real command-line tools, one edited launcher in PCore001 gives exactly this, and still "no errors, 104 warnings":

    Missile "MRM Seeker 1" (number 35): PRICE: 0 -> 321
    Missile "MRM Seeker 1" (number 35): NAME: MRM Seeker 1 -> My Seeker

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | All 252 tool projects build without a warning or error. After that I changed one private function in `StaticCoreRoundtrip.cs` (see below) and rebuilt only the solution. |
| New and changed tests, three times alone | 144 of 144 (tables and checker), 5 of 5 (hangar, Crystal fighter) each time |
| Older text-core and expansion tests | 81 of 81 |
| One Fast suite | **FAIL**: 19,523 tests, 7 failed, 9 not executed; 56 over the time limit, on a machine with a load average above 100. One quarantined test (`SideEliminationLiveTests.Eliminating_side2...`) also flaked; the suite does not count it as a failure |
| Glossary links, port additions, parity tables | OK |
| `scripts/publish-guard.sh` | Not run: it checks commits, and nothing is committed |

**The seven failures.** Five pass three times alone. The other two are the known picture mismatch in `P1091HudOverlapTests`, with the
same hashes as before. Six of the seven were in `docs/TEST_FLAKES.md` already; I added the timeout in `P1100RenderSnapshotTests`. None of
them is about cores.

**A mistake of mine that the older tests caught:** the first fingerprint mixed up a research and a faction with the same number, and the
Crystal core no longer built. Fixed, with its own test. The Fast suite and the three runs are from after that fix.

## What still needs a person

1. **Tell people who already have a folder of tables** to check their launchers. Edits that did nothing until now start to count, so an
   old forgotten price or name can suddenly appear.
2. **Decide on per item or per table** for the old bytes (see "Choices made"). Per table would need another way to build the Crystal core.
3. **Before a push:** `LF1_BRIEF.md` lies in the tree and must not be committed; the publish guard refuses briefs.
