# MA-033 — Conquest baseline for bots

## What a player gets

Nothing changes in the game. This task measured how bot matches end today, so that MA-034 can be judged against it.

What a player sees today, watching or joining a bot match on Showcase speed:

- **Bots never finished a match by conquest: 0 of 24.** Every match ended on the clock, and the side with more kills won.
- A match lasts **33 to 43 minutes** (average 38 in the first pass, 40 in the second).
- **No strike on a base came before minute 31.** 20 of the 24 matches had no strike at all.
- The four matches with strikes were all 15v15 on the one-sector map Brawl. There 6 of 7 strikes destroyed their target. The seventh
  was launched 20 s before the clock ran out.
- **5v5 bots never launched a strike** (12 matches).

## Results

Full data: [`docs/reports/MA033_assets/matches.csv`](docs/reports/MA033_assets/matches.csv), one row per match and pass. Every match ended
"time limit". Each cell below shows pass 1 / pass 2.

| Match | Length | First strike | Strikes (failed) | Bases attacked | Bases lost | Ships lost | Bot CPU, s |
|---|---:|---:|---:|---:|---:|---:|---:|
| 15v15-spider-a | 40:10 / 42:17 | – / – | 0 (0) / 0 (0) | 0 / 0 | 0 / 0 | 129 / 170 | 406 / 493 |
| 15v15-spider-b | 40:19 / 42:28 | – / – | 0 (0) / 0 (0) | 0 / 0 | 0 / 0 | 164 / 178 | 404 / 492 |
| 15v15-iron | 39:37 / 42:44 | – / – | 0 (0) / 0 (0) | 0 / 0 | 0 / 0 | 120 / 168 | 367 / 455 |
| 15v15-bowtie | 40:26 / 42:27 | – / – | 0 (0) / 0 (0) | 0 / 0 | 0 / 0 | 98 / 107 | 404 / 493 |
| 15v15-brawl-a | 33:24 / 34:22 | 31:34 / 33:02 | 2 (0) / 1 (0) | 6 / 3 | 5 / 2 | 395 / 436 | 348 / 438 |
| 15v15-brawl-b | 33:44 / 34:45 | 31:01 / 32:07 | 2 (0) / 2 (1) | 2 / 1 | 2 / 1 | 366 / 528 | 343 / 448 |
| 5v5-spider-a | 38:51 / 42:25 | – / – | 0 (0) / 0 (0) | 0 / 0 | 0 / 0 | 49 / 40 | 215 / 258 |
| 5v5-spider-b | 41:12 / 42:54 | – / – | 0 (0) / 0 (0) | 0 / 0 | 0 / 0 | 47 / 55 | 227 / 264 |
| 5v5-iron | 41:35 / 42:50 | – / – | 0 (0) / 0 (0) | 0 / 0 | 0 / 0 | 58 / 54 | 201 / 228 |
| 5v5-bowtie | 41:18 / 42:38 | – / – | 0 (0) / 0 (0) | 0 / 0 | 0 / 0 | 26 / 26 | 223 / 258 |
| 5v5-brawl-a | 34:41 / 35:17 | – / – | 0 (0) / 0 (0) | 0 / 0 | 0 / 0 | 99 / 111 | 170 / 192 |
| 5v5-brawl-b | 34:42 / 35:23 | – / – | 0 (0) / 0 (0) | 0 / 0 | 0 / 0 | 136 / 280 | 161 / 193 |

"Ships lost" counts pilots' ships. Lifepods are left out, and drones have their own CSV column.

## Spread, and what this set can show

The same set was played twice with nothing changed. "Shows from" is the change of the average that one new pass against one old pass would
find 4 times out of 5, with a 5 % false-alarm rate. It is never set lower than the two unchanged passes already differ.

| Measure (average per match) | Pass 1 | Pass 2 | Typical change of one match | Shows from |
|---|---:|---:|---:|---:|
| Matches ended by conquest | 0 of 12 | 0 of 12 | 0 of 12 differ | 3 of 12 |
| Matches with a strike | 2 of 12 | 2 of 12 | 0 of 12 differ | 7 of 12 |
| Matches where a base fell | 2 of 12 | 2 of 12 | 0 of 12 differ | 7 of 12 |
| Strikes launched | 0.3 | 0.2 | ±0.3 | 0.3 |
| Stations attacked | 0.7 | 0.3 | ±0.9 | 0.8 |
| Stations lost | 0.6 | 0.2 | ±0.9 | 0.8 |
| Ships lost | 141 | 179 | ±57 | 50 (31 %) |
| Bot processor time, ms per pilot and second | 7.1 | 8.1 | ±0.2 | 1.0 (13 %) |

- **Conquest: 3 of 12 matches in one new pass is enough** to call it an improvement (p = 0.03 against these 24). The three yes/no rows
  give the count that must be reached. To reach 3 in four runs out of five, the bots must really win about one match in three.
- **Strikes: 7 of 12 matches with a strike** is enough. Earlier strikes should show first in this row.
- **Processor time: a rise below about 13 % cannot be told from a busier machine.** Pass 2 cost 1.0 ms more in every kind of match without
  any change. To judge the cost of MA-034, play old and new bots in turn on the same evening.
- **Do not lean on the averages of strikes, stations and first strike.** 10 of the 12 matches are zero in both passes, so these spreads
  come from two matches. The script also prints a first-strike row (27 s). It looks precise only because "no strike" counts as the cap.
- The winner changed between passes in 6 of 12 matches. The same seed gives the same map, not the same match.

## How to use it for MA-034

```
~/.dotnet/dotnet build tools/p1007-skirmish-proof
tools/conquest-baseline.py run --out .scratch/new --passes 1
tools/conquest-baseline.py compare docs/reports/MA033_assets/matches.csv .scratch/new/matches.csv
```

It needs `ALLEGIANCE_ARTWORK_PATH`. `compare` says yes or no per measure. The runner plays the default skirmish. If MA-034 puts its change
behind a bot option, that option must also reach the skirmish's spawn call (`tools/allegiance-mcp/SkirmishBotsHost.cs:114`).

## Choices

**Runner.** I extended `tools/p1007-skirmish-proof`, which already starts the Skirmish menu's own host. The new `--whole-match` mode watches
one match to its end. `tools/conquest-baseline.py` plays the set, writes the CSV and compares. The matches are in
`tools/conquest-baseline-set.json`.

**Set.** Six map, seed and race combinations, each as 5v5 and 15v15:

| Name | Map | Why |
|---|---|---|
| spider-a, spider-b | Spider Web, 13 sectors | the menu's default map, with two race pairs |
| iron | Iron, 11 sectors | many routes, different races |
| bowtie | BowTie, 18 sectors | the longest flights |
| brawl-a, brawl-b | Brawl, 1 sector | no flight at all, so it separates "no wing" from "wing too late" |

**Time.** A pass took **46.0 and 45.1 minutes**. The bots fly on the real clock, so matches cannot be sped up. All 12 therefore run at
once, and the cap is 45 minutes; no match reached it. The simulation ran at 93 to 97 % of real time in pass 1 and 98 to 100 % in pass 2.

**Game speed.** The option does change behaviour. It does not speed up the clock; it multiplies income and research. One pilot match each:

| Speed | Size, map | Most armed bombers, side 0 / 1 | Strikes |
|---|---|---:|---:|
| Normal | 15v15 Spider Web | 0 / 0 | 0 |
| Fast | 15v15 Spider Web | 0 / 2 | 0 |
| Showcase | 15v15 Spider Web | 13 / 12 | 0 |
| Normal | 5v5 Brawl | 0 / 0 | 0 |
| Showcase | 5v5 Brawl | 3 / 4 | 0 |

I chose Showcase. On Normal the bots had no armed bombers, so earlier strike orders could not show an effect. **This baseline therefore says
nothing about Normal speed**, which is the menu's default.

**What the words mean.**
- *Conquest*: a side lost its last restart base. Native: `Allegiance/src/FedSrv/fsmission.cpp:3698-3714` and `:5318-5427`.
- *Time limit*: the match clock ended it. Native ranks the sides by several criteria, `Allegiance/src/FedSrv/fsmission.cpp:2348-2504`.
- *Strike*: the bots logged a commit. *Failed*: the target did not fall to that side within 300 s, before its next strike, or before the
  match ended.

## Why the bots do not finish (for MA-034; nothing was changed)

1. **Strikes only start at the end.** The bots' final phase began after 28 to 38 minutes, and the server ended every match 300 s later. No
   strike came before it.
2. **300 s is too short on large maps.** On the three multi-sector maps up to 12 bombers were armed, but at most 7 were in place in time.
3. **The bots plan for the wrong deadline.** They assume 900 s (`tools/allegiance-mcp/ShowcaseFinale.cs:19`), the skirmish server uses 300 s
   (`src/Allegiance.SinglePlayer/SkirmishOptions.cs:163`), and the skirmish does not pass its value on. So the rule that sends a smaller
   wing just before the end (`tools/allegiance-mcp/BotManager.StrikeMass.cs:683-686`) never comes into play.
4. **A 5v5 team cannot meet its own demand.** It has 4 bombers, but up to 12 are required, because the plan uses the default of 12
   (`tools/allegiance-mcp/BotManager.StrikeMass.cs:224`). On Brawl all four were armed and in place, and waited until the end.

`docs/reports/BOT_REVIEW_R1.md` priority 1 covers points 1 and 2. **Points 3 and 4 are not in it**, and point 4 may keep 5v5 at zero.

## Also found, not fixed

- **A false error on a busy PC.** The skirmish shows "A bot worker stopped. Exit and start a new skirmish." after one health reply slower
  than 1.5 s (`tools/allegiance-mcp/WorkerSupervisor.cs:223`, `src/Allegiance.SinglePlayer/SkirmishHost.cs:297`). It stays, although the
  match goes on. It was triggered in 24 of 24 matches here, on a very busy machine. The CSV column `late_reply_s` has the time.
- **A lost start.** In 7 of 24 matches a bot commander lost its connection during start-up. The server ended that match and built a new
  one before the bots joined.

## Data correction

Those 7 matches were first recorded as "other win", because the runner kept the result of the abandoned start. I corrected ending and
winner from each match's server log, which names the real result. Lengths, strikes, losses and processor time were not affected. The runner
now clears the old result. **That fix has not met a real case:** seven short matches afterwards did not lose their start.

## Gate results

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors, on the final files |
| `tools/build-tools.sh` | all 251 projects, no warnings or errors, on the final files (includes the runner) |
| New tests, 3 times alone | 11 of 11, three times. They cover the script; the C# runner has no automated test |
| Fast suite, once | **FAIL**: 19,491 cases, 6 failed, 39 over the time limit, 1963 s. Run before the last edits to the runner and its script, which no suite project uses |
| Glossary links, port additions, `git diff --check` | clean |

All 6 failures are already in `docs/TEST_FLAKES.md`, and none touches these files. Alone, FO1 flare and P975 passed 3 of 3. **P974 and
P1142 passed only 2 of 3**, on a heavily loaded machine. The two P1091 image mismatches have the known hashes and were not repeated. The
sweep is entered in the ledger. CI now runs the script's tests. No server option was added, so there are no config ledger rows.

## What still needs a person

- **Decide whether MA-034 may also fix points 3 and 4.** Without point 4, half of this set will probably stay at zero.
- **Decide whether Normal speed needs its own baseline.** Players get it by default, and there bots had no armed bombers.
- **Decide whether the false "bot worker stopped" message gets its own task.**
- Repeat the P974 and P1142 tests on a quiet machine.
