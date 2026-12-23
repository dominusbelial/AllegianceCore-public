# Desktop quick play (MA007)

Plan task MA-007, pillar P3, presentation only. No server or wire change. Nothing is committed.

## What a player gets

The desktop main menu has a **Quick play** button to the right of the native buttons, which have not moved. Press RIGHT
then ENTER, or click it. The game then finds a match, joins it, lets the server pick the team, buys the default ship and
launches. The player's next view is the cockpit.

While it works, a small screen shows the current step, for example "Looking for a match..." or "Buying your ship...".
**Cancel** (or Esc) works at every step and frees the player's place on the server at once.

If it does not work out, the player always has somewhere to go:

| What happened | What the player sees |
| --- | --- |
| No match, lobby down, server refused, connection lost | One sentence, then "Try again", "Server list", "Play against bots"; Esc returns to the menu |
| The open matches need an account | The main menu, with "Quick play: the open matches need an account. Press F2 to sign in." on its sign-in line |
| Only the ship purchase or the launch failed | The hangar (or the ready screen if the match has not started), with the reason in a banner |

"Play against bots" starts an Easy skirmish and does not overwrite the player's saved skirmish settings.

### Captures

From a real window with software GL, an in-process server and a scripted lobby. I looked at each kind of screen below.

| | 1920x1080 | 800x480 |
| --- | --- | --- |
| Menu | [idle](docs/reports/MA007_assets/menu_idle_1920x1080.jpg), [Jet skin](docs/reports/MA007_assets/menu_jet_1920x1080.jpg) | [button selected](docs/reports/MA007_assets/menu_focused_800x480.jpg) |
| Progress | [step 5](docs/reports/MA007_assets/progress_1920x1080.jpg) | [progress](docs/reports/MA007_assets/progress_800x480.jpg) |
| Failure | [lobby down](docs/reports/MA007_assets/failed_1920x1080.jpg) | [Classic](docs/reports/MA007_assets/failed_800x480.jpg), [Jet](docs/reports/MA007_assets/failed_jet_800x480.jpg) |
| Sign-in needed | | [menu line](docs/reports/MA007_assets/sign_in_800x480.jpg) |
| Hangar with the reason | [Modern](docs/reports/MA007_assets/hangar_modern_1920x1080.jpg) | [Classic](docs/reports/MA007_assets/hangar_classic_800x480.jpg) |
| Flight after quick play | [Classic](docs/reports/MA007_assets/flight_classic_1920x1080.jpg), [Modern](docs/reports/MA007_assets/flight_modern_1920x1080.jpg) | [Classic](docs/reports/MA007_assets/flight_classic_800x480.jpg), [Modern](docs/reports/MA007_assets/flight_modern_800x480.jpg) |

The menu, progress screen and hangar banner do not depend on the HUD style, so Classic and Modern look the same there.

## Which match it picks

`QuickPlayChoice.Choose` is one pure function. A match must be running, without a password, not full (match and server),
compatible with this game version, and open to this player's account state. A missing fact excludes the match. Matches
with people come first, then the lower known delay, then the lobby's own order.

If nothing qualifies, the message describes the match that came closest: "Every open match is full right now." rather
than a general failure.

Native has no automatic choice. Its Internet button opens the zone club screen (`Allegiance/src/WinTrek/introscreen.cpp:1822-1830`)
and Join takes the row the player selected (`Allegiance/src/WinTrek/gamescreen.cpp:1299-1305`).

## Choices I made

- **Shared with the browser:** `QuickPlayFlow` and its retry limits, what each step sends and waits for
  (`QuickPlaySteps`), the refusal wording (`JoinRefusalText`), and leaving a server (`ConnectionSession.LeaveAsync`, moved
  from the browser project). The browser keeps its own timing, order and messages.
- **Leaving sends LOGOFF first.** The server then frees the seat at once instead of holding it for a reconnect
  (`Allegiance/src/FedSrv/FedSrv.CPP:5787-5802`).
- **Launch waits for the match to start,** because the server ignores the launch message before then
  (`Allegiance/src/FedSrv/FedSrv.CPP:7031-7034`). The wait is 60 seconds and restarts while a countdown is moving.
- **A slow shop leads to the hangar.** In the browser the same delay fails the whole attempt. A lost connection always
  leads to the failure screen, never to a hangar with no server behind it.
- **The mouse works on the Quick play button only.** The native menu column stays keyboard-only, as before.
- **The button is hidden** when the window is too narrow to fit it beside the column, and on the Quest and Android menus.

## Limits to know about

- The lobby counts bot pilots as players, and the client cannot tell them apart. A match with only bots can therefore
  rank above an empty one. Fixing that needs a server change, which is out of scope.
- Delay is known only for servers seen in the last Find Server scan. Otherwise the lobby's order decides.
- A lobby too old to say whether a server accepts guests is treated as "no guests".
- "Try again" fetches a new list, but can pick the same server again.

## Gate

| Check | Result |
| --- | --- |
| `dotnet build AllegianceCore.slnx --no-incremental` | 0 warnings, 0 errors |
| `tools/build-tools.sh` | all 233 tool projects built |
| New tests (`MA007*`), 3 times alone | 100 of 100 passed each time, none skipped |
| `Allegiance.ClientCore.Browser.Tests` | 69 of 69 passed |
| `Allegiance.ClientCore.Game.Browser.Tests` | 632 of 633 passed; see below |
| `tools/run-tests.sh --tier fast`, once | **FAIL**: 18,754 passed, 7 failed, 7 not executed, 7 without a result; 1,284.8 s |
| `check-glossary-links.py`, `check-port-additions.py`, `parity-scorecard.py` | pass |

The browser failure was `P1066NativeSceneTests.Warm_shared_light_strobes_and_dust_preparation_allocate_zero_bytes`
(3,056 bytes against zero). It is in `docs/TEST_FLAKES.md` with the same byte count, and its class passed 3 of 3 alone.

### The fast suite did not pass

All seven failures and the crash are already in `docs/TEST_FLAKES.md`. I found none caused by this change, which does not
touch `src/Allegiance.Core` or the server. All 100 new tests passed in the suite too. "Alone" means rerun by themselves;
"HEAD" is an untouched copy of the base commit.

| Failure | Alone, with this change | On HEAD |
| --- | --- | --- |
| `P1091HudOverlapTests`, 1920/default, Classic and Modern | fails 3 of 3, with the ledgered image hashes | not run |
| `ThreePeerSeededSessionTests.SeedThreePeers_...` | passes 2 of 3; the ledger has the same rate | not run |
| `P1051ResumeAuthenticationTests.Valid_WS_resume_...` | passes 3 of 3 | not run |
| `WarpBombTests.Live_whole_mission_warp_bomb_...` | passes 3 of 3 | not run |
| `P813cReconnectGraceTests.Wrong_token_...` | passes 5 of 8 | passes 4 of 5 |
| `BallotVotingLiveTests.Draw_end_to_end_...` | passes 6 of 8; ledgered as intermittent alone | passes 5 of 5 |
| `Allegiance.ClientCore.Tests` host crash, 7 cases without a result | six of the cases pass 3 of 3; `P1104c_Collection_cost_...` crashes 3 of 3 | `P1104c` crashes 3 of 3 |

The two tests that failed more often here than on HEAD do not use the client library, and this change alters nothing else
that their project builds on.

**Worth a separate fix:** `BotFixRegressionTests.P1104c_Collection_cost_includes_130_owner_fits_and_five_routes` now crashes
its test host every time on this machine. The ledger still records it as passing alone. The keep-alive thread sends a ping
on a closed connection (`ConnectionSession.KeepAliveLoop`). I left it alone because it is outside this task.

The suite also flags ten tests over its time limit. None are new tests; the machine was busy with another task.

The new tests cover each exclusion and tie, the failure messages, cancel at every step, a server that
vanishes at every connected step, and a run
from the main menu to flight against a real in-process server in both HUD styles. They use temporary profile files and
contact no public server.

**One departure from the brief:** it says to use `~/.dotnet/dotnet`, but that has SDK 10.0.404 and `global.json` pins
10.0.405. I put the official 10.0.405 in the git-ignored `.scratch/dotnet` and changed neither `global.json` nor `~/.dotnet`.

`scripts/publish-guard.sh` only checks commits, so it has not run on this work. It will ask for the captures to be reviewed.

## What still needs a person

1. **The plan's own check:** one real session with a desktop player and a browser player on the same server.
2. A run against the real lobby, as a guest and signed in. I tested only against local servers.
3. A look on a real graphics card and monitor. The captures use software rendering.
4. Marking MA-007 "Done" in `docs/plans/MODERN_ALLEGIANCE_PLAN.md`. I left it open until item 1 is done.

To repeat the captures: `dotnet run --project tools/ma007-quick-play-proof -- --out <folder> --width 1920 --height 1080`.
