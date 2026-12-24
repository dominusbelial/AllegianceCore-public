# An offline skirmish starts in a flying scout (SS2)

Nothing is committed. No server option and no wire message changed. This is a port addition: native has no built-in skirmish.

## What a player sees

- **Start Skirmish**: loading, then a short countdown screen that says "Your scout launches in 12. No key needed.", then you
  fly your race's own scout outside your base. No key is needed in between.
- **The side is drawn for each start.** You always fly the race you chose. Base, colour and side name follow the side.
- **"Start" row** on the Skirmish screen, in place of "Start as spectator": Flying a scout, In the hangar, Watching. Flying is
  the default for every size, and the choice is remembered.
- **Quick Skirmish** on the main menu: `< Quick Skirmish: Small 5v5 >`. Enter, or a click or tap on the row, starts at once.
  Left/Right on keyboard or pad, or the arrows, step the size. This row remembers its own size and changes nothing on the
  Skirmish screen.
- After a death or a dock, everything is as before.
- If no scout can be launched, you land in the hangar with one line that says why.

| | Classic | Modern |
| --- | --- | --- |
| First second, side 0 | ![](docs/reports/SS2_assets/flight_side0_classic_1920x1080.jpg) | ![](docs/reports/SS2_assets/flight_side0_modern_1920x1080.jpg) |
| First second, side 1 | ![](docs/reports/SS2_assets/flight_side1_classic_1920x1080.jpg) | ![](docs/reports/SS2_assets/flight_side1_modern_1920x1080.jpg) |

| Main menu (Classic and Modern draw the same picture) | |
| --- | --- |
| ![](docs/reports/SS2_assets/menu_1920x1080.jpg) | ![](docs/reports/SS2_assets/menu_960x540.jpg) |
| Longest size: ![](docs/reports/SS2_assets/menu_grand_1920x1080.jpg) | ![](docs/reports/SS2_assets/menu_grand_960x540.jpg) |

Countdown screen: ![](docs/reports/SS2_assets/waiting_1920x1080.jpg)
"Start" row: ![](docs/reports/SS2_assets/start_row_960x540.jpg)

## Not quite as asked

**The next match in the same session keeps your side.** It starts in a scout again, but the side is drawn only when you start a
skirmish. The server carries seats and races over to the next match. Swapping them there would mean moving the player, every bot
and both races while the match changes over. I left that out as too risky for this task; it needs a decision if you want it.

## Measured in the real window

`tools/ss2-start-proof`: one Enter key through the window's own event queue, software GL, 1920x1080 (the commander match at
960x540). Seconds count from that key press.

| Match | Loaded | Scout flies | After 3 minutes |
| --- | --- | --- | --- |
| Quick Skirmish 5v5, side 0 | 3.9 s | **17.2 s** | bots running, no simulation fault |
| Quick Skirmish 5v5, side 1 | 3.9 s | **17.2 s** | same; the next match flew a scout 45.0 s after the first ended |
| Quick Skirmish 5v5, side 1, commander You | 3.4 s | **16.8 s** | same; you lead side 1 and a bot accepted an attack order |
| Old profile (Large, `StartAsSpectator: true`), Start Skirmish 30v30 | 14.8 s | **17.6 s** | ran 12 s only |

- **Most of the wait is the server's own start countdown**, which I did not shorten.
- **The bots set off with you.** They stand outside their base during the countdown. In the two AI-commander matches they had
  moved 2 to 75 m when your scout appeared.
- **Held keys:** the boost key was held from the loading screen into the flight. The ship did not boost until it was released
  and pressed again. The throttle is the ordinary launch setting.

## Choices

- **Buying the scout** uses the ordinary messages, as quick play does: buy when the server says the match runs, wait for the
  answer, then undock. After 10 s without an answer you get the hangar. Which scout: the first one offered in core order, as native
  picks its own default ship (`clintlib/clintlib.h:1850-1868`), with the shop's default loadout.
- **No free place on your side** cannot end in the hangar, because the hangar needs a seat. You return to the menu with one line.
- **Quick Skirmish stands right below Single Player**: that is where a new player looks first, and it is the short way to the
  same thing. The cursor still starts on Single Player and every other row keeps its order.
- **Right on that row steps the size**, so from there it no longer jumps to the Quick play button. From every other row it does.
  Quick play moved right to make room for the arrow.
- **Watching draws no side**, so "Join Alpha" and "Join Bravo" keep their meaning. With commander You and Watching, both sides
  now have an AI commander until you take a seat.
- **"Play against bots"**, offered when quick play fails, now also starts in a scout on a drawn side.
- **Fixing the side**: `ALLEGIANCE_SKIRMISH_SIDE=0` or `1`. The log line starts with `[skirmish] start=` and names side and seed.
- **Old profiles**: the choice is stored under a new name. The old automatic value and a benchmark's advice are ignored.

Unchanged, and covered by a test: weekly challenges, First Flight's Easy skirmish, LAN and internet hosting, and code that asks
for the spectator view (benchmarks). Training and online play use none of the new code.

## Where side 0 was assumed

| Place | Now |
| --- | --- |
| `SkirmishHost.PlayerSide` and the bot counts (your free place) | the drawn side |
| `SkirmishOptions.CreateConfig`: races and side names | by side |
| `SkirmishBotsHost._playerSide` (backfill, seat change) | the drawn side, and it tells the workers when you change seat |
| `BotManager.Research.cs`: `HumanCommands` and the bots' vote for the leader | your side |
| `Game1.Skirmish.cs`: asking for the commander's seat | your side |
| `Game1.Panes.cs` `UpdateSideSelect` | your side, with a refusal or 20 s without a seat handled |
| Texts "You command side 0" and "fly for Alpha" | reworded |

Difficulty is one setting for both sides and lives are one limit for the match, so neither depends on a side.
Left at 0 on purpose: weekly challenges (`ChallengeMatch.cs`), `Game1.Benchmark.cs`, the capture path in `Game1.Panes.cs`,
`SkirmishSmoke.cs`, training, `tools/p902-audio-proof`.

## Heads

- **Browser**: offers no offline skirmish, so it is unchanged. Both browser projects build.
- **Android and the VR panel**: the same row with their own sizes (2v2, 4v4), covered by model tests only. The Android workload is
  not installed here, so that head was **not built or run**.

## Checks

| Check | Result |
| --- | --- |
| Full solution build | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 277 build |
| New tests, 3 times alone | 30 of 30, three times (10 in `ClientCore.Tests`, one of them a live match with commander You on side 1; 20 in `ClientCore.MonoGame.Tests`, with all ten races flying their own armed scout) |
| Fast suite, once | 20,714 cases, 10 failed, **none caused by this change** (below) |
| `tools/rs-oracle/config/check.py`, glossary links | clean; no server option was added |
| Existing live skirmish tests, all outside the fast suite | 1 failure: `P1093SkirmishStopTests`, case "slow". The ledger already lists it as failing on an earlier untouched base; I did not rerun it on this one |
| `P728` (10 minutes, you as commander on side 0) | passes here and on the base. Two earlier tries were cut off while the machine was overloaded |

The ten failures: two are the known `P1091` picture hashes. Seven are traffic pins (`P1189ModeOffPin`, `P1168bReturnPin`,
`MA042RecordedTraffic`) that also fail on the untouched base commit, so **integration itself is red there**. One
(`TeammatePositionBroadcast`) passes 3 of 3 alone. Details are in `docs/TEST_FLAKES.md`.

`MA007QuickPlayLiveTests` and `SP5SpectatorTests` were adjusted to the new row in the menu and the new "Start" row.
`scripts/publish-guard.sh` checks commits only, so I searched the changes by hand: no home path, address or email.

## Still needs a person

- Decide about the side of the next match (above).
- Try a pad and a mouse in the real window; tests cover them, the window runs used the keyboard only.
- Build the Android head, and try the row on a headset.
- Fly a Grand 200v200 start on a real graphics card. The largest start I ran was 30v30.

Seen on the way, not touched: on short windows the main menu's highlight bar sits a few pixels above the text, on every row.
