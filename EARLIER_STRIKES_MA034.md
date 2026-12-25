# MA-034 — Bots launch strikes earlier

## What a player gets

Nothing yet: the new behaviour is a bot option, **off by default** (`SkirmishOptions.EarlyBotStrikes`). There is no menu switch.

With it on, in a Showcase bot match:

- **Bots attack bases from about minute 10 to 28**, not from minute 32. That happened in 11 of 12 matches. In the twelfth (Bowtie, 15v15)
  the first attack came at 33:42, in the final phase.
- **Bases fall in every match**: 61 in 12 matches, against 7 with the old bots.
- **5v5 bots attack too.** They had never launched a strike.
- **Some matches are won by conquest**: 2 of 12, both on the one-sector map Brawl. The rest still end on the clock, by kills.
- **Fewer dogfights.** Pilots lose 60 % fewer ships, probably because many of them wait for a wing or fly bombers.

## Recommendation: turn it on for Showcase bot matches

The bar was 3 conquests in 12, **or** a strike in 7 of 12 matches, without noticeably more processor time. The strike part is met
(12 of 12) and processor time did not rise. **The conquest part is not met** (2 of 12, p = 0.48 for this pass alone), so do not promise players
that bots now win by conquest. I left the default off. Switching it is a one-word change, after somebody has played a match (see the end).

## Results

The same 12 maps and seeds, Showcase speed, old and new bots one after the other in the same night. Cells show old / new. "Failed" means
the target did not fall within 300 s.

| Match | Length | Ended by | First strike | Strikes (failed) | Bases lost | Ships lost | Bot CPU, s |
|---|---:|---|---:|---:|---:|---:|---:|
| 15v15-spider-a | 42:43 / 39:50 | clock / clock | – / 20:24 | 0 (0) / 4 (1) | 0 / 3 | 144 / 68 | 506 / 413 |
| 15v15-spider-b | 42:54 / 41:45 | clock / clock | – / 22:00 | 0 (0) / 7 (1) | 0 / 6 | 164 / 87 | 498 / 419 |
| 15v15-iron | 42:57 / 42:05 | clock / clock | – / 17:55 | 0 (0) / 4 (0) | 0 / 4 | 203 / 61 | 470 / 394 |
| 15v15-bowtie | 42:55 / 41:39 | clock / clock | – / 33:42 | 0 (0) / 1 (0) | 0 / 1 | 90 / 72 | 497 / 549 |
| 15v15-brawl-a | 35:16 / 34:24 | clock / clock | 32:01 / 12:42 | 1 (0) / 15 (7) | 4 / 9 | 473 / 157 | 465 / 373 |
| 15v15-brawl-b | 35:19 / 33:48 | clock / **conquest** | 32:50 / 9:23 | 2 (0) / 28 (15) | 3 / 15 | 538 / 185 | 453 / 352 |
| 5v5-spider-a | 42:47 / 41:49 | clock / clock | – / 21:58 | 0 (0) / 1 (0) | 0 / 1 | 44 / 22 | 260 / 235 |
| 5v5-spider-b | 42:00 / 41:38 | clock / clock | – / 17:59 | 0 (0) / 7 (0) | 0 / 7 | 62 / 22 | 258 / 228 |
| 5v5-iron | 42:52 / 42:01 | clock / clock | – / 21:44 | 0 (0) / 3 (0) | 0 / 3 | 44 / 28 | 232 / 210 |
| 5v5-bowtie | 42:52 / 42:04 | clock / clock | – / 27:46 | 0 (0) / 1 (0) | 0 / 1 | 23 / 25 | 263 / 264 |
| 5v5-brawl-a | 35:26 / 34:57 | clock / clock | – / 13:33 | 0 (0) / 9 (3) | 0 / 9 | 129 / 49 | 198 / 178 |
| 5v5-brawl-b | 35:31 / 13:53 | clock / **conquest** | – / 9:53 | 0 (0) / 2 (0) | 0 / 2 | 113 / 44 | 189 / 73 |

| Total or average | Old | New | Larger than the spread? |
|---|---:|---:|---|
| Won by conquest | 0 of 12 | 2 of 12 | no |
| Matches with a strike | 2 of 12 | 12 of 12 | yes |
| Strikes (failed) | 3 (0) | 82 (27) | strikes yes, failures no |
| Bases lost | 7 | 61 | yes |
| Ships lost | 2027 | 820 | yes |
| Processor time, ms per pilot and second | 8.1 | 7.5 | lower, but by less than the 13 % drift between passes |

- **An earlier version of the change played a full pass first**: 3 of 12 conquests, 12 of 12 with a strike. It could leave a match without an
  end (below), so it is not the result. Both new passes together won 5 of 24, against 0 of 36 for the old bots in all three passes.
- Processor time rose in one match (Bowtie 15v15, +10 %) and fell or stayed the same in the others.
- The machine was busy with other work in both passes. The old pass repeats the MA033 baseline, so the comparison holds.

Data: `docs/reports/MA034_assets/` (`matches-old.csv`, `matches-final.csv`, `matches-first-version.csv`).

### Matches that end too early, or an empty home

- One match ended at **13:53** (5v5 Brawl): each side owned one or two bases and both attacked. In the earlier version one ended at 14:51
  and one at 23:01. All were on Brawl. Whether that is fun needs a person.
- At least one pilot always stayed home in 5v5, and at least 3 in 15v15. The support pilot stays too.

### A strike wing that gathers at home (2026-12-25)

In a 200 against 200 match on a map of three sectors in a row, the wing never hurt the enemy base. Its bombers needed 60 to 100
seconds to cross their home sector, entered the battle one at a time and mostly died within seconds; those who got through waited at the
base for the rest and died there. With `finale_gather_seconds` the wing and its escorts gather 1,200 units in front of the aleph, leave together at
times that all bot programs on one computer share, and attack on arrival. Off by default.

## Why bots did not strike before

The brief names the late start, the deadline and the demand. The matches showed four more causes. Without the first three, earlier
strikes hit nothing (trials 1 and 2):

1. **Pilots bought a fighter instead of the bomber.** Until the final phase, the dock gave a pilot its usual ship, whatever it had been
   sent to buy.
2. **Each pilot got one try.** One who died on the way, or docked where no bomber is sold, never tried again.
3. **Bombers need longer than the 35 s in which a wave is scored.** They fired up to 100 s after the go signal.
4. **No station weapon is for sale before about minute 9**, even at Showcase speed. That is the real lower limit for a first strike.

The first cause also spoils the old two-minute preparation before the final phase. I left that alone, because bots must not change with the
option off. It deserves its own task.

## Choices

- **When.** A side strikes once it has seen a base, knows a route, and has enough armed bombers waiting at home. It looks every 20 s. It goes
  with the full wing, or with twice the bombers needed plus one if nobody has joined for 45 s, or after 300 s with any wing that can still
  destroy the base.
- **A demand the team can meet.** A wing is at most three in four combat pilots: 3 of the 4 in 5v5, 10 of the 13 in 15v15. Before, the plan
  asked for 12 in both.
- **A target that is too strong.** The side picks another seen base it can destroy. If there is none, it waits for better weapons. Bases that
  leave spare bombers come first, then bases where pilots can restart, because native ends the match when the last of those is lost
  (`Allegiance/src/FedSrv/fsmission.cpp:3698-3714`). The next wave follows after 15 s, so several waves can finish a damaged base.
- **Deadline.** The server's own value (300 s at every speed) travels with the option to the bots. With the option off they still assume 900 s.
- **The match must end.** The final phase waits for five kills in five minutes. Teams that fly bombers do not reach that, and five 5v5 matches
  of the earlier version ran into the runner's 45-minute limit. With the option on, the final phase starts after 30 minutes regardless.
- **Fog stays honest.** Only bases seen by the side's own pilots count. A test covers it.
- Sides commanded by a human are left alone.

**Off means unchanged.** Every new branch asks for the option. A test checks that the spawn call and the bot settings are identical to before,
the existing strike and finale tests pass, and tonight's old-bot pass gave the MA033 picture again (0 conquests, strikes only on 15v15 Brawl,
none before minute 32).

## Gate

| Check | Result |
|---|---|
| `dotnet build AllegianceCore.slnx` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 256 projects, no warnings or errors |
| New tests, 3 times alone | 37 of 37, three times |
| Fast suite, once | **FAIL**: 19,871 tests, 8 failed, 1416 s; all 8 are in `docs/TEST_FLAKES.md` |
| The failures alone | six pass 3 of 3; the two P1091 image comparisons were not repeated |
| Live finale and strike tests | 95 of 95 (P656, P733, P801, P927, with their live classes) |
| Glossary links, port additions, server option ledger, runner tests, `git diff --check` | clean; the runner itself (C#) has no automated test |

No server option was added or changed, so the option ledger has no new rows.

## What still needs a person

- **Play or watch one 5v5 and one 15v15 match with the option on**, then decide the default. Look at the smaller number of dogfights and at
  short Brawl matches.
- **Decide who should win on the clock.** It goes by kills, so a side that destroyed many bases can still lose. That is a game rule, so I did not touch it.
- **Decide whether the two-minute preparation fault gets its own task.**
- Normal and Fast speed were not played. Research is slower there, so strikes will probably come later.

## The opening shot, voices and pick-ups

- `finale_resonator_every` = N: every Nth bomber of the gathered wing carries the small Aleph Resonator (blast 1,000 m) and fires
  it at the aleph 50 to 25 seconds before the departure. It goes off on both sides of the aleph 15 seconds after the hit. It
  spares nobody, so the larger ones (2,000 and 3,000 m) are never taken: the wing waits 1,200 m from the aleph. Only bombers
  and capital ships can carry it.
- Scouts no longer take the Nova Bomb Reactor for a scanner. In one full-size match that had caused nearly all blast losses.
- `finale_nova_bomb_every` = N: every Nth scout carries one Nova Bomb on purpose, once in a match, for a crowd of at least six
  enemies in the battle sector, and only until the final attack begins.
- `bot_voice_lines` = lines a minute for each side (0 = silent). The bots say native quick chat lines when they launch, answer a
  call or an order, are hit, lose their ship, leave with the wing, win or lose. A Nova Bomb brings "That's the bomb, baby.", and a
  pod whose call for a pickup brought nobody says "Read the chat!".
  In the first 75 seconds both sides talk two and a half times as much, and some of it to everyone. After the end the winners cheer and the
  losers moan to everyone for 25 seconds, in turns. Only one voice speaks at a
  time: each line is picked without knowing the one before.
  Someone always answers: a call gets "Affirmative!" or the like, any other line gets a random remark from one teammate. A player's own
  quick chat is answered, too. Answers get no answer.
  A change of commander gets "Affirmative!" and the like, or "We have a clueless commander...mutiny!" from a side that is losing.
  A player who does not like it turns off **Bot Chatter** (Options, Sound). It works at once, offline and online, and leaves the
  orders and typed messages of the bots alone.
- A pilot picks up a lifepod that lies almost straight ahead: one try, no turning back, never with an enemy within 1,500 m. Pods
  and the ships that can rescue them do not dodge each other (native `Igc/common.cpp:1674-1675`).
