# MA-037: weekly challenge

The main menu has a new row, **Weekly challenge**: one local match against bots that starts the same for everybody, with a
goal. Three challenges ship. Whether they are fun still needs a person.

## What a player sees

- **The page.** Name, one sentence of story, who plays whom, the goal, your best result, and **Start**. A new challenge
  comes up every Monday at 00:00 UTC. **All challenges** lists all three, and your own files.
- **The match.** An ordinary skirmish with one line at the top: the goal, how far you are, and the time.
- **The result.** Reached or not and why, time, kills, losses, whether it is your best so far, a start code, and
  **Try again**. A match you end yourself is not recorded.

| Challenge | Sides | Goal |
| --- | --- | --- |
| Hold the Line | 5 Iron Coalition against 7 Bios | Keep your starting base for 15 minutes and destroy 5 ships yourself |
| Short Fuse | 7 Gigacorp against 5 Rixian, double starting money | Destroy or capture any enemy base within 20 minutes and destroy 1 ship yourself |
| Outnumbered | 5 Gigacorp against 6 Phoenix, first side to 20 kills wins | Win within 20 minutes and destroy 5 ships yourself |

It works with mouse and keyboard, in Classic and Modern. Gamepad support is written and tested in code, but **no real
gamepad was tried**. Challenges are on the desktop only, not in the browser or on Quest.

| | |
| --- | --- |
| ![Main menu](docs/reports/MA037_assets/menu_classic_1920x1080.jpg) | ![Challenge page, Modern](docs/reports/MA037_assets/page_modern_1920x1080.jpg) |
| ![Match, Classic](docs/reports/MA037_assets/match_classic_1920x1080.jpg) | ![Match, Modern, small window](docs/reports/MA037_assets/match_modern_800x480.jpg) |
| ![Goal reached](docs/reports/MA037_assets/reached_classic_1920x1080.jpg) | ![Goal not reached, small window](docs/reports/MA037_assets/missed_classic_800x480.jpg) |
| ![All challenges, small window](docs/reports/MA037_assets/list_classic_800x480.jpg) | ![A file with mistakes](docs/reports/MA037_assets/refused_modern_800x480.jpg) |

The "Proof" entries in the pictures are test files with a one-minute goal. They do not ship.

## The file

One JSON file. A player's own files go into the folder `challenges` beside `player.json`. This is the shipped
`short-fuse.json`:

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

A file with a mistake is refused, and every mistake is listed with what would be right. Unknown fields are mistakes too, so a
file cannot carry a script, a path or a download. All fields are in `docs/CHALLENGES.md`.

There are five goals: `win`, `hold-base`, `destroy-station`, `kills` and `money`. Each can also ask for a number of your own
kills or a limit on your own losses. The one list in the code is `src/Allegiance.SinglePlayer/Challenges/ChallengeGoals.cs`.
A goal only reads the match; it changes no rule.

## The same start, and what is not the same

The same file gives the same map, races, money, bot settings, first research orders and random numbers. The start code sums
this up, so two players can compare it:

| Challenge | Start code |
| --- | --- |
| Hold the Line | `126A-E59E-6827-269F` |
| Short Fuse | `7280-972A-E6D6-EE67` |
| Outnumbered | `2983-2A19-4390-24CD` |

Short Fuse has a new code since the merge: warps now move at the start of a generated map too (WP1), and the rocks follow them. The
matches below were played before that. The other two maps have one sector and no warp.

The codes were equal in separate processes, once with German number formats, and in the real matches. **A second computer was
not tried.** The code needs the same game version and the same artwork and core files.

After the start nothing is promised, because the bots react to the player and to the clock. The page says so. One internal
helper pilot also has a random name ending, which the code does not cover.

## The three unattended matches

One match each, with a bot in every seat. The "idle" player is judged as somebody who does nothing.

| Challenge | What happened | Bots that reached the goal | Idle |
| --- | --- | --- | --- |
| Hold the Line | The base stood, and no side lost one. Kills 56 to 21 after 20 minutes | 4 of 5 | missed |
| Short Fuse | An enemy base fell at about 11:35. The own starting base had fallen at 11:05 | 5 of 7 | missed |
| Outnumbered | Won 20 to 2 at 12:55 | 2 of 5 | missed |

**I changed the goals after these matches.** Short Fuse first asked for the enemy's *starting* base in 25 minutes. Nobody
reached that, and the base still stood when the match was stopped at 30:00. It now asks for any base in 20 minutes. The number
of own kills was also set afterwards. Since only one match each was allowed, the table comes from the game's own judge reading
the recorded matches again (one sample every 5 seconds), not from new matches.

## Choices

- **Beside Skirmish.** The brief places the entry beside Skirmish on the main menu. Skirmish is in fact one level down, under
  Single Player, so the new row is the last one on the main menu. No other row moved.
- **Mouse and gamepad on the main menu.** It had neither for its rows. Now every row can be clicked, and D-pad, A and B work
  on the main menu and the challenge pages. Other pages opened by gamepad still need the keyboard. No new key was needed.
- **Starting money.** This is a new server setting. The original has it too: `Allegiance/src/Igc/igc.h:1184`, applied in
  `Allegiance/src/FedSrv/fsmission.cpp:1999-2002`. The Rust server knows the setting but still always starts with 1.
- **The money goal is awkward.** With an AI commander, pay goes to the commander until the player changes that in the team
  pane. No shipped challenge uses this goal.
- **A small tool,** `tools/challenge`, checks a file, prints its start code, plays it unattended, and judges a recorded match
  again.

## Gate

| Check | Result |
| --- | --- |
| Solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 268 tool projects built |
| New tests, 3 times alone | 48 of 48 and 9 of 9 each time |
| One fast suite | **8 of 20,498 failed**, 9 not executed: 1 was mine and is fixed, 7 do not look tied to this work (below) |
| Server config check, after `--write` | clean, 109 fixtures match |
| Glossary, additions table, parity table | clean |
| Real windows, both sizes and both styles | every step passed; I looked at the pictures |

- **My failure:** a late fix for mouse clicks crashed when the game has no window. After the correction, that test, the new
  tests and the intro tests pass. The full suite, the tools build and the window run were not repeated after this
  one-line correction.
- **The other seven:** five pass alone 3 of 3; three of those are known flakes and two are new in the list, with the cause not looked for. The last two are
  a known picture mismatch that fails every time, with the same values as in earlier reports. Details are in
  `docs/TEST_FLAKES.md`.
- **Slow tests:** the suite also reports 58 cases over its time limit on the busy machine, six of them mine. Two of the new
  tests still take 10 to 12 seconds alone.
- **Clicks in the window run** were fed into the game by the test program, not made with a physical mouse.

## What still needs a person

1. **Are the three fun?** Play each once. Hold the Line and Outnumbered look easy: the bots won 20 to 2 in Outnumbered. The
   numbers to change are the pilots, `yourKills` and the time, all in the three files under
   `src/Allegiance.SinglePlayer/Challenges/Shipped/`.
2. **Try a real gamepad** on the menu, the page and the result screen.
3. **Compare the start codes on a second computer,** best on Windows:
   `dotnet run --project tools/challenge -- start`.
