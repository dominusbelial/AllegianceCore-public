# MA-052: look at a map without starting a game

2026-12-23. A command-line tool. The game itself behaves as before.

## What someone who makes or picks maps gets

    dotnet run --project tools/mapview -- MyMap.igc

This writes `MyMap.html`, one file that opens in any browser and that you can send to someone. No web server, no download. The
guide is [docs/MAP_VIEWER.md](docs/MAP_VIEWER.md).

**The whole map:** every sector with its name, the warp links between them, and where each side starts.

![Sector graph](docs/reports/MA052_assets/spider-graph-1920x1080.png)

**Every sector from above, to scale:** bases, start positions, warps and where they lead, and asteroids by kind. Point at
anything to read its name, place and size.

![Sectors](docs/reports/MA052_assets/spider-sectors-dark-1920x1080.png)

**The counts,** as [text](docs/reports/MA052_assets/m2xspiderw.txt), or with `--json` as
[JSON](docs/reports/MA052_assets/m2xspiderw.json).

**What looks wrong.** This is a small map I made with three mistakes in it ([text](docs/reports/MA052_assets/example-warnings.txt)):

![Warnings](docs/reports/MA052_assets/example-warnings-1920x1080.png)

It also names a side without a place to start, sides that cannot fly to each other, warps that lead nowhere, and files the server
would refuse. A cut or broken file gives one sentence:

    cut.igc is not a map the game can read: the file is cut off or damaged.

## Shipped maps

There are 111 different maps. For each one, a test starts a server with the map and compares: sectors, warps, bases, start
bases and asteroids per sector, and where every warp leads. All are equal, with one difference that is meant to be there:

**The server adds asteroids.** A sector without asteroids in the file gets random ones when a game starts, as in the original
(`Allegiance/src/Igc/missionigc.cpp:4048-4051`, `common.cpp:3020`). Most sectors of the shipped maps are like that. The viewer shows
what is in the file and says how many sectors the server will fill.

**Three maps get a warning:** `m2xibawe`, `map25` and `map25_v2` each have two sectors with 12 warps. The original has room for 10
(`missionigc.cpp:3927-3929`); there is an `assert`, and without it the original writes past the end of an array. This game does not mind.

## A difference from the original game (not changed)

**The original moves the warps of a map file at the start of every game.** Only warps whose name begins with `*` stay
(`missionigc.cpp:3913-3971`, `warpIGC.cpp:59-79`). Our server leaves all warps where the file has them. I found no entry for this in
`docs/parity`. So the page is right for our game, but in the original the warps would be somewhere else each time.

## Choices made

- **No second parser.** The file is read by `IgcReader` and `MissionMap`, the same calls the server makes.
- **A page, not a picture file.** It can hold names and sizes to point at, and a table for each sector. It has no script in it.
- **Base sizes come from a core.** A map only says which type a base has. The viewer takes `PCore001.igc` beside the map, or the one
  given with `--core`. Without a core it still draws the map, says that sizes are unknown, and counts every base as a start base.
- **A start base** is one where players can come back after dying, because the original starts players there
  (`FedSrv/fsmission.cpp:2052`).
- **A map does not say how many teams it is for.** The highest side with a base decides, or `--teams`.
- **Bases are black with the number of their side,** not in team colours, so that colour is not needed to read the page.
- **Very small things get a thin ring,** because a warp to scale is only a few pixels wide.
- **The page name must end in `.html`,** so a typing mistake cannot overwrite a map.
- **Asteroids are not checked for overlap.** The brief asks for bases and warps.

## Pictures

`m2xspiderw` comes from the public FreeAllegiance Artwork repository (MIT licence, [copy](docs/reports/MA052_assets/ARTWORK-LICENSE.txt)).
Earlier reports show the same map, for example `HUD20_HUD_ART_GAPS.md`. No map file was copied into the tree. I looked at each capture, made
in a real browser engine without a window (Chromium headless) at 1920x1080 and
[800x480](docs/reports/MA052_assets/spider-800x480.png). The browser was a temporary download outside the repository.

## Gate

| Check | Result |
|---|---|
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | All 256 tool projects build without a warning or error, but not in one go. The script was terminated from outside after 231; I built the other 25 with the same command, three at a time. |
| New tests, three times alone | 133 of 133 each time |
| One Fast suite | **FAIL**: 19,811 tests, 5 failed, 9 not executed, 1,188.6 s, load average up to 83 |
| Glossary links, port additions | OK |
| `scripts/publish-guard.sh` | Not run: it checks commits, and nothing is committed. A search of the new files for home paths and emails found nothing. |

**The five failures do not come from this task.** All five were in `docs/TEST_FLAKES.md` already. Three pass three times alone. The other
two are the known picture mismatch in `P1091HudOverlapTests`, with the same hashes as before. I added this run to the ledger.

**48 tests went over the Fast time limit** (18.2 s in this run). One was mine: the test with damaged files took 27 s under that load. I cut it
from 1,500 damaged files to 300 after the suite. The three runs alone are with the shorter test; I did not run the suite again.

## What still needs a person

1. **Decide about the moving warps.** If our game should match the original here, that is its own task.
2. **Let someone who makes maps try it** on their own map and read the guide.
3. **Approve the row in `docs/PORT_ADDITIONS.md`** and look at the four pictures before a push.
4. **Do not commit `MA052_BRIEF.md`:** the publish guard refuses a push that adds a brief.
