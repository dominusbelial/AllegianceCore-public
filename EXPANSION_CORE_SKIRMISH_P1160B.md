# P1160b: start the crystal race from Skirmish, with bots

**Do hive bots buy the crystal fighter and fire the Lance? Yes.** They buy it from the first purchase, always with two
Lances, and they hit with them.

| Match (four minutes) | Crystal fighters bought | Lance hits by crystal fighters | Lance hits by hive scouts |
| --- | --- | --- | --- |
| 5v5, finished core (`PCrys001.igc`) | 2 | 34 | 8 |
| 15v15, finished core | 8 | 163 | 25 |
| 5v5, prototype core (`PCoreX.igc`) | 1 | 14 | 26 |

It was not so before this task. Two things had to change, for expansion cores only:

- **The gun.** By damage score a stock Mini-Gun (31.7) beats the finished Lance (26.5). Bots took one Lance and one
  Mini-Gun, and with loadout variety on, only about one ship in three carried a Lance.
- **The seat.** In a 5v5 the two fighter seats go to a mine layer and a boarder, and both fly scouts. My first 4v4 test
  matches had no crystal fighter at all.

The ten stock races choose exactly as before. A hash over every loadout choice of each race was recorded from the code
before this task, and it is the same now, both on the stock core and on an expansion core.

## What a player gets

- With an expansion core in the artwork folder, the Skirmish screen starts with a new line, **Content: Standard**.
  Left or right changes it to **Content: Crystal Parasite (PCrys001)**.
- Choosing it puts you on the new race. Both race lines then offer the ten stock races and the new one.
- The match, the bots and your hangar all use that core. You can buy the Crystal Fighter and fly it against bots.
- The choice is remembered. If the core is removed later, the screen goes back to Standard and a stock race.
- If a model file is missing, the match does not start, and the screen names the missing files.
- Without an expansion core nothing changes: no new line, same rows, same saved settings.

Captures, from the real game window, are in `docs/reports/P1160B_assets/`: the menu with and without an expansion, the
hangar, and flight in Classic and Modern at 1920x1080 and 1024x768. The menu also fits at 800x480.
**The ship still has its placeholder shape**, a stock fighter; the real model belongs to another task.

## Choices made

- **An expansion is recognised by its content, not its name.** It must keep every object of the stock core and add at
  least one race. None of the other cores in the artwork folder passes. The file name can have at most 12
  characters, because the mission message has a 13-byte field for it (`Allegiance/src/_Utility/Utility.h:62-63`).
  Races numbered 300 and up are not offered, as in native (`Allegiance/src/WinTrek/teamscreen.cpp:897-916`).
- **A race that has its own fighter or guns uses them.** The rule is general; no crystal id is in the code. Bombers,
  support ships and turrets choose as before. Interceptor bots still fly a stock interceptor with Mini-Guns.
- **The hive's mine-layer seat flies the crystal fighter.** The cost is that hive bots do not lay defensive mines.
- **LAN and internet hosting refuse an expansion core**, with a message. Joining players have no way to get it yet.
- **One core at a time.** The game tells its bots which core to use through `ALLEGIANCE_BOT_STATIC_CORE`, which is private
  to the match and never set for a stock one. Stock, expansion and stock again works in one process.

The plan was right about `Catalog.RepresentativeCore`. Three more places in the bot driver also kept the first core they
saw (the upgrade check, the default fight pair and the docking-bay table); they now follow the run's core.

## Seams this relies on

- **P1157 / P1158**: the finished core. Nothing depends on its ids or name. **Expect one merge conflict** in
  `src/Allegiance.ClientCore.Game/Game1.Orders.cs`: both tasks teach the client the mission's new hulls. P1158 rebuilds
  the whole table, mine only adds what is missing. Keep P1158's version and drop `AddMissionHulls` and
  `RadarIconNameCache.AddShip`.
- **P1181a**: the model files. Each new model needs a `.mdl` and a `.cvh` in the artwork folder.
- **P1164**: the look of the Lance beam. **MA-042 / P1191**: what hosting needs before it can allow an expansion.

## Tests and gate

| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 233 tool projects built |
| New fast tests, alone | 15 cases, passed 3 of 3 runs |
| New live test (stock, expansion, stock in one process), alone | passed 3 of 3, with the bots in the game's process and in their own |
| One fast suite | 18,816 cases: 7 failed and 7 had no result, **all known before this task** |
| Glossary links | pass |

- **The suite does not pass, and did not before.** The two HUD picture tests fail the same way as in the last report. Five
  others passed 3 of 3 alone. The host crash in `P1104c` hides the other six missing cases; they pass 3 of 3 alone.
  That crash now repeats every time, also on the base commit according to the previous task's entry, so it deserves its
  own fix. Details are in `docs/TEST_FLAKES.md`.
- **The tests make their own small expansion core** in a temporary folder from the installed stock core, so nothing
  original is in the repository. Its gun is weak on purpose, to prove that damage score is not what picks it.
- The four-minute matches and the captures used the real `PCrys001.igc` and `PCoreX.igc` in a temporary folder, with a
  small script that is not in the repository. A stock model stood in for the crystal fighter's.
- `global.json` asks for SDK 10.0.405 but the shared install has 10.0.404. I used a private copy of 10.0.405.

## What still needs a person

- **Play it.** Bot matches show that the fighter is bought and hits; they do not show whether it is fun or fair.
- **Confirm the mine-layer choice**, and whether hive interceptors should fly the crystal fighter too.
- **Look at the captures before a push.** They show original game artwork, like earlier reports' captures.
- **Run `docker compose config`.** Docker is not installed here; the change to `docker-compose.yml` is one comment.
