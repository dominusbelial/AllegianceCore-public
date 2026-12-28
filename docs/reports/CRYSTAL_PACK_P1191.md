# P1191: a small crystal pack that installs and uninstalls cleanly

**Does it work? Yes.** One folder adds the new race. With it you can play Skirmish, join a server that uses it, fly the
ship and replay the match. Without it a server tells you what to install. Delete the folder and the game is stock again.

## What a player gets

**Install**

1. Close the game.
2. Copy the folder `crystal` into the folder `packs` beside `player.json` (Linux: `~/.config/AllegianceCore/packs/`).
3. Start the game. **Single Player > Skirmish** has a line **Content**.

**Uninstall**

1. Close the game.
2. Delete `packs/crystal`.
3. Start the game.

There is no setting to find. `README-PLAYERS.txt` has these steps with the Windows and macOS folders.

| Your pack | What you see when you join a server that uses it |
| --- | --- |
| Correct | You join |
| Absent | Install the PCrys001 pack to join: this server uses it and you do not have it. README-PLAYERS.txt says how. |
| Partial or damaged | The same, and: Your crystal pack was not loaded: it is not complete: cryfig01.cvh is missing. |
| Another version | Install this server's copy of the PCrys001 pack to join: yours is different. README-PLAYERS.txt says how. |

The game list says the same before you join. The core and its models are one item there, not two. The Skirmish screen also
says why a pack was refused.

## Who opens the core

| Opener | Checked with the pack | Result |
| --- | --- | --- |
| Skirmish | Test, and the real window | Offers the race |
| Server | Test | Core and collision files come from the pack. A stock server never looks at it |
| Joining a server | Test: correct, absent, partial, other version | As in the table above |
| Hangar and flight | Real window, by eye | Ship, guns and shots drawn, no stand-in shapes |
| Bots in the game's process | Whole matches | **Was broken, fixed** (below) |
| Bots in their own process | Whole matches | **Was broken, fixed** (below) |
| Replay player | Recorded a match and checked its core with and without the pack | Accepted; without it: "not installed" |
| `docker/` | Read only. Docker is not installed here | **Not run** |

**The bug the matches found.** The task names `Catalog` as the bots' opener. There are two more: the research commander
(`tools/allegiance-mcp/BotManager.Research.cs:147`) and the pods' docking shape (`BotManager.cs:3941`). Both looked only in the
artwork folder. With a pack, the new race's commander never took its seat, so that side did no research. The match test now
checks that the commander joins.

**Same collision shape, by hash.** The test compares the SHA-256 of the `.cvh` the client reads with the file in the pack, and
the shape the server holds with the client's. The server's hash list is the same whether the race came from a pack or lies loose.

## Choices

- **A fixed folder beside `player.json`.** Installed games can be read-only. `ALLEGIANCE_CRYSTAL_PACK_PATH` names another folder;
  servers and Docker use it.
- **Stock files always win.** The pack lies under the artwork. A pack that brings a stock name, in any case or with another ending, is
  refused whole. Native does the opposite: its `Mods` folders come before the artwork (`Allegiance/src/WinTrek/WinTrek.cpp:2755-2784`).
- **All or nothing.** Every file is checked against `pack.json` (size and SHA-256) before any is used, and again when it is read.
- **The list is outside data.** Plain file names only, no folders, no links; at most 512 files, 64 MB each, 512 MB together. Nothing in
  a pack is run. Model files that describe endless or very deep trees are now refused; before, one could end the game. This
  limit applies to every model file.
- **A pack counts from the next start.** It is looked at once per run.
- **Nothing new on the wire.** Loose installs, packs and earlier MA-042 builds work together. The loose way (P1160B) still works. If the
  same files are also loose, the pack steps back.
- **A core that adds a shot must bring its picture.** Otherwise the shot is a coloured box.

`tools/build-crystal-pack.sh <core> <models folder>` makes the folder and its list. `docs/CRYSTAL_PACK.md` describes the format.

## Seams this relies on

MA-042 (handshake and hashes), MA-019 (source layering), P1157/P1158 (core and flight proof), P1160B (Skirmish "Content" row and
bots). The remodel look lies over the pack as it does over the artwork.

## Captures

`docs/reports/P1191_assets/`: refusals, the game list and Skirmish, Classic and Modern, 1920x1080 and 800x480. None shows prototype
art. I looked at the hangar and flight pictures too, and kept them out of the repository.
At 800x480 the details panel runs into the footer. It did before this task as well.

## Gate

| Step | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 256 projects built |
| `P1191PackTests`, 38 cases with whole matches | 38 of 38, three times |
| P1191 pack builder and MA-042 tests in Core (81) and browser client (2) | all passed, three times |
| P1160B and MA-042 client tests (26), loose install with whole matches | all passed, once |
| P928 goldens (10), because Core and Server changed | all passed, three times |
| One Fast suite | 19,870 cases, 4 failed, 9 skipped (below) |
| Server options check (`tools/rs-oracle/config/check.py`) | clean, but run before the bot fix. Two later tries timed out waiting for another session's tests. No option was added |
| Glossary and port additions checks | clean |

The four Fast failures were all in `docs/TEST_FLAKES.md` before:

- `P1091HudOverlapTests.Painted_mount_rows…` 1920/default, Classic and Modern. They also fail 3 of 3 alone, with the picture hashes the
  ledger gives for this machine. I did not run them on the base without my changes.
- `P975ReceiveContainmentTests.MalformedLogonAck…` and `LiveCombatWireTests.Real_Bot_class_observes…`. Both pass 3 of 3 alone.

43 cases went over the time limit. The machine was very busy with other work (load 67 to 96 on 16 cores). All passed once more in a
run of their own, many still above 10 s, so this run says nothing about speed.

Early on I ran some of my own tests side by side, which the task does not allow. Every result in this table comes from one job at a time, except the options check.

## What still needs a person

- **Docker.** Run `docker compose config` and start one server with the pack. I only checked that both files are valid YAML.
- **Windows and macOS.** Only Linux was run.
- **The real pack.** I built one outside the repository from the finished core and one prototype hull. The shot's picture was a stock
  picture under another name, as a stand-in. Choose the final art, then run the script.
- **LAN and internet hosting** of the new race from the Skirmish screen is still refused, as P1160B left it. A dedicated server works.
- **Browser, Android and the Rust server** do not read packs.
