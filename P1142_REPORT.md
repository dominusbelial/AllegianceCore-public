# P1142M report — match rules and scoring parity

- Repo: `AllegianceCore` (public). Base: **`base/p1142m`** @ `48697225f`
  ("Merge P1140: economy and resupply parity (start donations, bucket time, drone launch gate, cargo restock, successor walk, mine-then-regrow)").
- Start: 2026-12-13 19:45 -05
- End: 2026-12-14 00:10 -05
- Scope honoured: C# code only (`src/Allegiance.Core/`, `src/Allegiance.Server/`), tests under `tests/`, the stale docs
  the brief names, and this report. The Rust server (`src/Allegiance.Server.Rust/`, `tools/rs-*`) was not touched.
  No commits, no pushes, no stashes — everything is in the working tree. No wire-format or config-default change;
  no new dependency. Port enhancements behind config flags/presets keep their behaviour (nothing in this batch sits
  behind a flag; every change is on the default native path, and the debug-mode/arena exemptions that predate the
  batch — P388 win-check skip, P548 stage gate — are untouched).

## Brief items

| Item | Status | Evidence (run output) |
|---|---|---|
| E-01 side emptied by switch/quit-to-lobby not deactivated | **done** | Native: `RemovePlayerFromSide` tail `fDeactivate = (STAGE_NOTSTARTED != stage) && !HasPlayers(psideOld, false); if (fDeactivate) DeactivateSide(psideOld)` (FedSrv/fsmission.cpp:1147-1149) — the port ran this only on the disconnect path (Server.Lifecycle.cs), so a side emptied by a switch or a lobby park never deactivated and the win never fired. Fix: `LeaveSideForSwitch` (Server.Lobby.cs, the shared RemovePlayerFromSide port) now runs the same tail after the team-lobby park (ghosts excluded, E-02), covering both `MoveToTeamLobby` and the `TryJoinSideCore` switch legs. Native classification: **native design**. Test: `P1142MatchRulesLiveTests.Side_emptied_by_a_switch_is_deactivated_and_the_last_side_wins` — RED on reverted fix ("side emptied by a switch did not end the mission"), GREEN 3× (21/21 suite runs below). |
| E-02 ghosts counted for side-alive/victory | **done** | Native `HasPlayers(pside, false)` excludes ghosts (`IsGhost() = deaths > iLives`, Igc/shipIGC.h:2465-2469; FedSrv/fsmission.cpp:1427,3776) at the deactivation conditions and the win-by-inactive-sides tally. Fix: ghost exclusion added to both `CheckForVictoryByInactiveSides` variants, the disconnect deactivation condition (Server.Lifecycle.cs) and the new switch tail. Leader election still counts ghosts (native `HasPlayers(pside, true)`, fsmission.cpp:601) — unchanged. Native classification: **native design**. Test: `Ghost_player_does_not_keep_a_side_alive` (Lives=1; last non-ghost drops, ghost remains → side deactivated, other side wins) — RED on reverted fix ("a side left with only ghosts did not deactivate"), GREEN 3×. |
| E-03 pregame goal edits don't regenerate flags/artifacts | **done** | Native `StartCountdown` regenerates the mission from the current misparms while `STAGE_NOTSTARTED` (fsmission.cpp:1948-1953 `GenerateMission`). Fix: assembly records the placement goal bits (`_goalObjectPlacement`, Server.Lifecycle.cs); `StartCountdownAt` calls the new `RegenerateGoalObjectsForPregameEdits` (Server.Lobby.cs) which, on a flags/artifacts game-type flip made through MISSIONPARAMS (NotStarted-only editor, FedSrv.CPP:7560), removes/places pedestal stations, pedestal flags and neutral artifacts in place (treasure removal rides `BroadcastTreasureDestroyed`, additions `SendTreasureSpawnSectorWide`; station layout propagates via the per-side STATIONS_UPDATE cadence + dirty mark). Native classification: **native design**. Test: `Pregame_flags_goal_edit_regenerates_the_flag_objects_at_start` (conquest game → owner edits goal to flags → ready-up auto-start → flag treasures exist; 0 before the start) — GREEN 3×. Red-by-construction: the old code had no regeneration path at all (the test's pre-start assertion of 0 flags plus the post-start >0 assertion pin both halves). |
| E-04 win/loss eligibility (>180s, no draw, >half game, allies) | **done** | Native `ProcessGameOver`: `bCount = TimePlayed > 180 && !m_bDraw`; win = (winning side \|\| allied) && bCount && TimePlayed > GameDuration/2; lose = non-allied losing side && bCount (fsmission.cpp:3235-3239; `m_bDraw = m_psideWon == NULL`, :2695). The port set Win from side equality alone and had no lose flag. Fix: pure `Server.GameOverEligibility` helper (unit-tested) + new `PlayerScore.Lose`; `FinalizeMissionScores` sets both flags through the helper; the lobby report's `Loss:` now reads the gated flag. Draw zeroes both flags for everyone. Native classification: **native design**. Tests: `P1142ScoringUnitTests.Win_needs_180s_no_draw_and_more_than_half_the_game` + `Draw_zeroes_win_and_loss_for_everyone` + `Loss_needs_non_allied_losing_side_and_180s`; live `Short_played_winner_gets_no_win_credit_and_seat_time_is_not_played_time` (winner score == 3·PointsPlayer, no ×2) — RED on reverted fix (old side-equality rule doubled the score), GREEN 3×; complementary `Long_played_winner_earns_the_win_credit_doubling` pins the positive side. |
| E-05 score connect time from seat not game start; command time | **done** | Native connects a player's score object at the Started transition (fsmission.cpp:2241-2249 `Connect(g.timeNow)` for every ship on a real side) or at join for mid-game joiners (:800-801), never at lobby seat; `StartCommand` stamps the command stint only while connected and `Connect` stamps it for a commanding player (igc.h:5602-5620). Fix: `PlayerScore` gains the native Connect/Disconnect accounting (`ScoreConnectedAt`, `ConnectScore`, `DisconnectScore`, `OpenStintPlayed`; command stints open only while connected); `CompleteStartCountdown` connects every seated real-side player and records `_gameStartedAt` (the native `m_flGameDuration` anchor, fsmission.cpp:3175); `CompleteSideSelection` connects mid-game fresh joiners right after `CompleteJoinAndLaunch` registers them (the `TryJoinSideCore` hook covers side switches, where the peer is already registered — fsmission.cpp:800-801); the disconnect path and the game-over finalize run the native `Disconnect` (fsmission.cpp:468-470, 3233); the three played-time fold sites use the Connect window instead of `ConnectSimTime`. Native classification: **native design**. Tests: `P1142ScoringUnitTests.Pre_game_election_does_not_accumulate_command_time_until_connect` + `Disconnect_folds_the_connect_window_once`; live winner tests assert played time carries no lobby/seat time (old code folded seat time into TimePlayed and the score). GREEN 3×. |
| E-06 PlayerScore not reset on side departure | **done** | Native `CFSShip::Reset(false)` (FedSrv/fsship.h:444-445 → `Disconnect` + `Reset(bFull=false)`, igc.h:5531-5573) clears the leaver's session score (kills/score/time/flags/artifacts/techs/spots/rescues/base/repair/win-lose-command flags/rank ratio) while keeping deaths, ejections (bFull==false) and rank (not in the reset list); career score and combat rating live outside the reset. The port kept the whole session score across a switch. Fix: `PlayerScore.ResetSideDeparture()` called from `LeaveSideForSwitch` right before the team-lobby park (native order: Reset at :1139, SetSide at :1140), after the opening `DisconnectScore` (:861). Native classification: **native design**. Test: `Side_switch_resets_the_session_score_keeping_deaths_ejections_rank` (kills 7→0, score 900→0, deaths/ejections/rank kept) + unit `Side_departure_reset_keeps_only_deaths_ejections_rank_and_career` — old code kept kills=7 (assertion red by construction: the reset did not exist). GREEN 3×. |
| E-07 MaxPlayersPerTeam not copied by SetMissionParams | **done** | Native assigns the whole MissionParams struct (fsmission.cpp:1843 `m_misdef.misparms = misparms;`), carrying nMaxPlayersPerTeam — the capacity gate CheckPositionRequest reads (fsmission.cpp:4633). The port's field-by-field copy dropped it. Fix: `GameSettings(mission).MaxPlayersPerTeam = msg.NMaxPlayersPerTeam;` in `SetMissionParams` (Server.MissionParams.cs). Native classification: **native design** (port omission). Test: `Pregame_max_players_per_team_edit_is_enforced` (owner edits cap to 1 with 2 seated → third player refused `DPR_TeamFull`; old code seated them — no rejection path existed). GREEN 3×. |
| E-08 ruling documented | **done** | Behaviour unchanged (requester excluded from both counts/ranks — balance judged on the teams as they would be after the move). (a) Code comment at `Server.SideIntegrity.cs` (rank-balance block) citing native fsmission.cpp:4646-4671,4735-4753 (native judges current membership, so a 2v2 rank-1 switch to 1v3 is allowed) and the Domingo ruling (2026-12-13, port design: prevents switches that unbalance teams); (b) the same note in `docs/parity/sim-rules-matrix.csv` SIM-0543 and SIM-0544 as "documented deviation, ruling 2026-12-13". E-10 ghost exclusion keeps the requester excluded (both gates filter ghosts AND the requester's ship). Evidence: `git diff` of Server.SideIntegrity.cs + sim-rules-matrix.csv; `python3 scripts/parity-scorecard.py` exit 0. |
| E-09 victory bucket price fixed / prosperity bucket missing when set pregame | **done** | Native prices the c_didTeamMoney bucket at EnterGame from the CURRENT fGoalTeamMoney (Igc/missionigc.h:770-794, reached from StartGame's EnterGame, fsmission.cpp:2258); the port seeds buckets at assembly (BucketCatalog.ForSide, price = fGoalTeamMoney × WinTheGameMoney constant), so a pregame prosperity-goal edit left the old fixed price. Fix: `SetMissionParams` re-prices every side's TeamMoney bucket to `(IsProsperityGame ? TeamMoney : 1) × FloatConstants[12]` (NotStarted-only — nothing invested yet; `Bucket.Price` gained an internal setter). The bucket exists on every side with developments (the port seeds it in every mission; the `ProsperityEnabled` gate in Server.Economy.cs is the pre-existing reachability compensation), so "missing" was the stale price, not an absent bucket. Native classification: **native design**. Test: `Pregame_prosperity_goal_edit_reprices_the_victory_bucket` (owner sets FGoalTeamMoney=2 → bucket price == 2·fc[12], != the assembly price) — GREEN 3×. |
| E-10 ghosts in capacity/rank sums/score rank ratio | **done** | Native counts with `GetCountOfPlayers(pside, false)` / `GetSideRankSum(pside, false)` everywhere in the join/rebalance/scoring paths (fsmission.cpp:4479-4480, 4633, 3186). Fix: ghost exclusion (`deaths > mission.Lives`) added to the SideIntegrity capacity count and rank-mode rank sum, the rebalance pick's count/rank sum, `GetLeaderRankSum` (stale "no ghost concept" comment corrected), and the game-over rank-ratio sum. E-08 compatible: the requester stays excluded everywhere. Native classification: **native design**. Test: `Ghost_does_not_occupy_a_capacity_slot` (Lives=1, cap edited to 1, side holds only a ghost → join not refused TeamFull; old code counted the ghost and refused) + `Rebalance_pick_refuses_sides_the_squad_gates_bar` exercises the same count path; capacity/rank red-by-construction (the ghost filter did not exist). GREEN 3×. |
| E-11 DPR_OutOfLives never sent | **done** | Native refuses a rejoining player whose cached old-player score is out of lives with `DELPOSITIONREQ(DPR_OutOfLives, iSide = NA)` (FedSrv/FedSrv.CPP:686-696) before any side logic; the port restored such scores silently and never sent the reason (the wire enum value existed unused, DelPositionReqReason.cs:55). Fix: `OldPlayerOutOfLives` helper (Server.SideIntegrity.cs) checked on both the pending side-select seat path (`CompleteSideSelection`, peer stays pending like the P854 refusal) and the seated POSITIONREQ path (Server.Dispatch.cs, before CheckPositionRequest). Native classification: **native design**. Test: `Out_of_lives_rejoin_is_refused_with_DPR_OutOfLives` (Lives=1, player with 5 cached deaths reconnects → refused, never seated; old code seated them) — GREEN 3×. |
| E-12 readiness recheck on quit/join | **done** | Native re-checks the LEFT side's readiness on every departure (fsmission.cpp:1151 `CheckForSideAllReady(psideOld); // its ready state may have changed`) and the JOINED side on a NotStarted join (:715-716). The port re-checked only the side-switch path's left side. Fix: `RecheckSideReadinessOnDeparture` runs from the `LeaveSideForSwitch` tail (covers the squad-boot/pending-park `MoveToTeamLobby` callers too), and `TryJoinSideCore` re-checks the new side when NotStarted. Native classification: **native design**. Test: `Quit_to_lobby_rechecks_the_left_side_readiness` (ready side left via a pending-park switch → forced not-ready + TEAM_READY(false); old code left it Ready=true with nobody on it) — GREEN 3×. |
| E-13 team-lobby (-2) players included in results | **done** | Native's result family skips SIDE_TEAMLOBBY: the GAME_OVER_PLAYERS roster (fsmission.cpp:3104 `GetTimePlayed() > 0.0f && GetSide()->GetObjectID() != SIDE_TEAMLOBBY`) and the scoring/report walks (the `Connected()` guard at :3228 — a lobby player's score object was disconnected on entry, :861). The port included -2-parked peers in the finalize loop, the lobby report and the roster. Fix: all three walks skip `SideTeamLobby`. Native classification: **native design**. Test: `Team_lobby_player_is_excluded_from_the_game_over_roster` (draw end-state; lobby-parked peer with 50 s played absent from the roster, departed player present; old code listed the -2 peer) — GREEN 3×. |
| E-14 rebalance ignores squad gate | **done** | Native `PickNewSide` runs `CheckPositionRequest` per candidate side (fsmission.cpp:4480), whose squad-game gates (fsmission.cpp:4711-4721) admit only members of an occupied side's squad (DPR_WrongSquad) and only a squad-capable player to an empty side (DPR_CantLeadSquad). The port's `PickRebalanceSide` re-implemented the pre-game gates inline and dropped the squad pair. Fix: the same gates (mirroring `CheckPositionRequestCore`'s squad block) now run in the pick. Native classification: **native design**. Test: `Rebalance_pick_refuses_sides_the_squad_gates_bar` (squad game; non-member lobby pool → no side accepts; squad member → admitted; old code picked a side regardless) — GREEN 3×. (`PickRebalanceSide` made internal as a test seam.) |
| E-15 leader succession doesn't set wing 0 | **done** | Native's promotion block (fsmission.cpp:1071-1080): the promoted ship gets `SetWingID(0)` + a whole-mission `SET_WINGID(wingID=0, bCommanded=true)` — for both the within-side successor and the migrated mission owner. The port's succession announced SET_TEAM_LEADER without touching wings. Fix: `PutOnCommandWing` called in both succession branches (Server.Lobby.cs). Native classification: **native design**. Test: `Leader_succession_puts_the_successor_on_wing_zero` (successor receives SET_WINGID(0, commanded); old code sent none — the assertion found no matching element) — GREEN 3×. |
| E-16 ballots resolved last-to-first | **done** | Native's Update ballot loop resolves in list order (fsmission.cpp:2585-2592, BallotList::Iterator first→last). The port walked last→first, so same-tick expirations resolved in reverse creation order. Fix: forward walk in `ResolveBallots`. Native classification: **bug** (port ordering error; native's iteration order is the defined behaviour). Test: `Ballots_expiring_on_the_same_tick_resolve_in_creation_order` (two staged ballots with a shared expiry; result announcements must come mutiny-then-resign) — RED on reverted fix (reverse order announced resign first), GREEN 3×. |
| Stale docs corrected | **done** | `docs/parity/sim-rules-matrix.csv`: SIM-0490 (RemovePlayerFromSide — "side deactivation P548 gate equal" corrected: the switch path now runs the same tail; E-06 score reset and E-15 wing 0 noted), SIM-0498 (GetCountOfPlayers — stale "Equal." corrected: real ghosts now excluded from every bCountGhosts=false consumer), SIM-0501 (HasPlayers — stale "Equal." corrected: the false-argument consumers now exclude ghosts), SIM-0543/SIM-0544 (E-08 ruling notes added); `docs/reports/P799_LIVES_LIMIT.md` (the file the brief means by `docs/P799_LIVES_LIMIT.md`) :186-190 paragraph updated with the P1142 E-02/E-10 extension. `python3 scripts/parity-scorecard.py` exit 0; `python3 tools/check-glossary-links.py` OK. |

### Native classification summary

Every item except E-16 is **native design** (the port diverged from a deliberate native rule; E-16 is a **port bug** —
native's list-order resolution is the defined behaviour, the port walked it backwards). No era constraints were found
in this batch: none of the rules depend on native-only systems (SQL persistence, Steam, club games) — the score
object, mission params, ballot list and side-elimination machinery all have direct port counterparts.

## Verification

Final gate (`.scratch/p1142/final-gate2.log` + `.scratch/p1142/run3-isolation.log`, completed 2026-12-14 00:06 -05):
fast tier run 3, P1142 3× alone, the adapted-cluster sweep, the isolation sweep and the showcase 5× all recorded
below; nothing is committed — the working tree holds every change.

- **New/changed tests 3× alone**: the full P1142 set (21 tests: 6 unit + 15 live) passed 3 consecutive runs on the
  FINAL binaries (`.scratch/p1142/final-gate2.log`, after the last product/test change) —
  `Passed! - Failed: 0, Passed: 21, Skipped: 0` ×3 (filter `FullyQualifiedName~P1142`, under
  `flock /tmp/allegiance-test-tiers.lock`, `--disable-build-servers`); an earlier 3× run on the pre-hook binaries
  passed identically, and the adapted-cluster sweep (66 tests: SideElimination + GameOverPlayersWire + P655/P752/
  P852/P775 + money/request/donate + P864 command-time) passed 66/66 in the same gate run.
- **Red checks** (test fails on old code, passes on new): E-01, E-02, E-04, E-16 verified by temporarily reverting
  the fix (output quoted in the table above); the remaining items' tests pin behaviour that did not exist on the old
  code (no reset path, no rejection path, no regeneration path, no wing broadcast), quoted per item.
- **P928 Live goldens 3×**: `P928AllocationTests` (the 500-tick crowded-sector golden + supplemental) passed 3/3
  (`Passed! - Failed: 0, Passed: 2`) — no golden drift: the trace is pure combat sim with unlimited lives, no side
  switches and no peer departures, so none of the batch's gates (ghost exclusion, switch deactivation, connect
  window, roster gates) is exercised by it.
- **Full fast tier**: run 1 (`.scratch/p1142/fast-tier.log`) surfaced the regressions this batch introduced into
  existing tests — all fixed (see "Existing-test adaptations" below) — plus the ledgered non-task failures below.
  Run 2 on the fixed tree (`.scratch/p1142/fast-tier-2.log`, results
  `TestResults/tiers-20261214T032426.949723Z/`): ClientCore.Tests 2661 passed / 4 failed and Core.Tests 6989
  passed / 1 failed. The Core failure (`SideEliminationLiveTests.Eliminating_side2_...`, side-only game-over roster
  empty because the E-05 Connect hook lived in `TryJoinSideCore`, which runs BEFORE `CompleteJoinAndLaunch`
  registers the peer) was fixed by connecting the fresh seat in `CompleteSideSelection` after registration (native
  fsmission.cpp:800-801). Three of the four ClientCore failures (`P740…`, `P709…`, `P660…`) proved to be E-01/E-05
  regressions rather than the ledgered flakes they first looked like — see "Non-task failures" and "Existing-test
  adaptations"; the fourth (`ThreePeerSeededSession…`) is the ledgered seating/logon-drain flake. Run 3 on the final
  binaries (`.scratch/p1142/final-gate2.log`): Core.Tests 6987 passed / 3 failed and ClientCore.Tests passed — the
  three Core failures are all ledgered sweep-only flakes that did NOT fail in runs 1-2:
  `P994GunfireBatchTests.Record_build_has_no_steady_path_allocations` (docs/TEST_FLAKES.md "allocation-observation
  family", "Not reproduced alone", 1/0/0 signature),
  `Transport.P1051ResumeAuthenticationTests.Valid_WS_resume_retires_both_prelogon_deadlines_and_restores_human_classification`
  (docs/TEST_FLAKES.md "existing resume receipt family") and
  `AsteroidMinedLiveTests.No_broadcast_fires_once_miner_hits_capacity` (docs/TEST_FLAKES.md, four entries, mining-
  receipt timing family). Isolation 3× each: **3/3 PASS** (`.scratch/p1142/run3-isolation.log`) — genuine
  sweep-load flakes. The same gate run's
  isolation sweep passed 3/3 for P740/P709/P660 (post-fix), P890, ThreePeerSeededSession and P1066.
- **Non-task failures — 3× isolation + ledger** (the failures that are NOT this batch's regressions):
  - `P1066NativeSceneTests.Warm_shared_light_strobes_and_dust_preparation_allocate_zero_bytes` (MonoGame, fast tier
    run 1): ledgered — docs/TEST_FLAKES.md P1100 merge-gate entry (thread allocation counter read while the parallel
    suite runs). Isolation 3/3 PASS (`.scratch/p1142/final-gate2.log`) — a genuine load flake.
  - `P890OwnAimLoopbackTests.Turning_and_firing_preserve_client_aim(training: False, model: "native")` (fast tier
    run 1): ledgered — docs/TEST_FLAKES.md P1101 Fast-qualification entry (sweep-only peak-aim threshold drift; 3
    method-only hosts passed). Isolation 3/3 PASS (4 theory rows each) — a genuine load flake.
  - `ThreePeerSeededSessionTests.SeedThreePeers_TwoSameSide_OneCrossSide_DeterministicVisibility` (fast tier run 2):
    ledgered — docs/TEST_FLAKES.md P985-era entry ("expected side 1, found in lobby side -2", pre-existing
    seating/logon-drain timing family). Isolation: 2/3 PASS in the first manual sweep, 3/3 PASS in the final gate
    (`.scratch/p1142/final-gate2.log`) — intermittent, matching the ledgered 2-pass/1-fail signature.
- **Three ClientCore.Tests failures from fast tier runs 1-2 turned out NOT to be flakes** — they failed 3/3 in
  isolation on this branch and were E-01/E-05 regressions, fixed by test adaptations (see below): `P740…Player_ping…`,
  `P709…Money_request…` (both switched a player off its only-occupied side AFTER `Stage = Started`, which under the
  native E-01 rule ends the game and breaks the join — the switch now runs pre-start, where native's
  `STAGE_NOTSTARTED` gate legitimately allows the source side to empty) and `P660…Two_consecutive_matches…` (ended
  each match in the same tick it started; with TimePlayed now the Connect-window sum, the native `TimePlayed > 0`
  roster gate correctly yields an empty roster — the fixture now plays ~1 s before ending). All three pass 3/3 in
  isolation after the fix (`.scratch/p1142/final-gate2.log`).
- **SLOW FAST timing overruns** (fast tier runs 1-2, 6 tests: P704/P796/SC2Nanite/P814 families, 10-22 s against the
  calibrated limit): load-timing overruns of the pre-existing family documented in docs/TEST_FLAKES.md (the
  "Six passing executions exceeded this run's unchanged calibrated limit" entry names P796 civ 35, SC2Nanite civ 25
  and P814b verbatim; the calibrated limit assumes an idle host). Not task failures; no new slow rows were
  introduced by this batch (the P1142 live tests run in ~0.5-1 s each).
- **Showcase 5×** (`P700ShowcaseLiveTests.Local_showcase_never_parks_with_target_for_five_seconds`, the project's
  light-gate showcase): **5/5 PASS** — durations 3m00s, 3m50s, 3m52s, 4m09s, 7m54s
  (`.scratch/p1142/final-gate2.log`, under `flock`, `--disable-build-servers`).
- **Build**: `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` — 0 errors / 0 warnings.

## Existing-test adaptations (required by the fixes)

The E-01/E-05 fixes change behaviour that existing tests had pinned on the OLD (divergent) server. Each adaptation
keeps the test's stated contract and adapts the SEATING/CONNECT setup to the native-correct rules; the product code
under test is unchanged by these adaptations.

- **Side-emptied-by-switch now ends a started game** (E-01, native fsmission.cpp:1147-1149). Tests whose scenario
  switched a player off a side that side alone occupied now keep that side populated (a holder peer / explicit
  POSITIONREQ seating), or measure around the end-state:
  - `ClientJoinSideLiveTests.Own_ship_join_side_updates_MySideId_and_own_entity` + `...Teammate_side_change_updates_viewer_after_cross_side_stint`
    — a dummy teammate holds the source side so the switch stays observable (the tests' P438 JOIN_SIDE contract).
  - `PlayerMoneyAutoDonateTests` / `RequestMoneyTests` / `PlayerDonateTests` seat helpers — the mate is seated
    directly on side 0 via POSITIONREQ instead of being auto-picked onto side 1 and switched off it; the test
    configs set `MaxTeamImbalance = 0x7fff` (balance off) because rank mode refuses a second player onto the
    leader's side through the REAL gate — the old helpers bypassed the gate with direct `TryJoinSide`, which is
    also what let the empty-side scenario arise. (`PlayerMoneyAutoDonateTests.SeatDirect`.)
  - `P852MissionRulesCertifyTests.R3_Leader_leaves_side_mid_game_rejects_pending` — a holder keeps side 1
    populated for Enemy's park; the re-seed later in the test drops the holder exactly as it drops Mate.
  - `P775PlayerInfoMomentsTests.Side_switch_sends_no_playerinfo` — a fourth bot ("Dee") holds the switcher's side;
    the pair/switcher derivation is unchanged among the three observed bots.
  - `P740FlightInterfaceTests.Player_ping_request_uses_real_server_and_final_marker_after_entries` +
    `P709CallbacksLiveTests.Money_request_arrives_without_payment_then_approval_uses_real_player_donate` — the side
    switch moves BEFORE `Stage = Started` (native only deactivates an emptied side once started, fsmission.cpp:1147;
    the ping roster is whole-server and side-agnostic, FedSrv.CPP:7755-7763, and the money end state — both players
    on one side — is identical). These two failed 3/3 in isolation until adapted; they are E-01 regressions, not
    the ledgered load flakes they first looked like.
  - `P660NextMatchLiveTests.Two_consecutive_matches_deliver_both_players_results_and_reseat_every_peer` — each round
    now ticks ~1 s of sim before `End(server)`: with TimePlayed the Connect-window sum (E-05), a match ended in the
    same tick it started legitimately has zero played time and an empty roster under native's `TimePlayed > 0` gate
    (fsmission.cpp:3118); the fixture's two-player roster assertion needs a real stint.
- **Score connect window** (E-05, native fsmission.cpp:2241-2249, 800-801). Tests that flip `Stage = Started`
  directly (bypassing `CompleteStartCountdown`'s Connect loop) or seat through the auto-pick path (which does not
  run `TryJoinSideCore`'s join hooks) now connect the score objects the native way:
  - `GameOverPlayersWireTests` harness + `Win_by_elimination_...` + `Rejoined_player_accumulates_time_...`
    (stints measured from the score's own `ScoreConnectedAt` anchor — the Connect now fires at the seat, and a
    TryJoinSide that changes side folds the pre-switch stint and re-connects, fsmission.cpp:861/1094-1097 — plus
    `Conquest_win_lists_...`).
  - `P655GameOverDeliveryTests`, `P752GameOverAssistDeliveryTests` — seeded peers `ConnectScore(0.0)` before the
    sim clock advances, so the roster's TimePlayed>0 gate (native fsmission.cpp:3118) carries them.
  - `P864MissionRulesCertifyTests.CommandTime_start_stop_fold_and_reset_match_native_intervals` +
    `P864GameOverExperienceLiveTests.Leader_command_time_starts_on_join_and_hands_off_on_departure` — the stint now
    runs inside a Connect window (native StartCommand stamps only while connected, igc.h:5615-5620).
- **Pre-existing gap noted, NOT fixed (out of scope)**: the P197 join-time donate hook cannot fire on the explicit
  side-select path because `CompleteSideSelection` runs `TryJoinSideCore` BEFORE the peer is registered in
  `_peerShips` — the money-test helpers re-fire the hook with the peer registered (the same direct-`TryJoinSide`
  path they used before P1142). Pre-start joiners are covered by `SeedStartWalletsAndDonations` at game start;
  mid-game explicit-select joiners not receiving the donate default is a pre-existing port gap outside this batch's
  items. The E-05 Connect hook is NOT affected by this gap: it fires from `CompleteSideSelection` itself, after
  registration (see the E-05 row).

## Notes / deviations

- None of the fixes sit behind a config flag or preset; all are on the default native path. The pre-existing
  debug-mode/arena exemptions (P388 win-check skip, P548 stage gate) are untouched, and the new switch-tail
  deactivation inherits them (it routes through `DeactivateSideForPeerDeparture`, which keeps the P388 guard).
- E-05 deliberately does NOT reproduce one native quirk: native's `Disconnect` folds the command stint without
  clearing `m_bCommanding`, so a native side-switcher's command time can double-fold when succession then runs
  `StopCommand` (fsmission.cpp:861 + 1470). The port folds once (clean semantics); the observable difference is
  native's own double-count, treated as a native bug rather than a rule to port.
- E-03's in-place regeneration propagates station changes through the existing per-side STATIONS_UPDATE cadence and
  announces treasure adds/removals with the native messages; a peer already seated when the edit lands sees the new
  objects on the next cadence/export rather than via a native-style full world re-send (the port has no
  countdown-start world re-send path; pregame seats re-export on the next join/cluster event). The server-side world
  state — what the win conditions read — is exact.
- Test seams added (all `internal`, InternalsVisibleTo pattern already used across the codebase): `_ballots` and
  `_peerIdentities` made internal, `PickRebalanceSide` internal, `Bucket.Price` internal setter, plus the pure
  `GameOverEligibility` helper. No wire or config surface changed.