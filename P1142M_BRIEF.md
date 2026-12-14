# P1142 (p1142m, pi-mac) — Match rules and scoring parity: side deactivation, ghosts, goals, results, rebalance, ballots

Repo: `AllegianceCore` (public). Base: **`base/p1142m`** in your clone (`git log --oneline -1 base/p1142m`, quote it in the
report). Report: `P1142_REPORT.md` at the repo root, created first and kept current, with a `## Brief items` table (item /
`done` or `not done` / actual run evidence) and real start/end times from `date`. Time cap 5 h.

## Background (Claude, 2026-12-13)

A gameplay-behaviour parity pass (astra 6.3) compared the C# port with native FreeAllegiance; Claude had every finding
re-verified against both sources. The items below are CONFIRMED, undocumented differences in default gameplay. Each line
gives native file:line (native source, read only: `/srv/corpus/Allegiance/src/`) and port file:line (line numbers may
have drifted a little — find the code). **Read the cited native code yourself before changing anything**, and cite it in
code comments and the report. Goal: the port behaves as native in default games.

**Do not undo port enhancements** (Domingo): anything behind a config flag/preset (showcase, skirmish, bots.*, visuals.*,
sim.* experimental flags, test harness, admin cheats) keeps its current behaviour; change only the default native path.
If a fix would change a flagged/preset behaviour, keep the old behaviour under that flag and say so in the report.

**The Rust server is frozen** (Domingo, 2026-12-13): do not edit `src/Allegiance.Server.Rust/` or any `tools/rs-*`;
ignore Rust oracle hash pins and goldens that drift because you changed C# files.

## Items

1. **E-01 (HIGH)** — side emptied by switch/quit-to-lobby not deactivated → win never triggers (fsmission.cpp:1147-1149 vs Server.Lobby.cs:2448-2502; only disconnect Server.Lifecycle.cs:2653).
2. **E-02 (medium)** — ghosts counted for side-alive/victory (fsmission.cpp:1427,3776 vs Lobby.cs:3712,102-114,446-452).
3. **E-03 (medium)** — pregame goal edits don't regenerate flags/artifacts (fsmission.cpp:1953 vs Lifecycle.cs:1658-1662, MissionParams.cs:329-338).
4. **E-04 (medium)** — win/loss eligibility (>180s, no draw, >half game, allies) (fsmission.cpp:3235-3239 vs Lobby.cs:1416,1509, PlayerScore.cs:460).
5. **E-05 (medium)** — score connect time from seat not game start; command time (fsmission.cpp:2241-2249, igc.h:5594-5620 vs Lobby.cs:4265,4304,4681).
6. **E-06 (medium)** — PlayerScore not reset on side departure (fsship.h:444-445, igc.h:5531-5573).
7. **E-07 (medium)** — MaxPlayersPerTeam not copied by SetMissionParams (MissionParams.cs:338; SideIntegrity.cs:70).
8. **E-09 (medium)** — victory bucket price fixed / prosperity bucket missing when set pregame (fsmission.cpp:2258 vs Mission.cs:919-925, Server.Economy.cs:1156).
9. **E-10 (low-med)** — ghosts in capacity/rank sums/score rank ratio (fsmission.cpp:1335,1363,3186 vs SideIntegrity.cs:63-93, Lobby.cs:1370-1380).
10. **E-11 (low)** — DPR_OutOfLives never sent (FedSrv.CPP:686-696 vs DelPositionReqReason.cs:55).
11. **E-12 (low)** — readiness recheck on quit/join (fsmission.cpp:715-716,1151 vs Lobby.cs:4057-4060).
12. **E-13 (med-low)** — team-lobby (-2) players included in results (fsmission.cpp:3104 vs Lobby.cs:1404,1490,1618).
13. **E-14 (low)** — rebalance ignores squad gate (fsmission.cpp:4480,4711-4721 vs Lobby.cs:3455-3484).
14. **E-15 (low)** — leader succession doesn't set wing 0 (fsmission.cpp:1071-1080 vs Lobby.cs:3766-3790).
15. **E-16 (low)** — ballots resolved last-to-first (fsmission.cpp:2585-2592 vs Lobby.cs:2865).

E-08 (defection imbalance counting) — RULING (Domingo 2026-12-13): KEEP the port's rule (requester excluded from both counts/ranks, i.e. balance judged on the teams as they would be after the move). Do not change the behaviour. Document it: (a) a code comment at `Server.SideIntegrity.cs` (~:63-77,89-93) citing native fsmission.cpp:4646-4671,4735-4753 (native checks current membership, so a 2v2 rank-1 switch to 1v3 is allowed) and the ruling (port design: prevents switches that unbalance teams); (b) the same note in docs/parity SIM-0543/SIM-0544 as 'documented deviation, ruling 2026-12-13'. Keep the E-10 ghost fix compatible with this (ghosts excluded from capacity/rank, requester still excluded). Add a Brief items row "E-08 ruling documented". Correct the stale "equal" notes in docs/parity SIM-0490, SIM-0498, SIM-0501 and `docs/P799_LIVES_LIMIT.md:186-190` as you fix them.

For every item: a test that fails on the old code and passes on the new (or, if that is truly impossible, say why and
show the behaviour another way), and a one-line native classification (native design / era constraint / bug). If an
item turns out wrong or already fixed when you look, mark it `not done — invalid` with the evidence; do not force it.

## Home and limits

Edit only the C# code the items need (`src/Allegiance.Core/`, `src/Allegiance.Server/`, client projects only where an
item names them), tests under `tests/`, stale docs the items name, and your report. No new dependency; no wire-format or
config-default change. No commits, pushes or `git stash` — leave changes in the working tree.

## Verification

Light gate: each new/changed test 3× alone; ONE full fast tier (`python3 tools/test-tiers/runner.py --tier fast`) with its summary; the P928 Live goldens 3× (these are live-sim rules — if a golden
changes because of a fix, explain exactly which item changed it and update it only then); showcase 5× as the project's
light gate defines. `dotnet build AllegianceCore.slnx -p:NuGetAudit=false` 0 errors / 0 new warnings. Report non-task
failures with 3× isolation and the matching `docs/TEST_FLAKES.md` entry. Wait for `/tmp/allegiance-test-tiers.lock`
before .NET test runs (`flock <lock> dotnet …` with `--disable-build-servers`). **Every item needs actual run output in
the report; an item without a run is `not done`.** Public repo hygiene: no absolute home paths (`.scratch/...`), no
secrets, no private IPs.
