# Checking and comparing cores

A core is the file with all the ships, guns, stations, research and prices of a game. If you make or change one, `corecheck`
answers two questions:

- **check**: is anything wrong with my core?
- **compare**: what is different between these two cores?

It only reads. It never changes a core.

## Starting it

You need the .NET 10 SDK and this repository. Run these from the repository folder:

    dotnet run --project tools/corecheck -- check MyCore.igc
    dotnet run --project tools/corecheck -- compare PCore001.igc MyCore.igc

A core can be an `.igc` file, or a folder of tables you can edit in a spreadsheet or text editor. `core2txt` makes such a folder
from an `.igc` file, and turns it back into one:

    dotnet run --project tools/core2txt -- Core2Text PCore001.igc MyCore
    dotnet run --project tools/core2txt -- Text2Core MyCore MyCore.igc

## A worked example

We want a faster Scout. We make the folder `MyCore` as above, open `TypesOfShips.csv`, find the Scout with number 210, and
change SPEED from 160 to 170. By accident we also set its MASS to 0. In `Weapons.csv` we give PW Gat Gun 1 a shot that does
not exist. Then we check:

    corecheck check MyCore

    ERRORS: the game refuses these, or cannot use them

      Something points at a number that does not exist (1)
      - Gun "PW Gat Gun 1" (number 33): PROJECTILE TYPE ID is 9999, but there is no shot with that number.
        Good: the number of a shot, for example 32 for "Tower AC Drone".

      Values the game cannot work with (1)
      - Ship "Scout" (number 210): MASS is 0.
        Good: above 0, for example 25.

    WARNINGS: the core works, but look at these
      ...
    MyCore: 2 errors, 104 warnings.

Each entry says which item it is, what is wrong, and what a good value looks like. The words in capitals are the column titles
in the table. We put back MASS 40 and PROJECTILE TYPE ID 39, and check again:

    MyCore: no errors, 104 warnings.

Did we change anything else by accident? We compare with the core we started from:

    corecheck compare PCore001.igc MyCore

    Ship (1)
      Ship "Scout" (number 210): SPEED: 160 -> 170

    1 change from PCore001.igc to MyCore.

Only the change we wanted. Now `Text2Core` makes the `.igc` file.

## Errors and warnings

- **An error** is something the game refuses, or that it cannot use. Fix all of them.
- **A warning** is something that works but looks odd. You decide.

**The cores that came with the game have warnings too.** PCore001 has 104, almost all of them old items that were switched off
on purpose. So look at the number for the core you started from. If yours has more, the new ones are yours.

| Heading | What it usually means |
|---|---|
| These numbers point at nothing | An upgrade or a ship that was removed. The item works, without the upgrade. |
| Values that load but look wrong | For example a price below 0, or a drone with a job the game does not have. |
| Nobody can ever buy or build these | The item asks for a tech that nothing in the core gives. Core makers do this to switch an item off. If you did not mean to, check TECH REQUIRED. |
| Research that changes nothing | It gives no new tech and no bonus, so the game does not offer it. |
| No ship can carry these | No ship's mounts allow the PART MASK of this part. |
| Text the game reads differently, or does not read | Only for folders: a number too big for the game, a name that is too long, a misspelled ability, a line that belongs to nothing. |
| Model files that are not in the artwork folder | Only with `--art`, see below. |

## Good to know

- **Techs are numbers.** The game knows techs only by number. When a long list of techs changed, `compare` names only the ones that
  were added or removed.
- **Launcher prices.** The game reads PRICE, NAME and some other columns in `Expendables.csv` only from the first launcher in the
  file. This is a fault in the game, not in your core. If you change another launcher, the checker warns that your value does nothing.
- **A folder beside a file.** If `MyCore.igc` and the folder `MyCore` lie in the same place, the game uses the `.igc` file. The
  checker reminds you.
- **Models.** `check MyCore.igc --art <artwork folder>` also looks whether every model file is there.
- **Balance.** The checker does not judge whether a ship is too strong.
- **In scripts.** `check` ends with exit code 0 when there are no errors, 1 when there are, and 2 when the command was typed wrong.
  Warnings do not count. `compare` ends with 0 also when the cores differ, and 1 when one of them cannot be read.
