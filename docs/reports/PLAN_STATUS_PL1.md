# PLAN_STATUS_PL1.md — what the Modern Allegiance tasks show now

Date: 2026-12-24. Documents only; no code changed. The plan is `docs/plans/MODERN_ALLEGIANCE_PLAN.md`; its table,
task headings, the good-first-issue count and the outdated Gap lists are updated there. This report lists the old
state, the new state and the proof for every task MA-001 to MA-054. "Old" means how the plan marked the task before
this review.

States: **Done** (report found and opened), **Done, needs a person** (done, but a person must still look or play),
**Partly** (what is missing is named), **Open**, **Unclear**.

## The table

| Task | Old | New | Proof |
|---|---|---|---|
| MA-001 | unmarked | Done, needs a person: the task board itself | The plan is published (`docs/plans/MODERN_ALLEGIANCE_PLAN.md`, commit `bf69bf150`). The issue labels and *free/taken/reserved* board live on the hosting service; not checkable from the repo |
| MA-002 | unmarked | Open | `.github/` holds workflows only; no `ISSUE_TEMPLATE` found anywhere |
| MA-003 | unmarked | Open | No `CLAUDE.md` in the repo root; `CONTRIBUTING.md` still describes parity work only |
| MA-004 | Done | Done | `STALE_NOTES_MA004.md`; commit `f8b47be42` |
| MA-005 | Done | Done | `scripts/publish-guard.sh:22` (home paths checked in every path); `tests/Allegiance.Core.Tests/PrivatePathGuardTests.cs` |
| MA-006 | Done | Done | `docs/PORT_ADDITIONS.md`; `tools/check-port-additions.py`; commit `d6949ed41` |
| MA-007 | unmarked | Done, needs a person: one real desktop+browser session | `DESKTOP_QUICK_PLAY_MA007.md` ("What still needs a person", line 123); `src/Allegiance.ClientCore.Game/Game1.QuickPlay.cs:25`; commit `db8f49e44` |
| MA-008 | unmarked | Done, needs a person: no one has played it | `FIRST_FLIGHT_MA008.md` ("no person has played it yet"); `src/Allegiance.ClientCore/Training/FirstFlight.cs:14`; commit `d0a0e44b9` |
| MA-009 | unmarked | Open | No first-hour playtest report found in `docs/reports/` or the repo root |
| MA-010 | unmarked | Open | No part-explanation text found in `ShopHover.cs` or `docs/` |
| MA-011 | unmarked | Open | No plain-language parts/tech table found in `docs/` |
| MA-012 | Done | Done | `CLASSIC_COLORBLIND_MA012.md`; `src/Allegiance.ClientCore.Game/Rendering/RadarBracketRenderer.cs:407`; commit `6fc45bee2` |
| MA-013 | Done | Done (note: no real stick was available, report line 2) | `JOYSTICK_BINDING_SCREEN_MA013.md`; commit `93028ea90` |
| MA-014 | Done | Done | `JOYSTICK_HATS_MA014.md`; `src/Allegiance.ClientCore.Game/Flight/JoystickBindings.cs:70-112`; commit `fac4366e4` |
| MA-015 | Done | Done (note: the report's "second listener checks a sample" was not found as done) | `docs/VOICE_LINES.md`; `VOICE_LINES_MA015.md`; commit `d6949ed41` |
| MA-016 | Done | Done | `VOICE_CAPTIONS_MA016.md`; `src/Allegiance.ClientCore.Game/Game1.OptionsMenu.cs:82`; commit `a3e7a6e68` |
| MA-017 | unmarked | Open | No reconnect A/B report found; `docs/reports/P813C_RECONNECT_GRACE.md` is the recipe, not a result |
| MA-018 | unmarked | Open | Depends on MA-017; desktop still arms grace only from the environment (`src/Allegiance.ClientCore.Game/Game1.Session.cs:1341-1349`) |
| MA-019 | unmarked | Done | `TWO_ART_SOURCES_MA019.md`; commit `9534cc923` |
| MA-020 | unmarked | Done | `LIVE_LOOK_SWITCH_MA020.md`; commit `c14a7016b` |
| MA-021 | unmarked | Done (inside MA-020's report and commit) | `src/Allegiance.ClientCore.Game/IntroPreferences.cs:139`; `LIVE_LOOK_SWITCH_MA020.md` ("This includes the saved setting (MA-021)") |
| MA-022 | unmarked | Done | `HANGAR_COMPARE_MA022.md`; `src/Allegiance.ClientCore.Game/Rendering/LookComparison.cs:66`; commit `62a4bfcdb` |
| MA-023 | unmarked | Open | No low-hull smoke audit or contact sheet found |
| MA-024 | unmarked | Done | `VISUAL_FLAGS_AUDIT_MA024.md`; commit `62d8a32dd` |
| MA-025 | unmarked | Open | No sky-light flag in `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs` |
| MA-026 | unmarked | Open | `src/Allegiance.ClientCore.Game/Audio/PlaceholderMusicFactory.cs` still the music; `CREDITS.md` has no music entry |
| MA-027 | unmarked | Done, needs a person: no one has flown it | `COCKPIT_INTERIOR_MA027.md` ("No player has flown with this yet"); `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:206`; commit `fb8443ecb` |
| MA-028 | unmarked | Done, needs a person: no one has flown it | `COCKPIT_DISPLAY_MA028.md`; `src/Allegiance.ClientCore.Game/Rendering/VisualFlags.cs:210`; commit `ad898ca05` |
| MA-029 | unmarked | Open | `src/Allegiance.ClientCore.Game/Rendering/CockpitInteriorMesh.cs:26` says the interior "does not follow the hull's `cockpt` point ... that is MA-029" |
| MA-030 | unmarked | Done, needs a person: no headset look yet | `VR_HUD_ANY_SIZE_MA030.md` ("Nobody has looked at this in a headset yet"); `src/Allegiance.ClientCore.Game/Game1.VrHud.cs:222-226`; commit `f15498edf` |
| MA-031 | unmarked | Done, needs a person: two headset comfort reports | `VR_COMFORT_MA031.md` ("Nobody has looked at this in a headset"); `src/Allegiance.ClientCore.Game/Game1.VrComfort.cs:43`; commit `5c8b81a03` |
| MA-032 | unmarked | Open | `docs/reports/QUEST_Q5_ANDROID_OPENXR_P1117.md:264-267`: the Device run section is a procedure; "Nothing here was run" |
| MA-033 | unmarked | Done | `CONQUEST_BASELINE_MA033.md`; `docs/reports/MA033_assets/matches.csv`; commit `ab61f3fd5` |
| MA-034 | unmarked | Open | No early-strike bot option found in `src/Allegiance.SinglePlayer/` or the bot tools |
| MA-035 | unmarked | Open | No bot-watch report found; the task needs a person to spectate |
| MA-036 | noted in the plan | Partly (the plan's table row already said so; left as it was) | Server: `src/Allegiance.Server/HumansVsAiConfig.cs:6`, `HUMANS_VS_AI_P1156.md`, commit `9ddfb8043`; AI side: `HUMANS_VS_AI_BOTS_P1156B1.md`, commit `fbe4d37f3`. Missing: difficulty, an AI commander for the humans, one real session (P1156B2) |
| MA-037 | unmarked | Open | No challenge mode found in `src/` |
| MA-038 | unmarked | Done, needs a person: blind ratings from three pilots | `DELAY_COMPARISON_MA038.md` ("nobody has rated them", line 133); commit `f9064a2dc` |
| MA-039 | unmarked | Done | `RECORD_AND_REWATCH_MA039.md` and `OLDER_RECORDINGS_MA039B.md`; `src/Allegiance.ClientCore.Game/Game1.MatchRecording.cs:7`, `Game1.Rewatch.cs:14`; commits `cf6afdba4`, `619a3556e` |
| MA-040 | unmarked | Open | No fair-spectating decision document found in `docs/` |
| MA-041 | unmarked | Done | `MOVEMENT_REPORT_MA041.md`; `src/Allegiance.Server/MovementReport.cs:14`; commit `bcf418e18` |
| MA-042 | unmarked | Done | `RULESET_HANDSHAKE_MA042.md`; `src/Allegiance.Server/ServerConfig.cs:244`; commits `9173b46da`, `0138a5238` |
| MA-043 | unmarked | Done | `HIT_LOCATION_LOG_MA043.md`; `src/Allegiance.Server/HitLocationLog.cs:10`; commit `60177b8ae` |
| MA-044 | unmarked | Partly: parts are named by place in MA-043's report, not engine/weapon/body, and only one person mapped them | `HIT_LOCATION_LOG_MA043.md` ("For MA-044" section and the three part tables) |
| MA-045 | unmarked | Open | No `modern-1` ruleset found in `src/`; only the MA-042 handshake and the `modern-0` example name |
| MA-046 | unmarked | Open | Depends on MA-045; no judge report found |
| MA-047 | unmarked | Done | `LOOK_PACKS_MA047.md`; `src/Allegiance.ClientCore.Game/LookPacks/LookPackCheck.cs:21`; commit `66c7dff23` |
| MA-048 | unmarked | Done | `USER_HUD_SKINS_MA048.md`; `src/Allegiance.ClientCore.Game/Rendering/Skins/HudSkinFolder.cs:42` (calls `HudSkinCatalog.TryAdd`); commit `e87434beb` |
| MA-049 | unmarked | Done | `CORE_CHECKER_MA049.md`; `docs/CORE_CHECKER.md`; `tools/corecheck/CoreChecker.cs`; commit `64f533214` |
| MA-050 | unmarked | Done | `CORE_CHECKER_MA049.md`; `tools/corecheck/CoreComparer.cs`; commit `64f533214` ("MA049, MA050") |
| MA-051 | unmarked | Done, needs a person: nobody has followed it yet | `docs/EDIT_A_CORE.md`; commit `68605714e` (merged after this review began; row corrected at the merge) |
| MA-052 | unmarked | Done | `MAP_VIEWER_MA052.md`; `tools/mapview/Program.cs`; commit `61956e77d` |
| MA-053 | unmarked | Open | No match history found in `src/Allegiance.Lobby/wwwroot/` (profile page shows no matches) |
| MA-054 | unmarked | Open | No announcement or webhook code in `src/Allegiance.Lobby/Events/` |

Count of the 15 good first issues (★) now done: **8** — MA-004, MA-006, MA-012, MA-014, MA-015, MA-024, MA-048, MA-051.
The plan's starter-issue list in section 6 dropped MA-048 and now names four.

## What was unclear

- **MA-001's task board.** The plan file is published and committed, but the labels and the free/taken/reserved board
  live on the hosting service. I could not check them from the repo.
- **MA-015's second-listener check and MA-013's real-stick test.** Both tasks were already marked Done. Their reports
  show the work done with fake devices or without the second listener; I left the plan's Done marks as they were and
  noted it here.
- **MA-016's captures.** The report says the agent looked at every picture; whether a person checked the caption
  placement at the smallest window was not stated either way.
- **MA-024's "each yes becomes an issue".** The audit is done; whether the issues were opened on the tracker is not
  checkable from the repo.
- **MA-036's heading.** The table row already described the split state accurately, so I changed no heading there.

## Other finds, one line each

- The plan's section 1 "What is missing" list is a Gap list in all but name and is now stale in the same way
  (items 1-4 are partly or fully fixed); the brief scoped edits to the labelled Gap lists, so it was left alone.
- `VISUAL_FLAGS_AUDIT_MA024.md` says the visuals flag table has 30 rows, not the 19 the plan's P7 "Port today" states.
- The plan cites `Game1.Benchmark.cs:229` for the benchmark recorder; the recorder is now created at line 252. Fixed
  in the P9 update.
- `docs/reports/MA007` gate notes a fast-tier FAIL and a crashing `BotFixRegressionTests.P1104c` case on that machine;
  both are ledgered or out of scope there.

## What I did not check

- No build, no tests (the brief says none are needed for a documents-only change). `tools/check-glossary-links.py`
  passes (2305 paths).
- The hosting service: issues, labels, board state.
- The remodel pack, artwork counts and any performance figure: quoted from reports, not measured.
