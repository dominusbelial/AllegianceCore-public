# P1143 — Desktop autopilot parity: disengage keys and cloak bit

Repo: `AllegianceCore` (public). Base: **`base/p1143`** in your clone (`git log --oneline -1 base/p1143`, quote it in the
report). Report: `P1143_REPORT.md` at the repo root, created first and kept current, with a `## Brief items` table (item /
`done` or `not done` / actual run evidence) and real start/end times from `date`. Time cap 2 h.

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

1. **A-01 (medium)** — autopilot disengage misses StrafeUp/Down, Afterburner, Fire, MissileFire (WinTrek.cpp:8262-8276 vs Game1.FlightInput.cs:2145-2156,2192-2198).
2. **A-04 (medium)** — autopilot overwrites cloak bit → decloak (common.cpp:1800-1822, WinTrek.cpp:8443 vs Game1.FlightInput.cs:2196).

Client only (MonoGame desktop `src/Allegiance.ClientCore.Game/Game1.FlightInput.cs`; check whether the browser client shares the code and fix it there too). A-02 (autopilot auto-ripcord) is NOT in scope (awaiting a ruling). HUD rule: works in Classic AND Modern.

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
