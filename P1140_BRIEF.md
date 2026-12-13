# P1140 — Economy and resupply parity: start funds, build timing, drone launch, cargo restock, techs

Repo: `AllegianceCore` (public). Base: **`base/p1140`** in your clone (`git log --oneline -1 base/p1140`, quote it in the
report). Report: `P1140_REPORT.md` at the repo root, created first and kept current, with a `## Brief items` table (item /
`done` or `not done` / actual run evidence) and real start/end times from `date`. Time cap 4 h.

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

1. **C-01 (high)** — commander donate-to-leader + SetMoney(0) at game start missing for players seated pre-countdown (fsmission.cpp:2011-2021 vs Server.Lobby.cs:4018,2473, CompleteStartCountdown :2245-2262). P534:57 "MATCH" stale.
2. **C-02 (low-med)** — Bucket.cs:298-300 per-tick truncation → builds ~2% slow (90s→91.6s); native integer clocks bucketigc.h:49. Keep mim cap.
3. **C-03 (low-med)** — docked drone auto-launch before Started (clusterIGC.cpp:103-104 vs Server.Docking.cs:2681-2705; ChangeStation result ignored :2393-2395).
4. **C-04 (medium)** — no cargo restock / desired-loadout cargo launchers (FedSrv.CPP:12902-12943, fsship.h:490-498 vs Server.Docking.cs:1828-1834); also RefillPart skips cargo. SIM-0662/0663 stale.
5. **C-05 (medium)** — effect techs ignore cargo (FedSrv.CPP:13201-13205 vs ServerHost.cs:1845).
6. **C-06 (low)** — launcher swap ammo conservation (shipIGC.h:1043-1091 vs Server.ShipCommands.cs:2932-2996); don't copy native negative leftover bug.
7. **C-07 (low)** — RefillPart amount reset outside base-tech check (FedSrv.CPP:12592 vs Server.Docking.cs:1934-1974).
8. **C-08 (low)** — restock successor walk must stop at first locked (FedSrv.CPP:12596-12602 vs SuccessorUpgrade.cs:76-82).
9. **C-09 (negligible)** — mine-then-regrow order (clusterIGC.cpp:203-251 vs Sector.cs:5015-5083).

For C-06 conserve rounds but do NOT copy native's negative `SetAmount(maxAmmo - newAmmo)` leftover (`shipIGC.h:1075`), a native bug. For C-04 also make `RefillPart`'s walk cover cargo parts. C-02: keep the `mim` money cap.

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
