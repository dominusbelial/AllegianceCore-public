# Looking at a map

A map is the file with the sectors of a game, the warps between them, the bases and the asteroids. `mapview` draws it, so you
can see a map without starting a game. It only reads the map and never changes it.

## Starting it

You need the .NET 10 SDK and this repository. Run this from the repository folder:

    dotnet run --project tools/mapview -- MyMap.igc

This writes the page `MyMap.html` in the folder you are in, and prints what is in the map. An older page with that name is
replaced. Open the page in any browser. It is one file with everything in it, so you can also send it to someone.

| Option | What it does |
|---|---|
| `--out <page.html>` | Another name or place for the page. |
| `--json` | Prints the counts, links and warnings as JSON instead of text. The page is still written. |
| `--core <core.igc>` | The core your game uses. A map says which type a base has, but not how big it is or whether players can start there: that is in the core. Without this option, `PCore001.igc` beside the map is used. |
| `--teams <number>` | How many teams the map is for, 1 to 6. A map file does not say. Without this option, the highest side that has a base counts. |

## What the page shows

- **The sectors and their links,** laid out as on the sector map in the game. Filled sectors hold bases, and the numbers in them are
  the sides. A dashed arrow is a link that works in one direction only.
- **Each sector from above, to scale:** bases with the number of their side, start positions, warps with the sector they lead to,
  and asteroids by kind. Point at anything to read its name, place and size. "List" under a sector has the same as a table.

**Warps stand somewhere else in every game.** The server moves them when a game starts, as the original does. The page shows
where the file has them, not where you will find them. Only a warp whose name begins with `*` stays. For all others, the
warning "Things are inside each other" is only about the file.

**Sectors without asteroids** are normal. The server puts random ones there when a game starts, so they are not in the
file and not on the page. A sector that has asteroids in the file keeps exactly those.

## Warnings

A warning is something that looks odd. The map may still be what you want.

| Warning | What it means |
|---|---|
| Nobody can reach a sector | No chain of warps leads there from a base where players start. |
| A side has no place to start | It has no base, or none where players can start. |
| Things are inside each other | Two bases or warps are closer than their sizes allow. |
| A side cannot fly to another side | No chain of warps leads there. |
| A warp leads to a number that does not exist | Its partner was removed. |
| More than 10 warps in a sector | The original game has room for 10. This game does not mind. |
| Something is in a sector that does not exist, or two sectors have the same number | The server refuses the map. |
| A base type is not in the core | You may need `--core` with the core that belongs to the map. |
| A position is not a number, or bytes are left over at the end | The file is probably damaged. |

## In scripts

The exit code is 0 when the map was read, also with warnings; 1 when the map cannot be read or the page cannot be written; and 2
when the command was typed wrong. A cut or damaged file gives one sentence:

    cut.igc is not a map the game can read: the file is cut off or damaged.
