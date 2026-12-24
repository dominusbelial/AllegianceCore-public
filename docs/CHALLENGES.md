# Weekly challenges

A challenge is a local match against bots with a fixed start and a goal. Three ship with the game. Every Monday at 00:00 UTC
the next one becomes the weekly challenge; you can always play the other two as well. Results stay on your computer: there is
no online list and there are no prizes.

Choose **Weekly challenge** on the main menu (desktop only). **Start** begins the match. The line at the top shows the goal and
the time. When the goal is decided, the result screen opens with your time, kills and losses, and **Try again**. If you end
the match yourself, nothing is recorded.

## Your own challenge

Put a `.json` file into the folder `challenges` beside your `player.json`:

- Windows: `%AppData%\AllegianceCore\challenges`
- Linux: `~/.config/AllegianceCore/challenges`

Make the folder yourself if it is not there. The file appears under **All challenges**. A file with a mistake is listed as
"Cannot be played"; open it to read what is wrong and what would be good. The game reads at most 32 files of at most 16 KB,
and does not open links or sub-folders.

A complete example, the shipped `short-fuse.json`:

```json
{
  "version": 1,
  "name": "Short Fuse",
  "story": "They build new bases faster than they can guard them, so burn one down before they are too strong.",
  "map": { "type": "PinWheel", "seed": 3702 },
  "you": { "race": "Gigacorp", "pilots": 7 },
  "enemy": { "race": "Rixian", "pilots": 5 },
  "botSkill": "Normal",
  "startMoney": 2,
  "options": { "speed": "Showcase", "botsStrikeEarly": true },
  "goal": { "type": "destroy-station", "station": "any", "yourKills": 1 },
  "timeLimitMinutes": 20
}
```

| Field | Needed | Values |
| --- | --- | --- |
| `version` | yes | 1 to 9999. Raise it when you change the challenge |
| `name` | yes | up to 40 characters |
| `story` | yes | one sentence, up to 200 characters |
| `map.type`, `map.seed` | yes | a generated map (`Brawl`, `PinWheel`, ...; a wrong name lists all of them) and a whole number |
| `map.size`, `map.homeRocks`, `map.homeHe3Rocks`, `map.homeSpecialRocks`, `map.neutralRocks`, `map.neutralHe3Rocks`, `map.neutralSpecialRocks`, `map.he3Density` | no | as for a hosted game; size 0 or 1, rocks 0 to 40, He3 and special rocks 0 to 9, density 0 to 9 |
| `you`, `enemy` | yes | `race` by name and `pilots` up to 30. Your side counts you and needs at least 2 |
| `botSkill` | no | `Easy`, `Normal` or `Hard`; usually `Normal` |
| `startMoney` | no | 0 to 9 times the usual starting money; usually 1 |
| `options` | no | `speed` (`Normal`, `Fast`, `Showcase`), `tech` (`research`, `unlocked`), `botsStrikeEarly`, `botGunners`, `friendlyFire`, `lives`, `killsToWin` |
| `goal` | yes | see below |
| `timeLimitMinutes` | no | 1 to 180; not with `hold-base`, which has its own time |

A file holds no code, no path and no download. A field the game does not know is a mistake, not something to skip.

## Goals

The list is in one place in the code: `src/Allegiance.SinglePlayer/Challenges/ChallengeGoals.cs`.

| `type` | Reached when | Fields |
| --- | --- | --- |
| `win` | your side wins the match | |
| `hold-base` | your starting base still stands, and is still yours, after the time, or your side wins before that | `minutes` |
| `destroy-station` | the enemy loses its starting base (`home`) or any base (`any`), destroyed or captured | `station` |
| `kills` | your side destroys this many ships | `count` |
| `money` | you have this many credits in your own account | `count` |

Every goal can also ask for `yourKills` (at least this many yourself) and `yourLosses` (at most this many). A goal only
judges. It changes no rule of the match.

About `money`: in a match with an AI commander your pay goes to the commander, as in the original game, until you change that
in the team pane.

About `kills`: with `options.killsToWin` the match itself ends at that number.

## What is the same for everybody

The same file gives the same map, races, money, research orders of both commanders, bot settings and random numbers on every
computer. The game sums the start up in a **start code** such as `7280-972A-E6D6-EE67`, shown on the result screen. Two
computers with the same code had the same start. This needs the same game version and the same artwork and core files.

**After the start nothing is promised.** The bots answer to you and to the clock of your computer. Two tries on the same
computer already differ.

## The tool

From the repository folder, with the .NET 10 SDK:

    dotnet run --project tools/challenge -- check my.json              every mistake in a file or folder
    dotnet run --project tools/challenge -- start my.json              its start code; --full prints the whole start
    dotnet run --project tools/challenge -- run my.json --out result   plays it without a window, bots in every seat
    dotnet run --project tools/challenge -- judge my.json result/samples.jsonl    judges that match again after you changed the goal

`start` without a file prints the codes of the three shipped challenges. `run` takes as long as the match. It then says for
every pilot of your side whether they would have reached the goal, and whether a player who does nothing would.
